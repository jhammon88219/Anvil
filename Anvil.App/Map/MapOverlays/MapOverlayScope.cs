// ===== RANGE RINGS AND THE RANGE RULER (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the radar's scope furniture as the page does (radar-scope.js, radar-ruler.js):
//
//     REFLECTIVITY OUTLINE   where the displayed frame's reflectivity stops (Settings look: colour, width, pattern)
//     VELOCITY REACH         where its velocity stops, dashed by default
//     DISTANCE RINGS         every step of the distance unit out to 460 km, dotted, labelled along a bearing ("100 km")
//     SITE RING              the plain ring every site shows; it yields to the styled outline
//     LABEL HANDLE           a knob on the outer ring: drag it round and the distance labels swing with it
//     RANGE RULER            a cased spoke from the site (or you) to the ring, ticked by zoom, with a knob on the ring
//                            (bearing only), a bead on the spoke (bearing and range) and a reading chip at the bead
//
// - WHAT: MapService.Scope (MapScopeMirror): the scope settings, plus the site and reach radar engine V2 reports for the
//   shown frame (MapOverlayRadar.Reports.cs). No reach = no rings and no ruler.
// - GEOMETRY: RadarScope (rings, labels, handle) and RangeRuler (spoke, ticks, chip) in Anvil.Core, ports of the two
//   scripts in the site's own equirectangular frame, so the rings land where the page's do. The ruler's ticks depend on
//   the zoom, so its geometry is rebuilt as the camera moves (only when the scale really changed).
// - HANDLES: XAML in NativeMapHost's overlay (NativeScopeOverlay). A drag moves the measurement; each handle is then
//   put back on its track (the ring, the spoke). The label handle's bearing is saved when the drag ends, as the page's.
// - ORDER: over the overlays, under the labels and the state mask (the page puts them just above the radar).
// - NOT YET: the fades between looks, the outline's slight blur, the labels' letter spacing; dashes restart at tile
//   edges.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The radar's range rings, their label handle and the range ruler. See the file header.</summary>
	public sealed class MapOverlayScope : MapOverlay
	{
		private const string ScopeSource = "anvil-scope";
		private const string RulerSource = "anvil-ruler";

		private static readonly FeatureFilter None = FeatureFilter.Is("k", "");
		private static readonly Dictionary<string, FeatureFilter> Filters = new()
		{
			["refl"] = FeatureFilter.Is("k", "refl"),
			["vel"] = FeatureFilter.Is("k", "vel"),
			["dist"] = FeatureFilter.Is("k", "dist"),
			["label"] = FeatureFilter.All(FeatureFilter.Is("k", "label"), FeatureFilter.Is("outer", false)),
			["label-outer"] = FeatureFilter.All(FeatureFilter.Is("k", "label"), FeatureFilter.Is("outer", true)),
			["axis"] = FeatureFilter.Is("k", "axis"),
			["major"] = FeatureFilter.Is("k", "major"),
			["minor"] = FeatureFilter.Is("k", "minor"),
			["lines"] = FeatureFilter.IsAnyOf("k", "axis", "major", "minor"),
			["ticklabel"] = FeatureFilter.Is("k", "label"),
		};

		// Line patterns in line widths (radar-scope.js DASHES, mirroring RingLines).
		private static readonly Dictionary<string, IReadOnlyList<float>?> RingDashes = new()
		{
			["solid"] = null, ["dashed"] = new float[] { 4, 3 }, ["dotted"] = new float[] { 1, 3 }, ["dashdot"] = new float[] { 6, 3, 1, 3 },
		};

		// The site ring's FIXED look: the plain ring every site shows (radar-scope.js SITE_STYLE).
		private static readonly MapScopeMirror.RingLook SiteRing = new("", 0.55, 1.3, "solid");

		private readonly GeoJsonSource _rings = new();
		private readonly GeoJsonSource _ruler = new();
		private readonly RangeRuler _rangeRuler = new();
		private readonly NativeScopeOverlay _overlay = new();
		private readonly MapScopeMirror? _scope;
		private readonly MapViewModel _viewModel;
		private readonly NativeMapHost _host;
		private MapScopeMirror.Reach _reach = new(0, 0, 0, 0);
		private double _rulerScale = double.NaN; // the metres per pixel the ruler was last built at

		/// <param name="scope">The scope mirror, or null when the map service has none (then nothing is drawn).</param>
		public MapOverlayScope(MapScopeMirror? scope, MapViewModel viewModel, NativeMapHost host, DispatcherQueue dispatcher)
		{
			_scope = scope;
			_viewModel = viewModel;
			_host = host;
			if (scope is null) return;
			scope.Post = change =>
			{
				if (dispatcher.HasThreadAccess) change();
				else dispatcher.TryEnqueue(() => change());
			};
			scope.PropertyChanged += OnScopeChanged;
			host.Scope = _overlay;
			host.ScopeHandleDragged += OnHandleDragged;
			// The theme colours of the rings, the ruler and its handles.
			host.ActualThemeChanged += (_, _) => Update(rings: false);
		}

		public override System.Threading.Tasks.Task StartAsync(NativeMapView view)
		{
			view.AddSource(ScopeSource, _rings);
			view.AddSource(RulerSource, _ruler);
			view.CameraChanged += OnCameraChanged;
			_rulerScale = double.NaN;
			Update(rings: true);
			return System.Threading.Tasks.Task.CompletedTask;
		}

		public override void Stop(NativeMapView view)
		{
			view.CameraChanged -= OnCameraChanged;
			view.RemoveSource(ScopeSource);
			view.RemoveSource(RulerSource);
		}

		private void OnScopeChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (_scope is not { } scope) return;
			if (e.PropertyName == nameof(MapScopeMirror.DisplayedReach))
			{
				// A new site (or none) starts the ruler's bead over; the same site at a new reach keeps it.
				var reach = scope.DisplayedReach;
				if (reach.SiteLatitude != _reach.SiteLatitude || reach.SiteLongitude != _reach.SiteLongitude || reach.Reflectivity <= 0)
					_rangeRuler.Reset();
				_reach = reach;
			}
			else if (e.PropertyName == nameof(MapScopeMirror.Anchor))
			{
				_rangeRuler.SetAnchor(scope.Anchor);
			}
			var ringsMoved = e.PropertyName is nameof(MapScopeMirror.DisplayedReach) or nameof(MapScopeMirror.Rings)
				or nameof(MapScopeMirror.Look) or nameof(MapScopeMirror.Units);
			Update(ringsMoved);
		}

		// The ruler's ticks follow the scale: rebuild once it has really changed (a few percent), not on every pan.
		private void OnCameraChanged(object? sender, EventArgs e)
		{
			if (sender is not NativeMapView view || !RulerLive) return;
			var scale = RangeRuler.MetersPerPixel(view.CenterLatitude, view.Zoom);
			if (double.IsNaN(_rulerScale) || Math.Abs(scale / _rulerScale - 1) > 0.03)
				UpdateRuler(view);
		}

		private bool RulerLive => _scope is { RulerOn: true } && _reach.Reflectivity > 0;

		// Rings (when they moved), the ruler, the handles, and the style that draws them.
		private void Update(bool rings)
		{
			if (_scope is not { } scope || _host.View is not { } view) return;
			var reach = _reach;
			if (rings)
			{
				if (reach.Reflectivity > 0)
					_rings.SetData(RadarScope.RingsGeoJson(reach, scope.Rings, scope.Look, scope.Units));
				else
					_rings.Clear();
			}

			var overlay = _overlay;
			overlay.KnobSize = scope.Look.Knob;
			overlay.Ink = RulerInk(scope);
			overlay.Casing = MapOverlayPaint.IsLightTheme(_host) ? "#FFFFFF" : "#000000";
			overlay.Bead = MapOverlayPaint.IsLightTheme(_host) ? "#1668C9" : "#4AA8FF";
			overlay.HandleShown = scope.Rings is { All: true, Dist: true } && scope.Look.Handle && reach.Reflectivity > 0;
			if (overlay.HandleShown)
			{
				var (lon, lat) = RadarScope.LabelHandleAt(reach, scope.Look.Bearing);
				overlay.HandleLongitude = lon;
				overlay.HandleLatitude = lat;
			}
			UpdateRuler(view);
			RaiseChanged();
		}

		// The ruler's geometry at the view's scale, its handles back on their tracks, and its chip.
		private void UpdateRuler(NativeMapView view)
		{
			var overlay = _overlay;
			overlay.RulerShown = RulerLive;
			if (!RulerLive || _scope is not { } scope)
			{
				_ruler.Clear();
				return;
			}
			var reach = _reach;
			_rulerScale = RangeRuler.MetersPerPixel(view.CenterLatitude, view.Zoom);
			_ruler.SetData(_rangeRuler.GeoJson(reach, scope.Units, _rulerScale));
			(overlay.KnobLongitude, overlay.KnobLatitude) = _rangeRuler.KnobAt(reach);
			(overlay.BeadLongitude, overlay.BeadLatitude) = _rangeRuler.BeadAt(reach);
			var chip = _rangeRuler.Chip(reach, scope.Units);
			(overlay.ChipMain, overlay.ChipSub, overlay.ChipFaint, overlay.ChipNote) = chip;
		}

		private void OnHandleDragged(object? sender, (string Handle, GeoPoint At, bool Finished) drag)
		{
			if (_scope is not { } scope || _host.View is not { } view || _reach.Reflectivity <= 0) return;
			var reach = _reach;
			switch (drag.Handle)
			{
				case "handle":
					// The bearing only: the labels swing round, the handle stays on the outer ring. Saved when let go.
					var bearing = RadarScope.BearingFromSite(reach, drag.At.Longitude, drag.At.Latitude);
					if (bearing != scope.Look.Bearing) scope.SetLabelBearing(bearing);
					if (drag.Finished) _viewModel.Radar.RangeRings.OnLabelBearingDragged(bearing);
					break;
				case "knob":
					_rangeRuler.DragKnob(reach, drag.At.Longitude, drag.At.Latitude);
					UpdateRuler(view);
					break;
				case "bead":
					_rangeRuler.DragBead(reach, drag.At.Longitude, drag.At.Latitude);
					UpdateRuler(view);
					break;
			}
		}

		// The outline ring's and the ruler ink's colour: the user's Settings colour, else the theme's.
		private string RingColor(MapScopeMirror scope) =>
			scope.ScopeColor.Length > 0 ? scope.ScopeColor : MapOverlayPaint.IsLightTheme(_host) ? "#0F7FB8" : "#9FE0FF";

		private string RulerInk(MapScopeMirror scope) =>
			scope.ScopeColor.Length > 0 ? scope.ScopeColor : MapOverlayPaint.IsLightTheme(_host) ? "#12161A" : "#E8EDF2";

		// radar-scope.js's ring and label layers, then radar-ruler.js's: every layer always present, a hidden one
		// filtered to nothing.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var layers = new List<StyleLayer>();
			if (_scope is not { } scope) return layers;
			var light = MapOverlayPaint.IsLightTheme(_host);
			var rings = scope.Rings;
			var look = scope.Look;
			var reach = _reach;
			var ringColor = RingColor(scope);
			var distColor = look.Dist.Color.Length > 0 ? look.Dist.Color : light ? "#4B5563" : "#C7CDD4";
			var velColor = look.Vel.Color.Length > 0 ? look.Vel.Color : light ? "#C2410C" : "#FFA07A";
			var casing = light ? "#FFFFFF" : "#000000";
			const string layer = GeoJsonSource.DefaultLayerName;

			LineStyleLayer Ring(string id, string key, MapScopeMirror.RingLook ringLook, string color, bool shown) =>
				new(id, ScopeSource, layer, ColorRgba.FromHex(color), ringLook.Width)
				{
					Filter = shown ? Filters[key] : None,
					Opacity = ringLook.Opacity,
					Dashes = RingDashes.GetValueOrDefault(ringLook.Line),
				};

			// Bottom to top: distance rings and their labels, velocity, site ring, outline (radar-scope.js beforeFor).
			var distShown = rings.All && rings.Dist;
			layers.Add(Ring("anvil-scope-dist", "dist", look.Dist, distColor, distShown));
			var labelColor = ColorRgba.FromHex(look.Label.Color.Length > 0 ? look.Label.Color : distColor);
			var haloColor = ColorRgba.FromHex(look.Label.HaloColor.Length > 0 ? look.Label.HaloColor : casing);
			var font = look.Label.Font switch { "regular" => LabelFonts.NotoSansRegular, "italic" => LabelFonts.NotoSansItalic, _ => LabelFonts.NotoSansMedium };
			// Placement against the ring, in ems (screen-up negative); the label under the handle lifts clear of it.
			var baseEm = look.Label.Placement switch { "above" => -0.7, "below" => 0.7, _ => 0 };
			var lift = 2.3 * (look.Knob / 24) * (10 / look.Label.Size);
			var outerEm = baseEm > 0 ? baseEm + lift : Math.Min(baseEm, 0) - lift;
			foreach (var (id, key, em) in new[] { ("anvil-scope-label", "label", baseEm), ("anvil-scope-label-outer", "label-outer", outerEm) })
			{
				layers.Add(new SymbolStyleLayer(id, ScopeSource, layer, "label", look.Label.Size, labelColor.WithAlpha((float)look.Label.Opacity))
				{
					Filter = distShown ? Filters[key] : None,
					Font = font,
					HaloColor = haloColor,
					HaloWidth = look.Label.Halo,
					Padding = 4,
					Offset = new System.Numerics.Vector2(0, (float)(em * look.Label.Size)),
				});
			}
			layers.Add(Ring("anvil-scope-vel", "vel", look.Vel, velColor, rings.All && rings.Vel && reach.Velocity > 0));
			var outlineShown = rings.All && rings.Refl;
			layers.Add(Ring("anvil-scope-site", "refl", SiteRing, ringColor, rings.Site && !outlineShown));
			layers.Add(Ring("anvil-scope-refl", "refl", look.Refl, ringColor, outlineShown));

			// The ruler: a fat casing under every line (its legibility), the axis, the ticks, the range labels.
			var live = RulerLive;
			var ink = ColorRgba.FromHex(RulerInk(scope));
			FeatureFilter Ruler(string key) => live ? Filters[key] : None;
			layers.Add(new LineStyleLayer("anvil-ruler-casing", RulerSource, layer, ColorRgba.FromHex(casing), 4)
				{ Filter = Ruler("lines"), Opacity = 0.55 });
			layers.Add(new LineStyleLayer("anvil-ruler-axis", RulerSource, layer, ink, 1.6) { Filter = Ruler("axis") });
			layers.Add(new LineStyleLayer("anvil-ruler-major", RulerSource, layer, ink, 1.2) { Filter = Ruler("major") });
			layers.Add(new LineStyleLayer("anvil-ruler-minor", RulerSource, layer, ink, 1.2) { Filter = Ruler("minor"), Opacity = 0.75 });
			layers.Add(new SymbolStyleLayer("anvil-ruler-labels", RulerSource, layer, "label", 11, ink)
			{
				Filter = Ruler("ticklabel"),
				Font = LabelFonts.NotoSansMedium,
				HaloColor = ColorRgba.FromHex(casing),
				HaloWidth = 1.2,
				Padding = 4,
			});
			return layers;
		}
	}
}
