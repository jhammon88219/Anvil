// ===== NATIVE-MAP (bolt-on) mesoscale discussions, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the SPC MDs and WPC MPDs from the same cached file MapLibre fetches (MesoDiscussionService), with
// discussions.js's look, and a click on one opens it in the reader, as discussions.js's click does:
//
//     per shown kind   fill: the kind's Fill at 0.12 x opacity      outline: the kind's Outline, 2 px
//     the selected one a dark casing (7 px) under its Fill colour at 4 px, drawn EVEN WHEN NOT IN EFFECT
//
//     drawn = kind shown AND (in effect at the moment, t0 <= Moment < t1, OR the one being read)
//
// • WHEN: the file is read on view load and whenever DataUrl is raised (a new window, or a live refresh rewriting it).
//   The moment (the displayed frame in PastCast, now in NowCast), the selection, the kind ticks and the opacity re-style
//   live; filters are remade only when the moment, the selection or the kinds change (see MainWindow.NativeMapAlerts.cs
//   on why filters are kept).
// • CLICK (MainWindow.NativeMapClicks.cs): the topmost discussion fill under the click, the most recently issued of
//   several (discussions.js's rule), goes to Discussions.SelectByKey, unless a report dot or a survey mark is under it.
// • NOT YET: the "MD 0647 · 95%" labels (NativeMaps labels points, not polygon areas, and has no text expressions), the
//   pointer cursor over an area, and the reader's fly-to framing.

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
using NativeMaps.WinUI;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeDiscussionsSource = "anvil-discussions";

		private readonly GeoJsonSource _nativeDiscussions = new();

		// The filters for one (moment, selected key, shown kinds): kept while those stay the same.
		private (long? Moment, string Selected, string Kinds, Dictionary<string, FeatureFilter> Filters)? _nativeDiscussionFilters;

		// Called once from InitNativeMap.
		private void InitNativeDiscussions()
		{
			var discussions = ViewModel.Discussions;
			discussions.PropertyChanged += (_, e) =>
			{
				if (NativeMapHost.View is not { } view) return;
				switch (e.PropertyName)
				{
					case nameof(MesoDiscussionsViewModel.DataUrl):
						_ = ReadNativeDiscussionsAsync();
						break;
					case nameof(MesoDiscussionsViewModel.Moment) or nameof(MesoDiscussionsViewModel.Selected)
						or nameof(MesoDiscussionsViewModel.ShowsWholeWindow)
						or nameof(MesoDiscussionsViewModel.Opacity) or nameof(MesoDiscussionsViewModel.AnyShown)
						or nameof(MesoDiscussionsViewModel.IsModeActive):
						view.MapStyle = ComposeNativeStyle();
						break;
				}
			};
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeDiscussionsAsync(NativeMapView view)
		{
			view.AddSource(NativeDiscussionsSource, _nativeDiscussions);
			await ReadNativeDiscussionsAsync();
		}

		private void StopNativeDiscussions(NativeMapView view) => view.RemoveSource(NativeDiscussionsSource);

		// The page loads https://<discussions host>/<file>; the same file sits in MesoDiscussionService's cache folder.
		private async Task ReadNativeDiscussionsAsync()
		{
			var url = ViewModel.Discussions.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_discussionService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			await _nativeAlertRead.WaitAsync();
			try
			{
				if (path is null || !File.Exists(path))
				{
					_nativeDiscussions.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => _nativeDiscussions.SetData(bytes));
				_logger.LogInformation("NativeMaps discussions: {Count} shapes", _nativeDiscussions.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the discussions file");
			}
			finally
			{
				_nativeAlertRead.Release();
			}
		}

		// For the shared click (MainWindow.NativeMapClicks.cs): opens the discussion under the click in the reader, the
		// most recently issued of several. False when the click is not on one.
		private bool SelectNativeDiscussion(IReadOnlyList<FeatureHit> hits)
		{
			var picked = hits
				.Where(h => h.Source == NativeDiscussionsSource && h.Layer is FillStyleLayer)
				.OrderByDescending(h => h.Properties.TryGetValue("t0", out var t0) && t0 is long ms ? ms : 0)
				.Select(h => h.Properties.TryGetValue("key", out var key) ? key as string : null)
				.FirstOrDefault(key => !string.IsNullOrEmpty(key));
			if (picked is null) return false;
			ViewModel.Discussions.SelectByKey(picked);
			return true;
		}

		// discussions.js's five layers minus the labels: per shown kind a fill and an outline, then the selected one's
		// casing and outline on top. Nothing while the mode is off or no kind is shown.
		private List<StyleLayer> NativeDiscussionLayers()
		{
			var vm = ViewModel.Discussions;
			var layers = new List<StyleLayer>();
			var shown = vm.IsModeActive ? vm.Kinds.Where(k => k.IsShown).Select(k => k.Kind).ToList() : new List<DiscussionKind>();
			if (shown.Count == 0) return layers;
			var selected = vm.Selected?.Discussion.Key ?? string.Empty;
			// Reports only: no moment to follow, every discussion of the range is drawn.
			var filters = NativeDiscussionFilters(vm.ShowsWholeWindow ? null : vm.Moment, selected, shown, vm.ShowsWholeWindow);
			var opacity = vm.Opacity;

			foreach (var kind in shown)
			{
				layers.Add(new FillStyleLayer($"anvil-md-fill-{kind.Id}", NativeDiscussionsSource, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(kind.Fill)) { Filter = filters[kind.Id], Opacity = 0.12 * opacity });
			}
			foreach (var kind in shown)
			{
				layers.Add(new LineStyleLayer($"anvil-md-line-{kind.Id}", NativeDiscussionsSource, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(kind.Outline), 2) { Filter = filters[kind.Id], Opacity = opacity });
			}
			// Always present (matching nothing until something of a shown kind is selected), so picking a discussion only
			// re-filters the layers in place instead of adding two, which would rebuild the tiles and blink the areas.
			var selectedKind = shown.FirstOrDefault(k => k.Id == vm.Selected?.Discussion.Kind.Id);
			layers.Add(new LineStyleLayer("anvil-md-selected-casing", NativeDiscussionsSource, GeoJsonSource.DefaultLayerName,
				ColorRgba.FromHex("#141414"), 7) { Filter = filters["selected"], Opacity = 0.85 * opacity });
			layers.Add(new LineStyleLayer("anvil-md-selected", NativeDiscussionsSource, GeoJsonSource.DefaultLayerName,
				ColorRgba.FromHex((selectedKind ?? shown[0]).Fill), 4) { Filter = filters["selected"], Opacity = opacity });
			return layers;
		}

		// Per kind: that kind AND (in effect at the moment OR the selected one); "selected": the selected one alone.
		private Dictionary<string, FeatureFilter> NativeDiscussionFilters(DateTimeOffset? moment, string selected, List<DiscussionKind> shown,
			bool whole)
		{
			var time = moment?.ToUnixTimeMilliseconds();
			var kinds = string.Join(",", shown.Select(k => k.Id)) + (whole ? "|whole" : string.Empty);
			if (_nativeDiscussionFilters is { } kept && kept.Moment == time && kept.Selected == selected && kept.Kinds == kinds)
				return kept.Filters;

			// No key is empty, so with nothing selected this matches nothing.
			var isSelected = FeatureFilter.Is("key", selected);
			FeatureFilter? inEffect = time is { } t
				? FeatureFilter.All(FeatureFilter.Compare("t0", Comparison.LessOrEqual, t), FeatureFilter.Compare("t1", Comparison.Greater, t))
				: null;
			var drawn = inEffect is null ? isSelected : FeatureFilter.Any(inEffect, isSelected);
			var filters = shown.ToDictionary(k => k.Id, k => whole ? FeatureFilter.Is("kind", k.Id) : FeatureFilter.All(FeatureFilter.Is("kind", k.Id), drawn));
			// The selected outline: only while its kind is shown, as discussions.js's selectedFilter.
			filters["selected"] = FeatureFilter.All(FeatureFilter.IsAnyOf("kind", shown.Select(k => k.Id).ToArray()), isSelected);
			_nativeDiscussionFilters = (time, selected, kinds, filters);
			return filters;
		}
	}
}
