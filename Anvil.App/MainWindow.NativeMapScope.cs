// ===== NATIVE-MAP (bolt-on) range rings and range ruler, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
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
// • WHAT: MapService.Scope (MapScopeMirror): the settings the page is sent, plus the site and reach the page's
//   radar-scope.js reports as it draws (radar.js, which knows them, is sealed). No reach = no rings and no ruler.
// • GEOMETRY: RadarScope (rings, labels, handle) and RangeRuler (spoke, ticks, chip) in Anvil.Core, ports of the two
//   scripts in the site's own equirectangular frame, so the rings land where the page's do. The ruler's ticks depend on
//   the zoom, so its geometry is rebuilt as the camera moves (only when the scale really changed).
// • HANDLES: XAML in NativeMapHost's overlay (NativeScopeOverlay). A drag moves the measurement; each handle is then
//   put back on its track (the ring, the spoke). The label handle's bearing is saved when the drag ends, as the page's.
// • ORDER: over the overlays, under the labels and the state mask (the page puts them just above the radar).
// • NOT YET: the fades between looks, the outline's slight blur, the labels' letter spacing; dashes restart at tile
//   edges. The label handle's new bearing is not sent back to the page (the page keeps the old one until the next look
//   change), as the view model does not push it.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeScopeSource = "anvil-scope";
		private const string NativeRulerSource = "anvil-ruler";

		private static readonly FeatureFilter NativeScopeNone = FeatureFilter.Is("k", "");
		private static readonly Dictionary<string, FeatureFilter> NativeScopeFilters = new()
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
		private static readonly Dictionary<string, IReadOnlyList<float>?> NativeRingDashes = new()
		{
			["solid"] = null, ["dashed"] = new float[] { 4, 3 }, ["dotted"] = new float[] { 1, 3 }, ["dashdot"] = new float[] { 6, 3, 1, 3 },
		};

		// The site ring's FIXED look: the plain ring every site shows (radar-scope.js SITE_STYLE).
		private static readonly MapScopeMirror.RingLook NativeSiteRing = new("", 0.55, 1.3, "solid");

		private readonly GeoJsonSource _nativeScope = new();
		private readonly GeoJsonSource _nativeRuler = new();
		private readonly RangeRuler _nativeRangeRuler = new();
		private readonly NativeScopeOverlay _nativeScopeOverlay = new();
		private MapScopeMirror? _nativeScopeMirror;
		private MapScopeMirror.Reach _nativeScopeReach = new(0, 0, 0, 0);
		private double _nativeRulerScale = double.NaN; // the metres per pixel the ruler was last built at

		// Called once from InitNativeMap.
		private void InitNativeScope()
		{
			if (_mapService is not MapService { Scope: var scope }) return;
			_nativeScopeMirror = scope;
			scope.Post = change =>
			{
				if (DispatcherQueue.HasThreadAccess) change();
				else DispatcherQueue.TryEnqueue(() => change());
			};
			_router.ScopeReachReported += (refl, vel, lat, lon) => scope.SetReach(refl, vel, lat, lon);
			scope.PropertyChanged += OnNativeScopeChanged;
			NativeMapHost.Scope = _nativeScopeOverlay;
			NativeMapHost.ScopeHandleDragged += OnNativeScopeHandleDragged;
			// The theme colours of the rings, the ruler and its handles.
			NativeMapHost.ActualThemeChanged += (_, _) => UpdateNativeScope(rings: false);
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private void StartNativeScope(NativeMapView view)
		{
			view.AddSource(NativeScopeSource, _nativeScope);
			view.AddSource(NativeRulerSource, _nativeRuler);
			view.CameraChanged += OnNativeCameraChangedForRuler;
			_nativeRulerScale = double.NaN;
			UpdateNativeScope(rings: true);
		}

		private void StopNativeScope(NativeMapView view)
		{
			view.CameraChanged -= OnNativeCameraChangedForRuler;
			view.RemoveSource(NativeScopeSource);
			view.RemoveSource(NativeRulerSource);
		}

		private void OnNativeScopeChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (_nativeScopeMirror is not { } scope) return;
			if (e.PropertyName == nameof(MapScopeMirror.DisplayedReach))
			{
				// A new site (or none) starts the ruler's bead over; the same site at a new reach keeps it.
				var reach = scope.DisplayedReach;
				if (reach.SiteLatitude != _nativeScopeReach.SiteLatitude || reach.SiteLongitude != _nativeScopeReach.SiteLongitude || reach.Reflectivity <= 0)
					_nativeRangeRuler.Reset();
				_nativeScopeReach = reach;
			}
			else if (e.PropertyName == nameof(MapScopeMirror.Anchor))
			{
				_nativeRangeRuler.SetAnchor(scope.Anchor);
			}
			var ringsMoved = e.PropertyName is nameof(MapScopeMirror.DisplayedReach) or nameof(MapScopeMirror.Rings)
				or nameof(MapScopeMirror.Look) or nameof(MapScopeMirror.Units);
			UpdateNativeScope(ringsMoved);
		}

		// The ruler's ticks follow the scale: rebuild once it has really changed (a few percent), not on every pan.
		private void OnNativeCameraChangedForRuler(object? sender, EventArgs e)
		{
			if (sender is not NativeMapView view || !NativeRulerLive) return;
			var scale = RangeRuler.MetersPerPixel(view.CenterLatitude, view.Zoom);
			if (double.IsNaN(_nativeRulerScale) || Math.Abs(scale / _nativeRulerScale - 1) > 0.03)
				UpdateNativeRuler(view);
		}

		private bool NativeRulerLive => _nativeScopeMirror is { RulerOn: true } && _nativeScopeReach.Reflectivity > 0;

		// Rings (when they moved), the ruler, the handles, and the style that draws them.
		private void UpdateNativeScope(bool rings)
		{
			if (_nativeScopeMirror is not { } scope || NativeMapHost.View is not { } view) return;
			var reach = _nativeScopeReach;
			if (rings)
			{
				if (reach.Reflectivity > 0)
					_nativeScope.SetData(RadarScope.RingsGeoJson(reach, scope.Rings, scope.Look, scope.Units));
				else
					_nativeScope.Clear();
			}

			var overlay = _nativeScopeOverlay;
			overlay.KnobSize = scope.Look.Knob;
			overlay.Ink = NativeRulerInk(scope);
			overlay.Casing = NativeIsLightTheme ? "#FFFFFF" : "#000000";
			overlay.Bead = NativeIsLightTheme ? "#1668C9" : "#4AA8FF";
			overlay.HandleShown = scope.Rings is { All: true, Dist: true } && scope.Look.Handle && reach.Reflectivity > 0;
			if (overlay.HandleShown)
			{
				var (lon, lat) = RadarScope.LabelHandleAt(reach, scope.Look.Bearing);
				overlay.HandleLongitude = lon;
				overlay.HandleLatitude = lat;
			}
			UpdateNativeRuler(view);
			view.MapStyle = ComposeNativeStyle();
		}

		// The ruler's geometry at the view's scale, its handles back on their tracks, and its chip.
		private void UpdateNativeRuler(NativeMapView view)
		{
			var overlay = _nativeScopeOverlay;
			overlay.RulerShown = NativeRulerLive;
			if (!NativeRulerLive || _nativeScopeMirror is not { } scope)
			{
				_nativeRuler.Clear();
				return;
			}
			var reach = _nativeScopeReach;
			_nativeRulerScale = RangeRuler.MetersPerPixel(view.CenterLatitude, view.Zoom);
			_nativeRuler.SetData(_nativeRangeRuler.GeoJson(reach, scope.Units, _nativeRulerScale));
			(overlay.KnobLongitude, overlay.KnobLatitude) = _nativeRangeRuler.KnobAt(reach);
			(overlay.BeadLongitude, overlay.BeadLatitude) = _nativeRangeRuler.BeadAt(reach);
			var chip = _nativeRangeRuler.Chip(reach, scope.Units);
			(overlay.ChipMain, overlay.ChipSub, overlay.ChipFaint, overlay.ChipNote) = chip;
		}

		private void OnNativeScopeHandleDragged(object? sender, (string Handle, GeoPoint At, bool Finished) drag)
		{
			if (_nativeScopeMirror is not { } scope || NativeMapHost.View is not { } view || _nativeScopeReach.Reflectivity <= 0) return;
			var reach = _nativeScopeReach;
			switch (drag.Handle)
			{
				case "handle":
					// The bearing only: the labels swing round, the handle stays on the outer ring. Saved when let go.
					var bearing = RadarScope.BearingFromSite(reach, drag.At.Longitude, drag.At.Latitude);
					if (bearing != scope.Look.Bearing) scope.SetLabelBearing(bearing);
					if (drag.Finished) ViewModel.Radar.RangeRings.OnLabelBearingDragged(bearing);
					break;
				case "knob":
					_nativeRangeRuler.DragKnob(reach, drag.At.Longitude, drag.At.Latitude);
					UpdateNativeRuler(view);
					break;
				case "bead":
					_nativeRangeRuler.DragBead(reach, drag.At.Longitude, drag.At.Latitude);
					UpdateNativeRuler(view);
					break;
			}
		}

		// The outline ring's and the ruler ink's colour: the user's Settings colour, else the theme's.
		private string NativeScopeRingColor(MapScopeMirror scope) =>
			scope.ScopeColor.Length > 0 ? scope.ScopeColor : NativeIsLightTheme ? "#0F7FB8" : "#9FE0FF";

		private string NativeRulerInk(MapScopeMirror scope) =>
			scope.ScopeColor.Length > 0 ? scope.ScopeColor : NativeIsLightTheme ? "#12161A" : "#E8EDF2";

		// radar-scope.js's ring and label layers, then radar-ruler.js's: every layer always present, a hidden one
		// filtered to nothing.
		private List<StyleLayer> NativeScopeLayers()
		{
			var layers = new List<StyleLayer>();
			if (_nativeScopeMirror is not { } scope) return layers;
			var light = NativeIsLightTheme;
			var rings = scope.Rings;
			var look = scope.Look;
			var reach = _nativeScopeReach;
			var ringColor = NativeScopeRingColor(scope);
			var distColor = look.Dist.Color.Length > 0 ? look.Dist.Color : light ? "#4B5563" : "#C7CDD4";
			var velColor = look.Vel.Color.Length > 0 ? look.Vel.Color : light ? "#C2410C" : "#FFA07A";
			var casing = light ? "#FFFFFF" : "#000000";
			const string layer = GeoJsonSource.DefaultLayerName;

			LineStyleLayer Ring(string id, string key, MapScopeMirror.RingLook ringLook, string color, bool shown) =>
				new(id, NativeScopeSource, layer, ColorRgba.FromHex(color), ringLook.Width)
				{
					Filter = shown ? NativeScopeFilters[key] : NativeScopeNone,
					Opacity = ringLook.Opacity,
					Dashes = NativeRingDashes.GetValueOrDefault(ringLook.Line),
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
				layers.Add(new SymbolStyleLayer(id, NativeScopeSource, layer, "label", look.Label.Size, labelColor.WithAlpha((float)look.Label.Opacity))
				{
					Filter = distShown ? NativeScopeFilters[key] : NativeScopeNone,
					Font = font,
					HaloColor = haloColor,
					HaloWidth = look.Label.Halo,
					Padding = 4,
					Offset = new System.Numerics.Vector2(0, (float)(em * look.Label.Size)),
				});
			}
			layers.Add(Ring("anvil-scope-vel", "vel", look.Vel, velColor, rings.All && rings.Vel && reach.Velocity > 0));
			var outlineShown = rings.All && rings.Refl;
			layers.Add(Ring("anvil-scope-site", "refl", NativeSiteRing, ringColor, rings.Site && !outlineShown));
			layers.Add(Ring("anvil-scope-refl", "refl", look.Refl, ringColor, outlineShown));

			// The ruler: a fat casing under every line (its legibility), the axis, the ticks, the range labels.
			var live = NativeRulerLive;
			var ink = ColorRgba.FromHex(NativeRulerInk(scope));
			FeatureFilter Ruler(string key) => live ? NativeScopeFilters[key] : NativeScopeNone;
			layers.Add(new LineStyleLayer("anvil-ruler-casing", NativeRulerSource, layer, ColorRgba.FromHex(casing), 4)
				{ Filter = Ruler("lines"), Opacity = 0.55 });
			layers.Add(new LineStyleLayer("anvil-ruler-axis", NativeRulerSource, layer, ink, 1.6) { Filter = Ruler("axis") });
			layers.Add(new LineStyleLayer("anvil-ruler-major", NativeRulerSource, layer, ink, 1.2) { Filter = Ruler("major") });
			layers.Add(new LineStyleLayer("anvil-ruler-minor", NativeRulerSource, layer, ink, 1.2) { Filter = Ruler("minor"), Opacity = 0.75 });
			layers.Add(new SymbolStyleLayer("anvil-ruler-labels", NativeRulerSource, layer, "label", 11, ink)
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
