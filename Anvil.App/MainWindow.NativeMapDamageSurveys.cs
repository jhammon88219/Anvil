// ===== NATIVE-MAP (bolt-on) damage surveys, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the tornado damage surveys of the loaded PastCast window from the same cached file MapLibre fetches
// (DamageSurveyService), with damage-surveys.js's look, and a click opens the map popup card:
//
//     areas    EF-coloured fills at the section's opacity, lowest rating first, under a 1 px grey outline
//     tracks   EF-coloured lines on a dark casing; a track with only a start point is a ringed dot
//     points   small EF-coloured dots with a thin dark ring
//     lines and track dots are 0.3 stronger than the fills, so a path reads through its own areas
//
// • COLOURS ARE DATA (DamageSurveyPopup.EfClasses). NativeMaps colours a layer with one colour, so each mark kind is one
//   layer per EF class, filtered by rating. Every layer is always present; a kind that is unticked (or PastCast not
//   running) gets a filter that matches nothing, so a tick only re-filters in place (no blink).
// • WHEN: the file is read on view load and whenever DataUrl is raised (a new window). Ticks, the mode and the opacity
//   re-style live.
// • ORDER: above the alerts and below the labels and the state mask, as damage-surveys.js sits under the place labels.
// • CLICK (MainWindow.NativeMapClicks.cs): a report dot under the click wins; then the smallest mark (point, track dot,
//   track, area), the highest rating of several.
// • NOT YET: round line caps and joins (NativeMaps' lines are mitred), and the pointer cursor over a mark.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Features;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeSurveysSource = "anvil-surveys";
		private const string NativeSurveyOutline = "#6E6E6E";
		private const string NativeSurveyCasing = "#141414D9";

		private static readonly ZoomValue NativeSurveyCasingWidth = ZoomValue.Linear((4, 3), (8, 4.5), (12, 7));
		private static readonly ZoomValue NativeSurveyTrackWidth = ZoomValue.Linear((4, 1.5), (8, 2.5), (12, 4.5));
		private static readonly ZoomValue NativeSurveyStartRadius = ZoomValue.Linear((4, 3), (8, 5), (12, 7));
		private static readonly ZoomValue NativeSurveyPointRadius = ZoomValue.Linear((6, 2), (10, 4), (14, 6));

		// Unrated first, then EFU, EF0 ... EF5: higher ratings draw on top (damage-surveys.js sorts by efn).
		private static readonly IReadOnlyList<DamageSurveyPopup.EfClass> NativeSurveyClasses =
			new[] { DamageSurveyPopup.Unknown }.Concat(DamageSurveyPopup.EfClasses).ToList();

		// Click priority, smallest mark first; the layer id's middle part says which mark a layer draws.
		private static readonly string[] NativeSurveyClickOrder = ["point", "start", "track", "area"];

		private readonly GeoJsonSource _nativeSurveys = new();

		// Filters by (mark, EF class id), plus one per mark for every class and one that matches nothing. Made once, so
		// restyling keeps the tiles (filters are compared by reference).
		private static readonly FeatureFilter NativeSurveyNone = FeatureFilter.Is("layer", "");
		private static readonly Dictionary<(string Mark, string Class), FeatureFilter> NativeSurveyFilters = MakeNativeSurveyFilters();

		private static Dictionary<(string, string), FeatureFilter> MakeNativeSurveyFilters()
		{
			var known = DamageSurveyPopup.EfClasses.SelectMany(c => c.Values).ToArray();
			var filters = new Dictionary<(string, string), FeatureFilter>();
			foreach (var (mark, layer) in new[] { ("area", "area"), ("track", "track"), ("start", "track"), ("point", "point") })
			{
				var isMark = FeatureFilter.Is("layer", layer);
				filters[(mark, "all")] = isMark;
				foreach (var efClass in NativeSurveyClasses)
				{
					var rated = efClass == DamageSurveyPopup.Unknown
						? FeatureFilter.Not(FeatureFilter.IsAnyOf("ef", known))
						: FeatureFilter.IsAnyOf("ef", efClass.Values);
					filters[(mark, efClass.Id)] = FeatureFilter.All(isMark, rated);
				}
			}
			return filters;
		}

		// Called once from InitNativeMap.
		private void InitNativeDamageSurveys()
		{
			ViewModel.DamageSurveys.PropertyChanged += (_, e) =>
			{
				if (NativeMapHost.View is not { } view) return;
				switch (e.PropertyName)
				{
					case nameof(DamageSurveysViewModel.DataUrl):
						NativeMapHost.ClosePopup();
						_ = ReadNativeSurveysAsync();
						break;
					case nameof(DamageSurveysViewModel.ShowAreas) or nameof(DamageSurveysViewModel.ShowTracks)
						or nameof(DamageSurveysViewModel.ShowPoints) or nameof(DamageSurveysViewModel.IsModeActive)
						or nameof(DamageSurveysViewModel.Opacity):
						view.MapStyle = ComposeNativeStyle();
						break;
				}
			};
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeDamageSurveysAsync(NativeMapView view)
		{
			view.AddSource(NativeSurveysSource, _nativeSurveys);
			await ReadNativeSurveysAsync();
		}

		private void StopNativeDamageSurveys(NativeMapView view) => view.RemoveSource(NativeSurveysSource);

		// The page loads https://damagesurveys/<file>; the same file sits in DamageSurveyService's cache folder.
		private async Task ReadNativeSurveysAsync()
		{
			var url = ViewModel.DamageSurveys.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_damageSurveyService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			await _nativeAlertRead.WaitAsync();
			try
			{
				if (path is null || !File.Exists(path))
				{
					_nativeSurveys.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => _nativeSurveys.SetData(bytes));
				_logger.LogInformation("NativeMaps damage surveys: {Count} marks", _nativeSurveys.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the damage surveys file");
			}
			finally
			{
				_nativeAlertRead.Release();
			}
		}

		// For the shared click (MainWindow.NativeMapClicks.cs): the card for the smallest survey mark under the click, the
		// highest rating of several. Null when no mark was hit. Outlines and casings are not clickable marks.
		private MapPopup? NativeDamageSurveyCard(IReadOnlyList<FeatureHit> hits)
		{
			static int Rank(FeatureHit h) => Array.IndexOf(NativeSurveyClickOrder, h.Layer.Id.Split('-')[2]);
			static double Rating(FeatureHit h) => h.Properties.TryGetValue("efn", out var v) && v is IConvertible c ? c.ToDouble(null) : -9;
			var hit = hits
				.Where(h => h.Source == NativeSurveysSource && Rank(h) >= 0)
				.OrderBy(Rank)
				.ThenByDescending(Rating)
				.FirstOrDefault();
			return hit is null ? null : DamageSurveyPopup.For(hit.Properties, _settingsService.Settings.DistanceUnits);
		}

		// damage-surveys.js's layers, one per EF class where the colour is the rating's. Ids are "anvil-survey-<mark>-<class>"
		// (the click reads the mark from them); "outline" and "casing" are never clicked.
		private List<StyleLayer> NativeDamageSurveyLayers()
		{
			var vm = ViewModel.DamageSurveys;
			var opacity = vm.Opacity;
			var lineOpacity = Math.Min(1, opacity + 0.3);
			FeatureFilter Filter(bool shown, string mark, string efClass) =>
				shown && vm.IsModeActive ? NativeSurveyFilters[(mark, efClass)] : NativeSurveyNone;
			const string layer = GeoJsonSource.DefaultLayerName;

			var layers = new List<StyleLayer>();
			foreach (var c in NativeSurveyClasses)
			{
				layers.Add(new FillStyleLayer($"anvil-survey-area-{c.Id}", NativeSurveysSource, layer, ColorRgba.FromHex(c.Color))
					{ Filter = Filter(vm.ShowAreas, "area", c.Id), Opacity = opacity });
			}
			layers.Add(new LineStyleLayer("anvil-survey-outline-all", NativeSurveysSource, layer, ColorRgba.FromHex(NativeSurveyOutline), 1)
				{ Filter = Filter(vm.ShowAreas, "area", "all"), Opacity = lineOpacity });
			layers.Add(new LineStyleLayer("anvil-survey-casing-all", NativeSurveysSource, layer, ColorRgba.FromHex(NativeSurveyCasing), NativeSurveyCasingWidth)
				{ Filter = Filter(vm.ShowTracks, "track", "all"), Opacity = lineOpacity });
			foreach (var c in NativeSurveyClasses)
			{
				layers.Add(new LineStyleLayer($"anvil-survey-track-{c.Id}", NativeSurveysSource, layer, ColorRgba.FromHex(c.Color), NativeSurveyTrackWidth)
					{ Filter = Filter(vm.ShowTracks, "track", c.Id), Opacity = lineOpacity });
			}
			foreach (var c in NativeSurveyClasses)
			{
				layers.Add(new CircleStyleLayer($"anvil-survey-start-{c.Id}", NativeSurveysSource, layer, ColorRgba.FromHex(c.Color), NativeSurveyStartRadius)
				{
					Filter = Filter(vm.ShowTracks, "start", c.Id),
					Opacity = lineOpacity,
					StrokeColor = ColorRgba.FromHex(NativeSurveyCasing),
					StrokeWidth = 1.5,
				});
			}
			foreach (var c in NativeSurveyClasses)
			{
				layers.Add(new CircleStyleLayer($"anvil-survey-point-{c.Id}", NativeSurveysSource, layer, ColorRgba.FromHex(c.Color), NativeSurveyPointRadius)
				{
					Filter = Filter(vm.ShowPoints, "point", c.Id),
					Opacity = opacity,
					StrokeColor = ColorRgba.FromHex(NativeSurveyCasing),
					StrokeWidth = 0.75,
				});
			}
			return layers;
		}
	}
}
