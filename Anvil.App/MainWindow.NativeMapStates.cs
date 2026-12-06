// ===== NATIVE-MAP (bolt-on) states + isolation, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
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
//               restored at launch is framed once the page has handed over its camera.
//
// • The hover / outline filters are kept per state name, so moving between states re-filters in place (no blink).
// • The hover tint (#4aa3ff) and outline grey (#8a8a8a) are theme.js's fallbacks for --anvil-state-hover and
//   --anvil-state-mask-outline: the native map does not read the page's CSS.
// • NOT YET: states.js's pan/zoom lock to the region (setMaxBounds), and the radar-site coverage filter it feeds.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.WinUI;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeStatesSource = "anvil-states";
		private const string NativeStateMaskSource = "anvil-state-mask";
		private const string NativeStateHitLayer = "anvil-state-hit";

		// states.js's framing: margin as a fraction of the region's box, plus a pixel inset clear of the bars.
		private const double NativeStateFitMargin = 0.45;
		private const double NativeConusFitMargin = 0.04;
		private static readonly ViewPadding NativeFitPadding = new(Left: 40, Top: 60, Right: 40, Bottom: 110);

		private readonly GeoJsonSource _nativeStates = new();
		private readonly GeoJsonSource _nativeStateMask = new();

		// The bundled polygons' outer rings, by state name, and CONUS's; null until loaded.
		private Dictionary<string, List<double[][]>>? _nativeStateRings;
		private List<double[][]>? _nativeConusRings;
		private Task? _nativeStatesLoad;

		// One filter per state name (hover and outline), and the one that matches nothing.
		private readonly Dictionary<string, FeatureFilter> _nativeStateFilters = new();
		private static readonly FeatureFilter NativeNoState = FeatureFilter.Is("name", "\u0000none");

		private string? _nativeHoveredState;
		private bool _nativeStateHoverBusy;
		private MapPointerEventArgs? _nativeStateHoverNext;

		// The state a native map click just isolated: that change keeps the zoom instead of framing.
		private string? _nativeStateClicked;

		// A launch-restored state waits for the page's camera, then for the polygons, before it is framed.
		private bool _nativeStateFramePending;

		// Called once from InitNativeMap.
		private void InitNativeStates()
		{
			ViewModel.StateIso.PropertyChanged += OnStateIsolationChangedForNativeMap;
			ViewModel.FitToViewRequested += (_, _) =>
			{
				if (NativeMapHost.View is { } view) FrameNativeRegion(view, instant: false);
			};
		}

		private void OnStateIsolationChangedForNativeMap(object? sender, PropertyChangedEventArgs e)
		{
			if (NativeMapHost.View is not { } view) return;
			if (e.PropertyName is not (nameof(StateIsolationViewModel.SelectedState) or nameof(StateIsolationViewModel.IsArmed)
				or nameof(StateIsolationViewModel.IsConusIsolated))) return;

			UpdateNativeStateMask();
			if (!ViewModel.StateIso.IsArmed || ViewModel.StateIso.HasIsolatedState)
				SetNativeHoveredState(view, null);
			view.MapStyle = ComposeNativeStyle();

			// A pick from the combo frames the state; the native click that made it keeps the zoom (states.js does both).
			if (e.PropertyName == nameof(StateIsolationViewModel.SelectedState) && ViewModel.StateIso.SelectedState is { } picked)
			{
				if (picked == _nativeStateClicked)
					_nativeStateClicked = null;
				else
					FrameNativeRegion(view, instant: false);
			}
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeStatesAsync(NativeMapView view)
		{
			view.AddSource(NativeStatesSource, _nativeStates);
			view.AddSource(NativeStateMaskSource, _nativeStateMask);
			view.MapClicked += OnNativeMapClickedForStates;
			view.MapPointerMoved += OnNativeMapPointerMovedForStates;
			view.MapPointerExited += OnNativeMapPointerExitedForStates;
			try
			{
				await (_nativeStatesLoad ??= LoadNativeStatesAsync());
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "NativeMaps could not load the state polygons");
				_nativeStatesLoad = null; // try again next time the view loads
				return;
			}
			UpdateNativeStateMask();
			if (ReferenceEquals(NativeMapHost.View, view))
			{
				view.MapStyle = ComposeNativeStyle();
				if (_nativeStateFramePending) FrameNativeRegion(view, instant: true);
			}
		}

		private void StopNativeStates(NativeMapView view)
		{
			view.MapClicked -= OnNativeMapClickedForStates;
			view.MapPointerMoved -= OnNativeMapPointerMovedForStates;
			view.MapPointerExited -= OnNativeMapPointerExitedForStates;
			view.RemoveSource(NativeStatesSource);
			view.RemoveSource(NativeStateMaskSource);
			_nativeHoveredState = null;
		}

		// From OnMapReadyForNativeMapAsync: the page's camera just arrived. A state restored from settings is framed now
		// (or once the polygons are in), as the page frames it on its own replay.
		private void FrameNativeRestoredState(NativeMapView view)
		{
			if (!ViewModel.StateIso.HasIsolatedState) return;
			if (_nativeStateRings is null) _nativeStateFramePending = true;
			else FrameNativeRegion(view, instant: true);
		}

		// The two bundled files, read and parsed off the UI thread. The states file also feeds the hover/click/outline source.
		private async Task LoadNativeStatesAsync()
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
				_nativeStates.SetData(states);
				return (states, byName, conusOuter);
			});
			_nativeStateRings = stateRings;
			_nativeConusRings = conusRings;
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
		private List<double[][]>? NativeRegionRings()
		{
			var iso = ViewModel.StateIso;
			if (iso.SelectedState is { } name && _nativeStateRings?.TryGetValue(name, out var state) == true)
				return state;
			return iso.IsConusIsolated ? _nativeConusRings : null;
		}

		// The world as the outer ring and the region's rings as holes (states.js's buildMask).
		private void UpdateNativeStateMask()
		{
			// The radar-site keys' coverage gate follows the same region (MainWindow.NativeMapMarkers.cs).
			UpdateNativeSiteCoverage();
			if (NativeRegionRings() is not { Count: > 0 } rings)
			{
				_nativeStateMask.Clear();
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
			_nativeStateMask.SetData(json.ToString());
		}

		private FeatureFilter NativeStateFilter(string? name)
		{
			if (name is null) return NativeNoState;
			if (!_nativeStateFilters.TryGetValue(name, out var filter))
				_nativeStateFilters[name] = filter = FeatureFilter.Is("name", name);
			return filter;
		}

		// states.js's layers, appended last and drawn above the labels: hover (while armed), the mask, the outline.
		private List<StyleLayer> NativeStateLayers(NativeMapStyle basemap)
		{
			var iso = ViewModel.StateIso;
			var layers = new List<StyleLayer>();
			if (_nativeStateRings is null) return layers;
			const string states = GeoJsonSource.DefaultLayerName;

			if (iso.IsArmed && !iso.HasIsolatedState)
			{
				var hover = ColorRgba.FromHex("#4AA3FF");
				var hovered = NativeStateFilter(_nativeHoveredState);
				layers.Add(new FillStyleLayer(NativeStateHitLayer, NativeStatesSource, states, hover) { Opacity = 0 });
				layers.Add(new FillStyleLayer("anvil-state-hover-fill", NativeStatesSource, states, hover)
					{ Filter = hovered, Opacity = 0.12, DrawsAboveLabels = true });
				layers.Add(new LineStyleLayer("anvil-state-hover-line", NativeStatesSource, states, hover, 3)
					{ Filter = hovered, Opacity = 0.9, DrawsAboveLabels = true });
			}
			if (NativeRegionRings() is { Count: > 0 })
			{
				// The theme's own water colour, so the mask reads as sea, as states.js reads it off the water layer.
				// With a backdrop on, that colour is see-through: the mask then KNOCKS OUT what lies under it (as the lakes
				// do) so the outside shows the backdrop like the ocean, instead of only dimming the map over it.
				var water = basemap.Layers.OfType<FillStyleLayer>().FirstOrDefault(l => l.Id == "water")?.Color
					?? ColorRgba.FromHex("#1C1C1C");
				layers.Add(new FillStyleLayer("anvil-state-mask", NativeStateMaskSource, GeoJsonSource.DefaultLayerName, water)
					{ DrawsAboveLabels = true, Knockout = water.A < 1 });
			}
			if (iso.SelectedState is { } isolated)
			{
				layers.Add(new LineStyleLayer("anvil-state-outline", NativeStatesSource, states, ColorRgba.FromHex("#8A8A8A"), 1.2)
					{ Filter = NativeStateFilter(isolated), DrawsAboveLabels = true });
			}
			return layers;
		}

		// The state under a point (the invisible every-state fill), or null.
		private static async Task<string?> NativeStateAtAsync(NativeMapView view, Windows.Foundation.Point position)
		{
			var hits = await view.QueryFeaturesAsync(position, tolerancePixels: 0);
			return hits.Where(h => h.Layer.Id == NativeStateHitLayer)
				.Select(h => h.Properties.TryGetValue("name", out var name) ? name as string : null)
				.FirstOrDefault(name => name != null);
		}

		private async void OnNativeMapClickedForStates(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view || !ViewModel.StateIso.IsArmed || ViewModel.StateIso.HasIsolatedState) return;
			try
			{
				// A click on a radar-site key is the key's (MainWindow.NativeMapSiteKeys.cs), not the state's under it.
				if (NativeSiteKeyAt(view, e.Position) is not null) return;
				if (await NativeStateAtAsync(view, e.Position) is not { } name) return;
				// The same as picking it in the combo (so the page isolates it too), but keeping the zoom: the click was
				// already over the state.
				_nativeStateClicked = name;
				ViewModel.StateIso.SelectedState = name;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps state click failed");
			}
		}

		// One query at a time: moves that arrive meanwhile keep only the latest, asked as soon as the query finishes.
		private async void OnNativeMapPointerMovedForStates(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view || !ViewModel.StateIso.IsArmed || ViewModel.StateIso.HasIsolatedState) return;
			if (_nativeStateHoverBusy)
			{
				_nativeStateHoverNext = e;
				return;
			}
			_nativeStateHoverBusy = true;
			try
			{
				var next = e;
				while (next != null)
				{
					_nativeStateHoverNext = null;
					var name = await NativeStateAtAsync(view, next.Position);
					if (ViewModel.StateIso.IsArmed && !ViewModel.StateIso.HasIsolatedState)
						SetNativeHoveredState(view, name);
					next = _nativeStateHoverNext;
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps state hover failed");
			}
			finally
			{
				_nativeStateHoverBusy = false;
			}
		}

		private void OnNativeMapPointerExitedForStates(object? sender, EventArgs e)
		{
			if (sender is NativeMapView view) SetNativeHoveredState(view, null);
		}

		private void SetNativeHoveredState(NativeMapView view, string? name)
		{
			view.ShowsHandCursor = name != null || _nativeKeyHover is not null;
			if (name == _nativeHoveredState) return;
			_nativeHoveredState = name;
			view.MapStyle = ComposeNativeStyle();
		}

		// Glide (or jump) to the isolated state, else CONUS, with states.js's margins. Nothing to frame without polygons.
		private void FrameNativeRegion(NativeMapView view, bool instant)
		{
			_nativeStateFramePending = false;
			var isolated = ViewModel.StateIso.SelectedState is { } name && _nativeStateRings?.ContainsKey(name) == true;
			var rings = isolated ? _nativeStateRings![ViewModel.StateIso.SelectedState!] : _nativeConusRings;
			if (rings is not { Count: > 0 }) return;
			var (west, south, east, north) = NativeRingsBox(rings);
			var margin = isolated ? NativeStateFitMargin : NativeConusFitMargin;
			var dx = (east - west) * margin;
			var dy = (north - south) * margin;
			view.FitBounds(new GeoPoint(west - dx, Math.Max(-85, south - dy)), new GeoPoint(east + dx, Math.Min(85, north + dy)),
				NativeFitPadding, maxZoom: 16, duration: instant ? TimeSpan.Zero : null);
		}

		// The rings' box, measured the narrower way round the world, so Alaska (172E to 130W) is about 59 degrees wide
		// and not 360: states.js's bboxOfRings, including its guard that only a span over 180 degrees can be wrapped.
		private static (double West, double South, double East, double North) NativeRingsBox(List<double[][]> rings)
		{
			double minY = double.MaxValue, maxY = double.MinValue;
			double minRaw = double.MaxValue, maxRaw = double.MinValue, minWrap = double.MaxValue, maxWrap = double.MinValue;
			foreach (var point in rings.SelectMany(r => r))
			{
				var (x, y) = (point[0], point[1]);
				minRaw = Math.Min(minRaw, x);
				maxRaw = Math.Max(maxRaw, x);
				var wrapped = x < 0 ? x + 360 : x;
				minWrap = Math.Min(minWrap, wrapped);
				maxWrap = Math.Max(maxWrap, wrapped);
				minY = Math.Min(minY, y);
				maxY = Math.Max(maxY, y);
			}
			return maxRaw - minRaw > 180 && maxWrap - minWrap < maxRaw - minRaw
				? (minWrap, minY, maxWrap, maxY)
				: (minRaw, minY, maxRaw, maxY);
		}
	}
}
