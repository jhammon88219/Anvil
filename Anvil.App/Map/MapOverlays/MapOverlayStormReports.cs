// ===== STORM REPORTS (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the SPC storm reports from the same cached file MapLibre fetches (StormReportService), with
// storm-reports.js's look, and a click on a dot opens the map popup card (MapPopupCard, the user's option B):
//
//     per type   a dot in the type's colour (StormReportPopup.Kinds), radius 4 px at zoom 3, 6 at 7, 8 at 10,
//                a 1.5 px white ring, both at the section's opacity
//     drawn      type ticked AND a mode that shows reports running (StormReportsViewModel.IsModeActive)
//     on top     above the labels and the state mask, as in storm-reports.js: they are read AGAINST everything else
//
// - WHEN: the file is read on view load and whenever DataUrl is raised (a new day, or a live refresh rewriting it). The
//   ticks, the mode and the opacity re-style live. All three layers are always present; an unticked type gets a filter
//   that matches nothing, so a tick only re-filters in place (no blink), as MapOverlayDiscussions does.
// - CLICK (MapOverlayStack, where every other overlay yields to a dot): the topmost dot under the click opens its card.
//   The list's row click flies there and opens the same card (storm-reports.js focus).
// - HOVER and SELECTED (the user's pick, 2026-12-17): a light ring round the dot; thicker, and staying, while the report's
//   text is on screen. Two circle layers UNDER the dots, so only the part outside a dot shows, on a thin dark edge that
//   keeps the ring apart from the dot's own white one. Always present, matching nothing when there is none.
// - The card closes when the day changes, since its report may be gone.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Dialogs;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Features;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The SPC storm report dots and their cards. See the file header.</summary>
	public sealed class MapOverlayStormReports : MapOverlay
	{
		private const string SourceName = "anvil-reports";

		// The row click zooms in to this at most, never out (storm-reports.js focus).
		private const double FocusZoom = 9;

		private static readonly ZoomValue Radius = ZoomValue.Linear((3, 4), (7, 6), (10, 8));
		private static readonly FeatureFilter NoneFilter = FeatureFilter.Is("kind", "");

		// The rings lie under the dots: the dot's radius, its 1.5 white ring and a 1.5 dark gap are the inner circle (Gap), then
		// the light ring outside it.
		private const string RingPrefix = "anvil-reportring-";
		private static readonly ZoomValue RingGap = ZoomValue.Linear((3, 7), (7, 9), (10, 11));
		private const double HoverRingWidth = 1.5;
		private const double SelectedRingWidth = 3;

		private readonly MapViewModel _viewModel;
		private readonly IStormReportService _service;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;
		private readonly GeoJsonSource _source = new();

		// Its OWN one-read-at-a-time lock, not the alerts' shared one: the reports are a small point file, and in a Reports
		// only range they waited behind a week of warning, discussion and tropical polygons being parsed (2026-12-07).
		private readonly SemaphoreSlim _read = new(1, 1);

		// The file last read (its name has the day in it), to tell a refresh of the same day from another day.
		private string? _readUrl;

		// The file's reports as read, for the list's row click: its card needs the remark, which the row does not carry.
		private IReadOnlyList<(GeoPoint At, Dictionary<string, object> Properties)> _features = [];

		// One filter per type, and one that matches nothing for a type that is not drawn. Kept, so restyling keeps the tiles.
		private readonly Dictionary<string, FeatureFilter> _filters =
			StormReportPopup.Kinds.ToDictionary(k => k.Id, k => FeatureFilter.Is("kind", k.Id));

		public MapOverlayStormReports(MapViewModel viewModel, IStormReportService service, NativeMapHost host, ILogger logger)
		{
			_viewModel = viewModel;
			_service = service;
			_host = host;
			_logger = logger;

			var reports = viewModel.StormReports;
			reports.PropertyChanged += (_, e) =>
			{
				if (_host.View is null) return;
				switch (e.PropertyName)
				{
					case nameof(StormReportsViewModel.DataUrl):
						// Raised on every live refresh (many a minute in active weather), mostly for the same file: only a
						// report's card goes, and only when its day does. A warning's card is never this overlay's to close.
						if (reports.DataUrl != _readUrl && _host.OpenPopup?.Mark is ReportMark) _host.ClosePopup();
						_ = ReadAsync();
						break;
					case nameof(StormReportsViewModel.ShowTornado) or nameof(StormReportsViewModel.ShowWind)
						or nameof(StormReportsViewModel.ShowHail) or nameof(StormReportsViewModel.IsModeActive)
						or nameof(StormReportsViewModel.Opacity):
						RaiseChanged();
						break;
				}
			};
			reports.FocusRequested += OnFocusRequested;
			// Same dots, fuller remarks: read the file again, and leave an open card where it is.
			reports.RemarksUpdated += (_, _) => { if (_host.View is not null) _ = ReadAsync(); };
		}

		public override async Task StartAsync(NativeMapView view)
		{
			view.AddSource(SourceName, _source);
			await ReadAsync();
		}

		public override void Stop(NativeMapView view) => view.RemoveSource(SourceName);

		// The page loads https://stormreports/<file>; the same file sits in StormReportService's cache folder.
		private async Task ReadAsync()
		{
			var url = _viewModel.StormReports.DataUrl;
			_readUrl = url;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_service.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			var waited = System.Diagnostics.Stopwatch.StartNew();
			await _read.WaitAsync();
			var waitMs = waited.ElapsedMilliseconds;
			try
			{
				if (path is null || !File.Exists(path))
				{
					_source.Clear();
					_features = [];
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				_features = await Task.Run(() =>
				{
					_source.SetData(bytes);
					return ReadFeatures(bytes);
				});
				_logger.LogInformation("NativeMaps storm reports: {Count} dots (waited {Wait} ms, read {Read} ms)",
					_source.ShapeCount, waitMs, waited.ElapsedMilliseconds - waitMs);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the storm reports file");
			}
			finally
			{
				_read.Release();
			}
		}

		// Each point feature's position and its string properties (StormReportService writes only strings).
		private static List<(GeoPoint, Dictionary<string, object>)> ReadFeatures(byte[] bytes)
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

		// The topmost report dot under the click, as its card on the dot's own point (the tip sits on the dot, not where
		// the click landed). FeatureHit carries properties only, so the point comes from the file's features (same kind,
		// time, place and remark).
		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits)
		{
			if (DotIn(hits) is not { } hit || Find(hit.Properties) is not { } report) return null;
			return new MapOverlayClick(Popup(report.At, report.Properties), report.At);
		}

		// The topmost dot. Not the rings: a ring reaches past its dot, and would hold the pointer off the dot beside it.
		private static FeatureHit? DotIn(IReadOnlyList<FeatureHit> hits) =>
			hits.FirstOrDefault(h => h.Source == SourceName && !h.Layer.Id.StartsWith(RingPrefix, StringComparison.Ordinal));

		// -- HOVER AND SELECTED (see the file header) --

		// Each mark with its filter, kept while the mark stays (filters are compared as objects).
		private (ReportMark? Mark, FeatureFilter Filter) _hovered = (null, NoneFilter);
		private (ReportMark? Mark, FeatureFilter Filter) _selected = (null, NoneFilter);

		public override IEnumerable<string> HoverSources => (string[])[SourceName];

		public override bool Hover(IReadOnlyList<FeatureHit> hits)
		{
			SetMark(ref _hovered, DotIn(hits) is { } hit ? ReportMark.From(hit.Properties) : null);
			SetHovering(_hovered.Mark is not null);
			return IsHovering;
		}

		public override void Select(object? mark) => SetMark(ref _selected, mark as ReportMark);

		private void SetMark(ref (ReportMark? Mark, FeatureFilter Filter) slot, ReportMark? mark)
		{
			if (slot.Mark == mark) return;
			slot = (mark, mark is null ? NoneFilter
				: FeatureFilter.All(mark.Properties().Select(p => FeatureFilter.Is(p.Key, p.Value)).ToArray()));
			RaiseChanged();
		}

		// A report's card. In a Reports only range it carries "Load radar here" (step 2 of Reports only, 2026-12-07).
		private MapPopup Popup(GeoPoint at, IReadOnlyDictionary<string, object> properties)
		{
			// CanDock: a report's text can show in the pane's Selected Details section as well (the card's Map | Pane switch).
			var popup = StormReportPopup.For(properties, _viewModel.StormReports.LoadedDay) with
			{
				CanDock = true,
				Mark = ReportMark.From(properties),
			};
			if (!_viewModel.CanLoadRadarAtReport
				|| StormReportPopup.MomentOf(properties, _viewModel.StormReports.LoadedDay) is not { } moment) return popup;
			return popup with { ActionText = "Load radar here", Action = () => _ = LoadRadarAtReportAsync(at, moment) };
		}

		// "Load radar here": the Timeframe window opens on two hours around the report at its nearest radar, and loads
		// only on its Load. The Reports only range stays (PastCastSpan keeps it through this one load).
		private async Task LoadRadarAtReportAsync(GeoPoint at, DateTimeOffset moment)
		{
			try
			{
				var window = MapViewModel.ReportRadarWindow(moment);
				var site = _viewModel.NearestRadarAt(at.Latitude, at.Longitude, window.StartUtc);
				if (await PastCastTimeframeDialog.ShowAsync(_host, _viewModel, radarWindow: window)
					!= PastCastTimeframeLoad.Radar) return;
				if (await _viewModel.LoadRadarAtReportAsync(site)) _host.Focus(FocusState.Programmatic);
			}
			catch (Exception ex)
			{
				// Started from a click, with nothing to await it: never let it take the app down.
				_logger.LogWarning(ex, "Load radar here failed");
			}
		}

		private (GeoPoint At, Dictionary<string, object> Properties)? Find(IReadOnlyDictionary<string, object> properties)
		{
			string Text(IReadOnlyDictionary<string, object> p, string key) => p.TryGetValue(key, out var v) ? v as string ?? "" : "";
			foreach (var feature in _features)
			{
				if (Text(feature.Properties, "kind") == Text(properties, "kind") && Text(feature.Properties, "time") == Text(properties, "time")
					&& Text(feature.Properties, "loc") == Text(properties, "loc") && Text(feature.Properties, "com") == Text(properties, "com"))
					return feature;
			}
			return null;
		}

		// A list row: fly there (zooming in to 9 at most, never out) and show the report's text, as a click on its dot.
		private void OnFocusRequested(object? sender, StormReportItem report)
		{
			if (_host.View is not { } view) return;
			if (!double.IsFinite(report.Lon) || !double.IsFinite(report.Lat)) return;
			var at = new GeoPoint(report.Lon, report.Lat);
			view.GlideTo(WebMercator.ToWorld(at), Math.Max(view.Zoom, FocusZoom), TimeSpan.FromMilliseconds(900));
			foreach (var feature in _features)
			{
				if (Math.Abs(feature.At.Longitude - report.Lon) < 1e-6 && Math.Abs(feature.At.Latitude - report.Lat) < 1e-6
					&& feature.Properties.TryGetValue("kind", out var kind) && (string)kind == report.Kind
					&& feature.Properties.TryGetValue("time", out var time) && (string)time == report.Time)
				{
					RequestDetails(new ClickedDetails(Popup(feature.At, feature.Properties), feature.At.Longitude, feature.At.Latitude, 0));
					return;
				}
			}
		}

		// The two rings, then storm-reports.js's three circle layers. Present whenever the file has reports, each type matching nothing while
		// it is not drawn; above the labels and the mask, like the MapLibre dots that sit on top of everything.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var vm = _viewModel.StormReports;
			var layers = new List<StyleLayer>();
			var opacity = vm.Opacity;
			bool IsDrawn(string kind) => vm.IsModeActive && kind switch
			{
				"torn" => vm.ShowTornado,
				"wind" => vm.ShowWind,
				_ => vm.ShowHail,
			};

			// The rings under every dot. Full strength whatever the opacity slider says: they are feedback, not data. A selected
			// report that is hovered too keeps its selected ring (drawn over the other).
			var (ink, casing) = MapOverlayPaint.MarkInk(_host);
			layers.Add(Ring("hover", _hovered, HoverRingWidth));
			layers.Add(Ring("selected", _selected, SelectedRingWidth));
			CircleStyleLayer Ring(string name, (ReportMark? Mark, FeatureFilter Filter) slot, double width) =>
				new(RingPrefix + name, SourceName, GeoJsonSource.DefaultLayerName, casing, RingGap)
				{
					Filter = slot.Mark is { } mark && IsDrawn(mark.Kind) ? slot.Filter : NoneFilter,
					StrokeColor = ink,
					StrokeWidth = width,
					DrawsAboveLabels = true,
				};

			foreach (var kind in StormReportPopup.Kinds)
			{
				var drawn = IsDrawn(kind.Id);
				layers.Add(new CircleStyleLayer($"anvil-report-{kind.Id}", SourceName, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(kind.Color), Radius)
				{
					Filter = drawn ? _filters[kind.Id] : NoneFilter,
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
