// ===== DAMAGE SURVEYS (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the tornado damage surveys of the loaded PastCast window from the same cached file MapLibre fetches
// (DamageSurveyService), with damage-surveys.js's look, and a click shows the mark in Selected Details:
//
//     areas    EF-coloured fills at the section's opacity, lowest rating first, under a 1 px grey outline
//     tracks   EF-coloured lines on a dark casing; a track with only a start point is a ringed dot
//     points   small EF-coloured dots with a thin dark ring
//     lines and track dots are 0.3 stronger than the fills, so a path reads through its own areas
//
// - COLOURS ARE DATA (DamageSurveyPopup.EfClasses). NativeMaps colours a layer with one colour, so each mark kind is one
//   layer per EF class, filtered by rating. Every layer is always present; a kind that is unticked (or PastCast not
//   running) gets a filter that matches nothing, so a tick only re-filters in place (no blink).
// - WHEN: the file is read on view load and whenever DataUrl is raised (a new window); the read shares the alerts' read
//   gate. Ticks, the mode and the opacity re-style live.
// - ORDER: above the alerts and below the labels and the state mask, as damage-surveys.js sits under the place labels.
// - CLICK (MapOverlayStack): a report dot under the click wins; then the smallest mark (point, track dot, track, area),
//   the highest rating of several.
// - NOT YET: round line caps and joins (NativeMaps' lines are mitred).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Features;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The PastCast window's tornado damage surveys: drawn, and clicked for its details. See the file header.</summary>
	public sealed class MapOverlayDamageSurveys : MapOverlay
	{
		private readonly MapViewModel _viewModel;
		private readonly IDamageSurveyService _damageSurveyService;
		private readonly ISettingsService _settingsService;
		private readonly NativeMapHost _host;
		private readonly SemaphoreSlim _read;
		private readonly ILogger _logger;

		/// <param name="readGate">One cached file read at a time, shared with the alerts and tropical overlays.</param>
		public MapOverlayDamageSurveys(MapViewModel viewModel, IDamageSurveyService damageSurveyService,
			ISettingsService settingsService, NativeMapHost host, SemaphoreSlim readGate, ILogger logger)
		{
			_viewModel = viewModel;
			_damageSurveyService = damageSurveyService;
			_settingsService = settingsService;
			_host = host;
			_read = readGate;
			_logger = logger;
			viewModel.DamageSurveys.PropertyChanged += (_, e) =>
			{
				if (_host.View is null) return;
				switch (e.PropertyName)
				{
					case nameof(DamageSurveysViewModel.DataUrl):
						// Only a survey's own details: a warning's or a report's are not about these marks.
						if (_clicked is not null && ReferenceEquals(viewModel.ClickedDetails, _clicked)) viewModel.ClearDetails();
						_ = ReadFileAsync();
						break;
					case nameof(DamageSurveysViewModel.ShowAreas) or nameof(DamageSurveysViewModel.ShowTracks)
						or nameof(DamageSurveysViewModel.ShowPoints) or nameof(DamageSurveysViewModel.IsModeActive)
						or nameof(DamageSurveysViewModel.Opacity):
						RaiseChanged();
						break;
				}
			};
		}

		private const string SurveysSource = "anvil-surveys";
		private const string SurveyOutline = "#6E6E6E";
		private const string SurveyCasing = "#141414D9";

		private static readonly ZoomValue SurveyCasingWidth = ZoomValue.Linear((4, 3), (8, 4.5), (12, 7));
		private static readonly ZoomValue SurveyTrackWidth = ZoomValue.Linear((4, 1.5), (8, 2.5), (12, 4.5));
		private static readonly ZoomValue SurveyStartRadius = ZoomValue.Linear((4, 3), (8, 5), (12, 7));
		private static readonly ZoomValue SurveyPointRadius = ZoomValue.Linear((6, 2), (10, 4), (14, 6));

		// Unrated first, then EFU, EF0 ... EF5: higher ratings draw on top (damage-surveys.js sorts by efn).
		private static readonly IReadOnlyList<DamageSurveyPopup.EfClass> SurveyClasses =
			new[] { DamageSurveyPopup.Unknown }.Concat(DamageSurveyPopup.EfClasses).ToList();

		// Click priority, smallest mark first; the layer id's middle part says which mark a layer draws.
		private static readonly string[] SurveyClickOrder = ["point", "start", "track", "area"];

		private readonly GeoJsonSource _surveys = new();

		// Filters by (mark, EF class id), plus one per mark for every class and one that matches nothing. Made once, so
		// restyling keeps the tiles (filters are compared by reference).
		private static readonly FeatureFilter SurveyNone = FeatureFilter.Is("layer", "");
		private static readonly Dictionary<(string Mark, string Class), FeatureFilter> SurveyFilters = MakeFilters();

		private static Dictionary<(string, string), FeatureFilter> MakeFilters()
		{
			var known = DamageSurveyPopup.EfClasses.SelectMany(c => c.Values).ToArray();
			var filters = new Dictionary<(string, string), FeatureFilter>();
			foreach (var (mark, layer) in new[] { ("area", "area"), ("track", "track"), ("start", "track"), ("point", "point") })
			{
				var isMark = FeatureFilter.Is("layer", layer);
				filters[(mark, "all")] = isMark;
				foreach (var efClass in SurveyClasses)
				{
					var rated = efClass == DamageSurveyPopup.Unknown
						? FeatureFilter.Not(FeatureFilter.IsAnyOf("ef", known))
						: FeatureFilter.IsAnyOf("ef", efClass.Values);
					filters[(mark, efClass.Id)] = FeatureFilter.All(isMark, rated);
				}
			}
			return filters;
		}

		public override async Task StartAsync(NativeMapView view)
		{
			view.AddSource(SurveysSource, _surveys);
			await ReadFileAsync();
		}

		public override void Stop(NativeMapView view) => view.RemoveSource(SurveysSource);

		// The page loads https://damagesurveys/<file>; the same file sits in DamageSurveyService's cache folder.
		private async Task ReadFileAsync()
		{
			var url = _viewModel.DamageSurveys.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_damageSurveyService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			await _read.WaitAsync();
			try
			{
				if (path is null || !File.Exists(path))
				{
					_surveys.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => _surveys.SetData(bytes));
				_logger.LogInformation("NativeMaps damage surveys: {Count} marks", _surveys.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the damage surveys file");
			}
			finally
			{
				_read.Release();
			}
		}

		// What the smallest survey mark under the click says, the highest rating of several.
		// Null when no mark was hit. Outlines and casings are not clickable marks.
		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits)
		{
			if (Details(hits) is not { } details) return null;
			_clicked = details;
			return new MapOverlayClick(details);
		}

		// What the last click here showed. A survey has no mark to know its details by.
		private MapPopup? _clicked;

		// The hand cursor only (no hover look of its own): a click here is this mark's, not the warning's under it.
		public override IEnumerable<string> HoverSources => (string[])[SurveysSource];

		public override bool Hover(IReadOnlyList<FeatureHit> hits)
		{
			SetHovering(Details(hits) is not null);
			return IsHovering;
		}

		private MapPopup? Details(IReadOnlyList<FeatureHit> hits)
		{
			static int Rank(FeatureHit h) => Array.IndexOf(SurveyClickOrder, h.Layer.Id.Split('-')[2]);
			static double Rating(FeatureHit h) => h.Properties.TryGetValue("efn", out var v) && v is IConvertible c ? c.ToDouble(null) : -9;
			var hit = hits
				.Where(h => h.Source == SurveysSource && Rank(h) >= 0)
				.OrderBy(Rank)
				.ThenByDescending(Rating)
				.FirstOrDefault();
			return hit is null ? null : DamageSurveyPopup.For(hit.Properties, _settingsService.Settings.DistanceUnits);
		}

		// damage-surveys.js's layers, one per EF class where the colour is the rating's. Ids are "anvil-survey-<mark>-<class>"
		// (the click reads the mark from them); "outline" and "casing" are never clicked.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var vm = _viewModel.DamageSurveys;
			var opacity = vm.Opacity;
			var lineOpacity = Math.Min(1, opacity + 0.3);
			FeatureFilter Filter(bool shown, string mark, string efClass) =>
				shown && vm.IsModeActive ? SurveyFilters[(mark, efClass)] : SurveyNone;
			const string layer = GeoJsonSource.DefaultLayerName;

			var layers = new List<StyleLayer>();
			foreach (var c in SurveyClasses)
			{
				layers.Add(new FillStyleLayer($"anvil-survey-area-{c.Id}", SurveysSource, layer, ColorRgba.FromHex(c.Color))
					{ Filter = Filter(vm.ShowAreas, "area", c.Id), Opacity = opacity });
			}
			layers.Add(new LineStyleLayer("anvil-survey-outline-all", SurveysSource, layer, ColorRgba.FromHex(SurveyOutline), 1)
				{ Filter = Filter(vm.ShowAreas, "area", "all"), Opacity = lineOpacity });
			layers.Add(new LineStyleLayer("anvil-survey-casing-all", SurveysSource, layer, ColorRgba.FromHex(SurveyCasing), SurveyCasingWidth)
				{ Filter = Filter(vm.ShowTracks, "track", "all"), Opacity = lineOpacity });
			foreach (var c in SurveyClasses)
			{
				layers.Add(new LineStyleLayer($"anvil-survey-track-{c.Id}", SurveysSource, layer, ColorRgba.FromHex(c.Color), SurveyTrackWidth)
					{ Filter = Filter(vm.ShowTracks, "track", c.Id), Opacity = lineOpacity });
			}
			foreach (var c in SurveyClasses)
			{
				layers.Add(new CircleStyleLayer($"anvil-survey-start-{c.Id}", SurveysSource, layer, ColorRgba.FromHex(c.Color), SurveyStartRadius)
				{
					Filter = Filter(vm.ShowTracks, "start", c.Id),
					Opacity = lineOpacity,
					StrokeColor = ColorRgba.FromHex(SurveyCasing),
					StrokeWidth = 1.5,
				});
			}
			foreach (var c in SurveyClasses)
			{
				layers.Add(new CircleStyleLayer($"anvil-survey-point-{c.Id}", SurveysSource, layer, ColorRgba.FromHex(c.Color), SurveyPointRadius)
				{
					Filter = Filter(vm.ShowPoints, "point", c.Id),
					Opacity = opacity,
					StrokeColor = ColorRgba.FromHex(SurveyCasing),
					StrokeWidth = 0.75,
				});
			}
			return layers;
		}
	}
}
