// ===== MESOSCALE DISCUSSIONS (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the SPC MDs and WPC MPDs from the same cached file MapLibre fetches (MesoDiscussionService), with
// discussions.js's look, and a click on one opens it in the reader, as discussions.js's click does:
//
//     per shown kind   fill: the kind's Fill at 0.12 x opacity      outline: the kind's Outline, 2 px
//     the hovered one  its own Fill at 0.24 more (not when it is the selected one)
//     the selected one a light line (8 px) on a casing (11 px), under its own outline, drawn EVEN WHEN NOT IN EFFECT
//
//     drawn = kind shown AND (in effect at the moment, t0 <= Moment < t1, OR the one being read)
//
// - WHEN: the file is read on view load and whenever DataUrl is raised (a new window, or a live refresh rewriting it).
//   The moment (the displayed frame in PastCast, now in NowCast), the selection, the kind ticks and the opacity re-style
//   live; filters are remade only when the moment, the selection or the kinds change (see MapOverlayAlerts on why
//   filters are kept). The file read shares the alerts' read gate.
// - CLICK (MapOverlayStack): the topmost discussion fill under the click, the most recently issued of several
//   (discussions.js's rule), goes to Discussions.SelectByKey, unless a report dot or a survey mark is under it.
// - HOVER and SELECTED look as the warnings' do (MapOverlayAlerts), at full strength whatever the opacity slider says. The
//   hovered one is the one a click would open, by the same rule; nothing is hovered while Inspect is on. Selected is the view
//   model's Selected (the reader's), not MapPopup.Mark: a discussion has no card. With the reader closed, a click on the
//   empty map puts it away (MapOverlayStack). Before 2026-12-22 the selected line was the area's own purple on near
//   black, which could hardly be seen on the dark map.
// - NOT YET: the "MD 0647, 95%" labels (NativeMaps labels points, not polygon areas, and has no text expressions), and the
//   reader's fly-to framing.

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

		// The warnings' hover and selected look (MapOverlayAlerts), round this overlay's 2 px outline.
		private const double OutlineWidth = 2;
		private const double HoverFillOpacity = 0.24;
		private const double SelectedLineWidth = OutlineWidth + 6;
		private const double SelectedCasingWidth = SelectedLineWidth + 3;
		private const double SelectedCasingOpacity = 0.55;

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

		// The key of the discussion a click or a hover is on: the most recently issued of several. Null when on none.
		private static string? PickedIn(IReadOnlyList<FeatureHit> hits) => hits
			.Where(h => h.Source == DiscussionsSource && h.Layer is FillStyleLayer)
			.OrderByDescending(h => h.Properties.TryGetValue("t0", out var t0) && t0 is long ms ? ms : 0)
			.Select(h => h.Properties.TryGetValue("key", out var key) ? key as string : null)
			.FirstOrDefault(key => !string.IsNullOrEmpty(key));

		/// <summary>Whether a click with these hits would open a discussion: the watches, drawn above but larger, then leave it to
		/// this overlay (MapOverlayAlerts).</summary>
		public static bool IsIn(IReadOnlyList<FeatureHit> hits) => PickedIn(hits) is not null;

		// Opens the discussion under the click in the reader; the click is taken and any card closes. Null when the click is
		// not on one.
		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits)
		{
			if (PickedIn(hits) is not { } picked) return null;
			_viewModel.Discussions.SelectByKey(picked);
			return new MapOverlayClick(null);
		}

		// The hovered discussion's key; empty = none.
		private string _hoveredKey = string.Empty;

		// The hovered one's filter, kept while the key and its kind's filter stay the same.
		private (string Key, FeatureFilter Kind, FeatureFilter Filter)? _hoverFilter;

		public override IEnumerable<string> HoverSources => new[] { DiscussionsSource };

		public override bool Hover(IReadOnlyList<FeatureHit> hits)
		{
			var key = (_viewModel.Radar.IsInspecting ? null : PickedIn(hits)) ?? string.Empty;
			SetHovering(key.Length > 0);
			if (key != _hoveredKey)
			{
				_hoveredKey = key;
				RaiseChanged();
			}
			return IsHovering;
		}

		// Per shown kind a fill and an outline, with the hovered one's fill and the selected one's casing and line between the
		// fills and the outlines. Nothing while the mode is off or no kind is shown.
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
			// Hovered and selected are always present (matching nothing until there is one of a shown kind), so a hover or a pick
			// only re-filters the layers in place instead of adding some, which would rebuild the tiles and blink the areas.
			// The selected one is not filled while hovered, or the click would seem to do nothing.
			var hovered = _hoveredKey == selected ? string.Empty : _hoveredKey;
			var hoveredKind = shown.FirstOrDefault(k => hovered.StartsWith(k.Id + "-", StringComparison.Ordinal)) ?? shown[0];
			layers.Add(new FillStyleLayer("anvil-md-hover", DiscussionsSource, GeoJsonSource.DefaultLayerName,
				ColorRgba.FromHex(hoveredKind.Fill)) { Filter = HoverFilter(hovered, filters[hoveredKind.Id]), Opacity = HoverFillOpacity });
			var (ink, casing) = MapOverlayPaint.MarkInk(_host);
			layers.Add(new LineStyleLayer("anvil-md-selected-casing", DiscussionsSource, GeoJsonSource.DefaultLayerName,
				casing, SelectedCasingWidth) { Filter = filters["selected"], Opacity = SelectedCasingOpacity });
			layers.Add(new LineStyleLayer("anvil-md-selected", DiscussionsSource, GeoJsonSource.DefaultLayerName,
				ink, SelectedLineWidth) { Filter = filters["selected"] });

			foreach (var kind in shown)
			{
				layers.Add(new LineStyleLayer($"anvil-md-line-{kind.Id}", DiscussionsSource, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(kind.Outline), OutlineWidth) { Filter = filters[kind.Id], Opacity = opacity });
			}
			return layers;
		}

		// The hovered one, only while its kind's filter draws it: its fill goes with it when it expires under a still pointer.
		private FeatureFilter HoverFilter(string key, FeatureFilter kind)
		{
			if (_hoverFilter is { } kept && kept.Key == key && ReferenceEquals(kept.Kind, kind)) return kept.Filter;
			var filter = FeatureFilter.All(kind, FeatureFilter.Is("key", key));
			_hoverFilter = (key, kind, filter);
			return filter;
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
