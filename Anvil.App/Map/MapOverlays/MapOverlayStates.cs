// ===== STATES AND ISOLATION (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws states.js's masking from the same bundled polygons (Assets/Map/state-boundaries.geojson and the
// pre-dissolved conus-boundary.geojson), driven by the same StateIsolationViewModel:
//
//     MASK      one polygon: the WORLD as the outer ring, the region's outer ring(s) as holes, filled with the
//               basemap theme's water colour, drawn ABOVE THE LABELS (DrawsAboveLabels) so nothing outside shows.
//               With a backdrop on (see-through water) it is a Knockout fill, so the outside shows the backdrop.
//               Region = the isolated state, else CONUS when "Isolate CONUS" is on, else no mask at all.
//     OUTLINE   the isolated state's border, 1.2 px grey, also above the labels.
//     ARMED     ("Select to Isolate", nothing isolated yet) hovering a state paints it faintly with a bold outline and
//               shows the hand cursor; a click isolates it. An invisible fill of every state is what hover and click
//               query (FeatureQuery counts a layer the style draws, even at zero opacity).
//     FRAMING   a pick from the combo glides the camera to the state (0.45 of its size as margin, like states.js);
//               Fit to view frames the isolated state, else CONUS (0.04 margin). A map click keeps the zoom. A state
//               restored at launch is framed once the map is ready (MainWindow calls FrameRestoredState).
//     COVERAGE  the radar-site keys' gate (radar-sites.js setIsolation): with a region isolated, only the sites whose
//               range reaches it keep their keys. Set on the marker mirror whenever the region or the site list changes.
//
// - The hover and outline filters are kept per state name, so moving between states re-filters in place (no blink).
// - The hover tint (#4aa3ff) and outline grey (#8a8a8a) are theme.js's fallbacks for --anvil-state-hover and
//   --anvil-state-mask-outline: the native map does not read the page's CSS.
// - THE HAND CURSOR is decided here for the whole map: it shows over a hovered state or a radar-site key
//   (MapOverlaySiteKeys raises HoverChanged).
// - The state click is its own handler, apart from MapOverlayStack's: it only acts while armed, and a click on a
//   radar-site key is the key's.
// - NOT YET: states.js's pan/zoom lock to the region (setMaxBounds).

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.WinUI;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The state and CONUS mask, hover, click-to-isolate, framing and the site keys' coverage gate. See the
	/// file header.</summary>
	public sealed class MapOverlayStates : MapOverlay
	{
		private const string StatesSource = "anvil-states";
		private const string MaskSource = "anvil-state-mask";
		private const string HitLayer = "anvil-state-hit";

		// states.js's framing: margin as a fraction of the region's box, plus a pixel inset clear of the bars.
		private const double StateFitMargin = 0.45;
		private const double ConusFitMargin = 0.04;
		private static readonly ViewPadding FitPadding = new(Left: 40, Top: 60, Right: 40, Bottom: 110);

		private static readonly FeatureFilter NoState = FeatureFilter.Is("name", "\u0000none");

		private readonly MapViewModel _viewModel;
		private readonly MapOverlaySiteKeys _siteKeys;
		private readonly MapMarkersMirror? _markers;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;
		private readonly GeoJsonSource _states = new();
		private readonly GeoJsonSource _mask = new();

		// The bundled polygons' outer rings, by state name, and CONUS's; null until loaded.
		private Dictionary<string, List<double[][]>>? _stateRings;
		private List<double[][]>? _conusRings;
		private Task? _load;

		// One filter per state name (hover and outline).
		private readonly Dictionary<string, FeatureFilter> _filters = new();

		private string? _hovered;
		private bool _hoverBusy;
		private MapPointerEventArgs? _hoverNext;

		// The state a map click just isolated: that change keeps the zoom instead of framing.
		private string? _clicked;

		// A launch-restored state waits for the map to be ready, then for the polygons, before it is framed.
		private bool _framePending;

		/// <param name="markers">The marker mirror the coverage gate is set on, or null when the map service has none.</param>
		public MapOverlayStates(MapViewModel viewModel, MapOverlaySiteKeys siteKeys, MapMarkersMirror? markers,
			NativeMapHost host, ILogger logger)
		{
			_viewModel = viewModel;
			_siteKeys = siteKeys;
			_markers = markers;
			_host = host;
			_logger = logger;

			viewModel.StateIso.PropertyChanged += OnStateIsolationChanged;
			viewModel.FitToViewRequested += (_, _) =>
			{
				if (_host.View is { } view) FrameRegion(view, instant: false);
			};
			// Not the states' own, but the map key's other camera button, kept beside Fit to view.
			viewModel.ResetOrientationRequested += (_, _) => _host.View?.ResetOrientation();
			siteKeys.HoverChanged += (sender, _) =>
			{
				if (sender is NativeMapView view) UpdateHandCursor(view);
			};
			if (markers is not null)
			{
				markers.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(MapMarkersMirror.Keys)) UpdateCoverage();
				};
			}
		}

		private StateIsolationViewModel Iso => _viewModel.StateIso;

		private void OnStateIsolationChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (_host.View is not { } view) return;
			if (e.PropertyName is not (nameof(StateIsolationViewModel.SelectedState) or nameof(StateIsolationViewModel.IsArmed)
				or nameof(StateIsolationViewModel.IsConusIsolated))) return;

			UpdateMask();
			if (!Iso.IsArmed || Iso.HasIsolatedState)
				SetHovered(view, null);
			RaiseChanged();

			// A pick from the combo frames the state; the click that made it keeps the zoom (states.js does both).
			if (e.PropertyName == nameof(StateIsolationViewModel.SelectedState) && Iso.SelectedState is { } picked)
			{
				if (picked == _clicked)
					_clicked = null;
				else
					FrameRegion(view, instant: false);
			}
		}

		public override async Task StartAsync(NativeMapView view)
		{
			view.AddSource(StatesSource, _states);
			view.AddSource(MaskSource, _mask);
			view.MapClicked += OnMapClicked;
			view.MapPointerMoved += OnPointerMoved;
			view.MapPointerExited += OnPointerExited;
			try
			{
				await (_load ??= LoadAsync());
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "NativeMaps could not load the state polygons");
				_load = null; // try again next time the view loads
				return;
			}
			UpdateMask();
			if (ReferenceEquals(_host.View, view))
			{
				RaiseChanged();
				if (_framePending) FrameRegion(view, instant: true);
			}
		}

		public override void Stop(NativeMapView view)
		{
			view.MapClicked -= OnMapClicked;
			view.MapPointerMoved -= OnPointerMoved;
			view.MapPointerExited -= OnPointerExited;
			view.RemoveSource(StatesSource);
			view.RemoveSource(MaskSource);
			_hovered = null;
		}

		/// <summary>The map is ready, once per run: a state restored from settings is framed now (or once the polygons
		/// are in), as the page framed it on its own replay.</summary>
		public void FrameRestoredState(NativeMapView view)
		{
			if (!Iso.HasIsolatedState) return;
			if (_stateRings is null) _framePending = true;
			else FrameRegion(view, instant: true);
		}

		// The two bundled files, read and parsed off the UI thread. The states file also feeds the hover/click/outline source.
		private async Task LoadAsync()
		{
			var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Map");
			var (statesBytes, stateRings, conusRings) = await Task.Run(() =>
			{
				var states = File.ReadAllBytes(Path.Combine(folder, "state-boundaries.geojson"));
				var conus = File.ReadAllBytes(Path.Combine(folder, "conus-boundary.geojson"));
				var byName = new Dictionary<string, List<double[][]>>(StringComparer.Ordinal);
				using (var doc = JsonDocument.Parse(states))
				{
					foreach (var feature in doc.RootElement.GetProperty("features").EnumerateArray())
					{
						if (feature.GetProperty("properties").TryGetProperty("name", out var name) && name.GetString() is { } n)
							byName[n] = OuterRings(feature.GetProperty("geometry"));
					}
				}
				List<double[][]> conusOuter;
				using (var doc = JsonDocument.Parse(conus))
					conusOuter = OuterRings(doc.RootElement.GetProperty("features")[0].GetProperty("geometry"));
				_states.SetData(states);
				return (states, byName, conusOuter);
			});
			_stateRings = stateRings;
			_conusRings = conusRings;
			_logger.LogInformation("NativeMaps states: {States} states, {Bytes} bytes; CONUS {Rings} rings",
				stateRings.Count, statesBytes.Length, conusRings.Count);
		}

		// A Polygon's or MultiPolygon's outer rings (a state's own lakes are left out, as in states.js), as [lon, lat] pairs.
		private static List<double[][]> OuterRings(JsonElement geometry)
		{
			static double[][] Ring(JsonElement ring) =>
				ring.EnumerateArray().Select(p => new[] { p[0].GetDouble(), p[1].GetDouble() }).ToArray();
			var rings = new List<double[][]>();
			var coordinates = geometry.GetProperty("coordinates");
			switch (geometry.GetProperty("type").GetString())
			{
				case "Polygon":
					rings.Add(Ring(coordinates[0]));
					break;
				case "MultiPolygon":
					foreach (var polygon in coordinates.EnumerateArray())
						rings.Add(Ring(polygon[0]));
					break;
			}
			return rings;
		}

		// The rings the mask cuts out now: the isolated state, else CONUS if it is on, else none (no mask).
		private List<double[][]>? RegionRings()
		{
			if (Iso.SelectedState is { } name && _stateRings?.TryGetValue(name, out var state) == true)
				return state;
			return Iso.IsConusIsolated ? _conusRings : null;
		}

		// The world as the outer ring and the region's rings as holes (states.js's buildMask).
		private void UpdateMask()
		{
			// The radar-site keys' coverage gate follows the same region.
			UpdateCoverage();
			if (RegionRings() is not { Count: > 0 } rings)
			{
				_mask.Clear();
				return;
			}
			var json = new StringBuilder("""{"type":"Polygon","coordinates":[[[-180,-85.05],[180,-85.05],[180,85.05],[-180,85.05],[-180,-85.05]]""");
			foreach (var ring in rings)
			{
				json.Append(",[");
				json.AppendJoin(',', ring.Select(p => string.Create(CultureInfo.InvariantCulture, $"[{p[0]:R},{p[1]:R}]")));
				json.Append(']');
			}
			json.Append("]}");
			_mask.SetData(json.ToString());
		}

		// The coverage gate: with a region isolated, only the sites whose range reaches it keep their keys.
		private void UpdateCoverage()
		{
			if (_markers is not { } markers) return;
			if (RegionRings() is not { Count: > 0 } rings)
			{
				markers.SetCoverage(null);
				return;
			}
			markers.SetCoverage(markers.Keys
				.Where(k => MapMarkersMirror.CoverageDistanceMeters(k.Longitude, k.Latitude, rings) <= MapMarkersMirror.CoverageMeters)
				.Select(k => k.Id)
				.ToList());
		}

		private FeatureFilter FilterFor(string? name)
		{
			if (name is null) return NoState;
			if (!_filters.TryGetValue(name, out var filter))
				_filters[name] = filter = FeatureFilter.Is("name", name);
			return filter;
		}

		// states.js's layers, drawn above the labels: hover (while armed), the mask, the outline.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var layers = new List<StyleLayer>();
			if (_stateRings is null) return layers;
			const string states = GeoJsonSource.DefaultLayerName;

			if (Iso.IsArmed && !Iso.HasIsolatedState)
			{
				var hover = ColorRgba.FromHex("#4AA3FF");
				var hovered = FilterFor(_hovered);
				layers.Add(new FillStyleLayer(HitLayer, StatesSource, states, hover) { Opacity = 0 });
				layers.Add(new FillStyleLayer("anvil-state-hover-fill", StatesSource, states, hover)
					{ Filter = hovered, Opacity = 0.12, DrawsAboveLabels = true });
				layers.Add(new LineStyleLayer("anvil-state-hover-line", StatesSource, states, hover, 3)
					{ Filter = hovered, Opacity = 0.9, DrawsAboveLabels = true });
			}
			if (RegionRings() is { Count: > 0 })
			{
				// The theme's own water colour, so the mask reads as sea, as states.js reads it off the water layer.
				// With a backdrop on, that colour is see-through: the mask then KNOCKS OUT what lies under it (as the lakes
				// do) so the outside shows the backdrop like the ocean, instead of only dimming the map over it.
				var water = basemap.Layers.OfType<FillStyleLayer>().FirstOrDefault(l => l.Id == "water")?.Color
					?? ColorRgba.FromHex("#1C1C1C");
				layers.Add(new FillStyleLayer("anvil-state-mask", MaskSource, GeoJsonSource.DefaultLayerName, water)
					{ DrawsAboveLabels = true, Knockout = water.A < 1 });
			}
			if (Iso.SelectedState is { } isolated)
			{
				layers.Add(new LineStyleLayer("anvil-state-outline", StatesSource, states, ColorRgba.FromHex("#8A8A8A"), 1.2)
					{ Filter = FilterFor(isolated), DrawsAboveLabels = true });
			}
			return layers;
		}

		// The state under a point (the invisible every-state fill), or null.
		private static async Task<string?> StateAtAsync(NativeMapView view, Windows.Foundation.Point position)
		{
			var hits = await view.QueryFeaturesAsync(position, tolerancePixels: 0);
			return hits.Where(h => h.Layer.Id == HitLayer)
				.Select(h => h.Properties.TryGetValue("name", out var name) ? name as string : null)
				.FirstOrDefault(name => name != null);
		}

		private async void OnMapClicked(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view || !Iso.IsArmed || Iso.HasIsolatedState) return;
			try
			{
				// A click on a radar-site key is the key's, not the state's under it.
				if (_siteKeys.KeyAt(view, e.Position) is not null) return;
				if (await StateAtAsync(view, e.Position) is not { } name) return;
				// The same as picking it in the combo (so the page isolates it too), but keeping the zoom: the click was
				// already over the state.
				_clicked = name;
				Iso.SelectedState = name;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps state click failed");
			}
		}

		// One query at a time: moves that arrive meanwhile keep only the latest, asked as soon as the query finishes.
		private async void OnPointerMoved(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view || !Iso.IsArmed || Iso.HasIsolatedState) return;
			if (_hoverBusy)
			{
				_hoverNext = e;
				return;
			}
			_hoverBusy = true;
			try
			{
				var next = e;
				while (next != null)
				{
					_hoverNext = null;
					var name = await StateAtAsync(view, next.Position);
					if (Iso.IsArmed && !Iso.HasIsolatedState)
						SetHovered(view, name);
					next = _hoverNext;
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps state hover failed");
			}
			finally
			{
				_hoverBusy = false;
			}
		}

		private void OnPointerExited(object? sender, EventArgs e)
		{
			if (sender is NativeMapView view) SetHovered(view, null);
		}

		private void SetHovered(NativeMapView view, string? name)
		{
			var changed = name != _hovered;
			_hovered = name;
			UpdateHandCursor(view);
			if (changed) RaiseChanged();
		}

		// The whole map's hand cursor: over a hovered state or a radar-site key.
		private void UpdateHandCursor(NativeMapView view) =>
			view.ShowsHandCursor = _hovered is not null || _siteKeys.IsHovering;

		// Glide (or jump) to the isolated state, else CONUS, with states.js's margins. Nothing to frame without polygons.
		private void FrameRegion(NativeMapView view, bool instant)
		{
			_framePending = false;
			var isolated = Iso.SelectedState is { } name && _stateRings?.ContainsKey(name) == true;
			var rings = isolated ? _stateRings![Iso.SelectedState!] : _conusRings;
			if (rings is not { Count: > 0 }) return;
			var (west, south, east, north) = RingsBox(rings);
			var margin = isolated ? StateFitMargin : ConusFitMargin;
			var dx = (east - west) * margin;
			var dy = (north - south) * margin;
			view.FitBounds(new GeoPoint(west - dx, Math.Max(-85, south - dy)), new GeoPoint(east + dx, Math.Min(85, north + dy)),
				FitPadding, maxZoom: 16, duration: instant ? TimeSpan.Zero : null);
		}

		// The rings' box, plain west-to-east. The map is one world that does not wrap, so a state across the date line
		// (Alaska: its western Aleutians are at the world's far east edge) gets a box nearly the world's width, and framing
		// it shows the whole state, both ends, the way the full map would (DevJohn, 2026-12-08).
		private static (double West, double South, double East, double North) RingsBox(List<double[][]> rings)
		{
			double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
			foreach (var point in rings.SelectMany(r => r))
			{
				minX = Math.Min(minX, point[0]);
				maxX = Math.Max(maxX, point[0]);
				minY = Math.Min(minY, point[1]);
				maxY = Math.Max(maxY, point[1]);
			}
			return (minX, minY, maxX, maxY);
		}
	}
}
