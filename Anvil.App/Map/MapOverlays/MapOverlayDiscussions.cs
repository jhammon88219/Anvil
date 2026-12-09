// ===== MESOSCALE DISCUSSIONS (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the SPC MDs and WPC MPDs from the same cached file MapLibre fetches (MesoDiscussionService), with
// discussions.js's look, and a click on one opens it in the reader, as discussions.js's click does:
//
//     per shown kind   fill: the kind's Fill at 0.12 x opacity      outline: the kind's Outline, 2 px
//     the selected one a dark casing (7 px) under its Fill colour at 4 px, drawn EVEN WHEN NOT IN EFFECT
//
//     drawn = kind shown AND (in effect at the moment, t0 <= Moment < t1, OR the one being read)
//
// - WHEN: the file is read on view load and whenever DataUrl is raised (a new window, or a live refresh rewriting it).
//   The moment (the displayed frame in PastCast, now in NowCast), the selection, the kind ticks and the opacity re-style
//   live; filters are remade only when the moment, the selection or the kinds change (see MapOverlayAlerts on why
//   filters are kept). The file read shares the alerts' read gate.
// - CLICK (MapOverlayStack): the topmost discussion fill under the click, the most recently issued of several
//   (discussions.js's rule), goes to Discussions.SelectByKey, unless a report dot or a survey mark is under it.
// - NOT YET: the "MD 0647, 95%" labels (NativeMaps labels points, not polygon areas, and has no text expressions), the
//   pointer cursor over an area, and the reader's fly-to framing.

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
using NativeMaps.WinUI;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The SPC MDs and WPC MPDs: drawn, and clicked into the reader. See the file header.</summary>
	public sealed class MapOverlayDiscussions : MapOverlay
	{
		private const string DiscussionsSource = "anvil-discussions";

		private readonly MapViewModel _viewModel;
		private readonly IMesoDiscussionService _discussionService;
		private readonly NativeMapHost _host;
		private readonly SemaphoreSlim _read;
		private readonly ILogger _logger;
		private readonly GeoJsonSource _discussions = new();

		// The filters for one (moment, selected key, shown kinds): kept while those stay the same.
		private (long? Moment, string Selected, string Kinds, Dictionary<string, FeatureFilter> Filters)? _filters;

		/// <param name="readGate">One cached file read at a time, shared with the alerts and tropical overlays.</param>
		public MapOverlayDiscussions(MapViewModel viewModel, IMesoDiscussionService discussionService, NativeMapHost host,
			SemaphoreSlim readGate, ILogger logger)
		{
			_viewModel = viewModel;
			_discussionService = discussionService;
			_host = host;
			_read = readGate;
			_logger = logger;
			viewModel.Discussions.PropertyChanged += (_, e) =>
			{
				if (_host.View is null) return;
				switch (e.PropertyName)
				{
					case nameof(MesoDiscussionsViewModel.DataUrl):
						_ = ReadFileAsync();
						break;
					case nameof(MesoDiscussionsViewModel.Moment) or nameof(MesoDiscussionsViewModel.Selected)
						or nameof(MesoDiscussionsViewModel.ShowsWholeWindow)
						or nameof(MesoDiscussionsViewModel.Opacity) or nameof(MesoDiscussionsViewModel.AnyShown)
						or nameof(MesoDiscussionsViewModel.IsModeActive):
						RaiseChanged();
						break;
				}
			};
		}

		public override async Task StartAsync(NativeMapView view)
		{
			view.AddSource(DiscussionsSource, _discussions);
			await ReadFileAsync();
		}

		public override void Stop(NativeMapView view) => view.RemoveSource(DiscussionsSource);

		// The page loads https://<discussions host>/<file>; the same file sits in MesoDiscussionService's cache folder.
		private async Task ReadFileAsync()
		{
			var url = _viewModel.Discussions.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_discussionService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			await _read.WaitAsync();
			try
			{
				if (path is null || !File.Exists(path))
				{
					_discussions.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => _discussions.SetData(bytes));
				_logger.LogInformation("NativeMaps discussions: {Count} shapes", _discussions.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the discussions file");
			}
			finally
			{
				_read.Release();
			}
		}

		// Opens the discussion under the click in the reader, the most recently issued of several; the click is taken and
		// any card closes. Null when the click is not on one.
		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits)
		{
			var picked = hits
				.Where(h => h.Source == DiscussionsSource && h.Layer is FillStyleLayer)
				.OrderByDescending(h => h.Properties.TryGetValue("t0", out var t0) && t0 is long ms ? ms : 0)
				.Select(h => h.Properties.TryGetValue("key", out var key) ? key as string : null)
				.FirstOrDefault(key => !string.IsNullOrEmpty(key));
			if (picked is null) return null;
			_viewModel.Discussions.SelectByKey(picked);
			return new MapOverlayClick(null);
		}

		// discussions.js's five layers minus the labels: per shown kind a fill and an outline, then the selected one's
		// casing and outline on top. Nothing while the mode is off or no kind is shown.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var vm = _viewModel.Discussions;
			var layers = new List<StyleLayer>();
			var shown = vm.IsModeActive ? vm.Kinds.Where(k => k.IsShown).Select(k => k.Kind).ToList() : new List<DiscussionKind>();
			if (shown.Count == 0) return layers;
			var selected = vm.Selected?.Discussion.Key ?? string.Empty;
			// Reports only: no moment to follow, every discussion of the range is drawn.
			var filters = Filters(vm.ShowsWholeWindow ? null : vm.Moment, selected, shown, vm.ShowsWholeWindow);
			var opacity = vm.Opacity;

			foreach (var kind in shown)
			{
				layers.Add(new FillStyleLayer($"anvil-md-fill-{kind.Id}", DiscussionsSource, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(kind.Fill)) { Filter = filters[kind.Id], Opacity = 0.12 * opacity });
			}
			foreach (var kind in shown)
			{
				layers.Add(new LineStyleLayer($"anvil-md-line-{kind.Id}", DiscussionsSource, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(kind.Outline), 2) { Filter = filters[kind.Id], Opacity = opacity });
			}
			// Always present (matching nothing until something of a shown kind is selected), so picking a discussion only
			// re-filters the layers in place instead of adding two, which would rebuild the tiles and blink the areas.
			var selectedKind = shown.FirstOrDefault(k => k.Id == vm.Selected?.Discussion.Kind.Id);
			layers.Add(new LineStyleLayer("anvil-md-selected-casing", DiscussionsSource, GeoJsonSource.DefaultLayerName,
				ColorRgba.FromHex("#141414"), 7) { Filter = filters["selected"], Opacity = 0.85 * opacity });
			layers.Add(new LineStyleLayer("anvil-md-selected", DiscussionsSource, GeoJsonSource.DefaultLayerName,
				ColorRgba.FromHex((selectedKind ?? shown[0]).Fill), 4) { Filter = filters["selected"], Opacity = opacity });
			return layers;
		}

		// Per kind: that kind AND (in effect at the moment OR the selected one); "selected": the selected one alone.
		private Dictionary<string, FeatureFilter> Filters(DateTimeOffset? moment, string selected, List<DiscussionKind> shown,
			bool whole)
		{
			var time = moment?.ToUnixTimeMilliseconds();
			var kinds = string.Join(",", shown.Select(k => k.Id)) + (whole ? "|whole" : string.Empty);
			if (_filters is { } kept && kept.Moment == time && kept.Selected == selected && kept.Kinds == kinds)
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
			_filters = (time, selected, kinds, filters);
			return filters;
		}
	}
}
