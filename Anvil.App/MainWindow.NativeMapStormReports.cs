// ===== NATIVE-MAP (bolt-on) storm reports, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the SPC storm reports from the same cached file MapLibre fetches (StormReportService), with
// storm-reports.js's look, and a click on a dot opens the map popup card (MapPopupCard, the user's option B):
//
//     per type   a dot in the type's colour (StormReportPopup.Kinds), radius 4 px at zoom 3, 6 at 7, 8 at 10,
//                a 1.5 px white ring, both at the section's opacity
//     drawn      type ticked AND a mode that shows reports running (StormReportsViewModel.IsModeActive)
//     on top     above the labels and the state mask, as in storm-reports.js: they are read AGAINST everything else
//
// • WHEN: the file is read on view load and whenever DataUrl is raised (a new day, or a live refresh rewriting it). The
//   ticks, the mode and the opacity re-style live. All three layers are always present; an unticked type gets a filter
//   that matches nothing, so a tick only re-filters in place (no blink), as MainWindow.NativeMapDiscussions.cs does.
// • CLICK (MainWindow.NativeMapClicks.cs, which every other overlay yields to for a dot): the topmost dot under the
//   click opens its card. The list's row click flies there and opens the same card (storm-reports.js focus).
// • The card closes when the day changes, since its report may be gone.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Features;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.WinUI;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeReportsSource = "anvil-reports";

		// The row click zooms in to this at most, never out (storm-reports.js focus).
		private const double NativeReportFocusZoom = 9;

		private static readonly ZoomValue NativeReportRadius = ZoomValue.Linear((3, 4), (7, 6), (10, 8));

		private readonly GeoJsonSource _nativeReports = new();

		// Its OWN one-read-at-a-time lock, not the alerts' shared one: the reports are a small point file, and in a Reports
		// only range they waited behind a week of warning, discussion and tropical polygons being parsed (2026-12-07).
		private readonly System.Threading.SemaphoreSlim _nativeReportRead = new(1, 1);

		// The file's reports as read, for the list's row click: its card needs the remark, which the row does not carry.
		private IReadOnlyList<(GeoPoint At, Dictionary<string, object> Properties)> _nativeReportFeatures = [];

		// One filter per type, and one that matches nothing for a type that is not drawn. Kept, so restyling keeps the tiles.
		private readonly Dictionary<string, FeatureFilter> _nativeReportFilters =
			StormReportPopup.Kinds.ToDictionary(k => k.Id, k => FeatureFilter.Is("kind", k.Id));
		private static readonly FeatureFilter NativeReportNone = FeatureFilter.Is("kind", "");

		// Called once from InitNativeMap.
		private void InitNativeStormReports()
		{
			var reports = ViewModel.StormReports;
			reports.PropertyChanged += (_, e) =>
			{
				if (NativeMapHost.View is not { } view) return;
				switch (e.PropertyName)
				{
					case nameof(StormReportsViewModel.DataUrl):
						NativeMapHost.ClosePopup();
						_ = ReadNativeReportsAsync();
						break;
					case nameof(StormReportsViewModel.ShowTornado) or nameof(StormReportsViewModel.ShowWind)
						or nameof(StormReportsViewModel.ShowHail) or nameof(StormReportsViewModel.IsModeActive)
						or nameof(StormReportsViewModel.Opacity):
						view.MapStyle = ComposeNativeStyle();
						break;
				}
			};
			reports.FocusRequested += OnStormReportFocusRequestedForNativeMap;
			// Same dots, fuller remarks: read the file again, and leave an open card where it is.
			reports.RemarksUpdated += (_, _) => { if (NativeMapHost.View is not null) _ = ReadNativeReportsAsync(); };
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeStormReportsAsync(NativeMapView view)
		{
			view.AddSource(NativeReportsSource, _nativeReports);
			await ReadNativeReportsAsync();
		}

		private void StopNativeStormReports(NativeMapView view) => view.RemoveSource(NativeReportsSource);

		// The page loads https://stormreports/<file>; the same file sits in StormReportService's cache folder.
		private async Task ReadNativeReportsAsync()
		{
			var url = ViewModel.StormReports.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_stormReportService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			var waited = System.Diagnostics.Stopwatch.StartNew();
			await _nativeReportRead.WaitAsync();
			var waitMs = waited.ElapsedMilliseconds;
			try
			{
				if (path is null || !File.Exists(path))
				{
					_nativeReports.Clear();
					_nativeReportFeatures = [];
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				_nativeReportFeatures = await Task.Run(() =>
				{
					_nativeReports.SetData(bytes);
					return ReadReportFeatures(bytes);
				});
				_logger.LogInformation("NativeMaps storm reports: {Count} dots (waited {Wait} ms, read {Read} ms)",
					_nativeReports.ShapeCount, waitMs, waited.ElapsedMilliseconds - waitMs);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the storm reports file");
			}
			finally
			{
				_nativeReportRead.Release();
			}
		}

		// Each point feature's position and its string properties (StormReportService writes only strings).
		private static List<(GeoPoint, Dictionary<string, object>)> ReadReportFeatures(byte[] bytes)
		{
			var features = new List<(GeoPoint, Dictionary<string, object>)>();
			using var document = JsonDocument.Parse(bytes);
			if (!document.RootElement.TryGetProperty("features", out var list) || list.ValueKind != JsonValueKind.Array)
				return features;
			foreach (var feature in list.EnumerateArray())
			{
				if (!feature.TryGetProperty("geometry", out var geometry) || geometry.ValueKind != JsonValueKind.Object
					|| !geometry.TryGetProperty("coordinates", out var c) || c.ValueKind != JsonValueKind.Array || c.GetArrayLength() < 2)
					continue;
				var properties = new Dictionary<string, object>();
				if (feature.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object)
				{
					foreach (var property in p.EnumerateObject())
					{
						if (property.Value.ValueKind == JsonValueKind.String)
							properties[property.Name] = property.Value.GetString() ?? "";
					}
				}
				features.Add((new GeoPoint(c[0].GetDouble(), c[1].GetDouble()), properties));
			}
			return features;
		}

		// For the shared click (MainWindow.NativeMapClicks.cs): the topmost report dot under the click, as its card and the
		// dot's own point (the tip sits on the dot, not where the click landed). Null when no dot was hit. FeatureHit
		// carries properties only, so the point comes from the file's features (same kind, time, place and remark).
		private (GeoPoint At, MapPopup Popup)? NativeStormReportCard(IReadOnlyList<FeatureHit> hits)
		{
			var hit = hits.FirstOrDefault(h => h.Source == NativeReportsSource && h.Layer is CircleStyleLayer);
			if (hit is null || FindNativeReport(hit.Properties) is not { } report) return null;
			return (report.At, NativeStormReportPopup(report.At, report.Properties));
		}

		// A report's card. In a Reports only range it carries "Load radar here" (step 2 of Reports only, 2026-12-07).
		private MapPopup NativeStormReportPopup(GeoPoint at, IReadOnlyDictionary<string, object> properties)
		{
			var popup = StormReportPopup.For(properties, ViewModel.StormReports.LoadedDay);
			if (!ViewModel.CanLoadRadarAtReport
				|| StormReportPopup.MomentOf(properties, ViewModel.StormReports.LoadedDay) is not { } moment) return popup;
			return popup with { ActionText = "Load radar here", Action = () => _ = LoadRadarAtReportAsync(at, moment) };
		}

		// "Load radar here": the Timeframe window opens on two hours around the report at its nearest radar, and loads
		// only on its Load. The Reports only range stays (PastCastSpan keeps it through this one load).
		private async Task LoadRadarAtReportAsync(GeoPoint at, DateTimeOffset moment)
		{
			try
			{
				var window = MapViewModel.ReportRadarWindow(moment);
				var site = ViewModel.NearestRadarAt(at.Latitude, at.Longitude, window.StartUtc);
				if (await Dialogs.PastCastTimeframeDialog.ShowAsync(NativeMapHost, ViewModel, radarWindow: window)
					!= Dialogs.PastCastTimeframeLoad.Radar) return;
				if (await ViewModel.LoadRadarAtReportAsync(site)) NativeMapHost.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
			}
			catch (Exception ex)
			{
				// Started from a click, with nothing to await it: never let it take the app down.
				_logger.LogWarning(ex, "Load radar here failed");
			}
		}

		private (GeoPoint At, Dictionary<string, object> Properties)? FindNativeReport(IReadOnlyDictionary<string, object> properties)
		{
			string Text(IReadOnlyDictionary<string, object> p, string key) => p.TryGetValue(key, out var v) ? v as string ?? "" : "";
			foreach (var feature in _nativeReportFeatures)
			{
				if (Text(feature.Properties, "kind") == Text(properties, "kind") && Text(feature.Properties, "time") == Text(properties, "time")
					&& Text(feature.Properties, "loc") == Text(properties, "loc") && Text(feature.Properties, "com") == Text(properties, "com"))
					return feature;
			}
			return null;
		}

		// A list row: fly there (zooming in to 9 at most, never out) and open the report's card, as a click on its dot.
		private void OnStormReportFocusRequestedForNativeMap(object? sender, StormReportItem report)
		{
			if (NativeMapHost.View is not { } view) return;
			if (!double.IsFinite(report.Lon) || !double.IsFinite(report.Lat)) return;
			var at = new GeoPoint(report.Lon, report.Lat);
			view.GlideTo(WebMercator.ToWorld(at), Math.Max(view.Zoom, NativeReportFocusZoom), TimeSpan.FromMilliseconds(900));
			foreach (var feature in _nativeReportFeatures)
			{
				if (Math.Abs(feature.At.Longitude - report.Lon) < 1e-6 && Math.Abs(feature.At.Latitude - report.Lat) < 1e-6
					&& feature.Properties.TryGetValue("kind", out var kind) && (string)kind == report.Kind
					&& feature.Properties.TryGetValue("time", out var time) && (string)time == report.Time)
				{
					NativeMapHost.ShowPopup(feature.At, NativeStormReportPopup(feature.At, feature.Properties));
					return;
				}
			}
		}

		// storm-reports.js's three circle layers. Present whenever the file has reports, each type matching nothing while
		// it is not drawn; above the labels and the mask, like the MapLibre dots that sit on top of everything.
		private List<StyleLayer> NativeStormReportLayers()
		{
			var vm = ViewModel.StormReports;
			var layers = new List<StyleLayer>();
			var opacity = vm.Opacity;
			foreach (var kind in StormReportPopup.Kinds)
			{
				var drawn = vm.IsModeActive && kind.Id switch
				{
					"torn" => vm.ShowTornado,
					"wind" => vm.ShowWind,
					_ => vm.ShowHail,
				};
				layers.Add(new CircleStyleLayer($"anvil-report-{kind.Id}", NativeReportsSource, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(kind.Color), NativeReportRadius)
				{
					Filter = drawn ? _nativeReportFilters[kind.Id] : NativeReportNone,
					Opacity = opacity,
					StrokeColor = ColorRgba.FromHex("#fff"),
					StrokeWidth = 1.5,
					DrawsAboveLabels = true,
				});
			}
			return layers;
		}
	}
}
