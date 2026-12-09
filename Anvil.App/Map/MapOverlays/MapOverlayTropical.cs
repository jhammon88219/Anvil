// ===== TROPICAL WATCHES AND WARNINGS (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the tropical-cyclone zones from the same cached file MapLibre fetches (TropicalService), with
// tropical.js's look, and a click opens the map popup card listing every product at that spot:
//
//     per product   fill: the NWS colour at 0.35 x opacity      outline: the same colour, 1.5 px
//     drawn         product ticked AND a mode running AND (live, or in effect at the moment: t0 <= Moment < t1)
//     order         the NWS priority: LOWER = more important = drawn ON TOP (storm surge over hurricane, say)
//
// - COLOURS ARE DATA (TropicalProducts, the one table; the file carries the same `fill`). NativeMaps colours a layer
//   with one colour, so each product is its own pair of layers, in priority order. Every layer is always present; a
//   product that is not drawn gets a filter that matches nothing, so a tick only re-filters in place.
// - WHEN: the file is read on view load and whenever DataUrl is raised (a new window, or a live refresh rewriting it).
//   The moment (PastCast's displayed frame), the ticks, the mode and the opacity re-style live; filters are remade only
//   when the moment or the ticks change.
// - ORDER: under every other overlay (the alerts, discussions and surveys draw over its big zones), as tropical.js sits
//   below the boundaries.
// - CLICK (MapOverlayStack): yields to every smaller mark (report dots, survey marks, discussions).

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
	/// <summary>The tropical-cyclone watch and warning zones. See the file header.</summary>
	public sealed class MapOverlayTropical : MapOverlay
	{
		private const string SourceName = "anvil-tropical";
		private const double FillBase = 0.35;

		private static readonly FeatureFilter NoneFilter = FeatureFilter.Is("pid", "");

		private readonly TropicalViewModel _viewModel;
		private readonly ITropicalService _service;
		private readonly NativeMapHost _host;
		private readonly SemaphoreSlim _readGate;
		private readonly ILogger _logger;
		private readonly GeoJsonSource _source = new();

		// The per-product filters for one (moment, shown products): kept while those stay the same.
		private (long? Moment, string Shown, Dictionary<string, FeatureFilter> Filters)? _filters;

		/// <param name="readGate">The one-file-read-at-a-time gate shared with the alerts, discussions and damage surveys:
		/// each read takes its file as it is then, so the last one to run shows the newest data.</param>
		public MapOverlayTropical(TropicalViewModel viewModel, ITropicalService service, NativeMapHost host,
			SemaphoreSlim readGate, ILogger logger)
		{
			_viewModel = viewModel;
			_service = service;
			_host = host;
			_readGate = readGate;
			_logger = logger;

			viewModel.PropertyChanged += (_, e) =>
			{
				if (_host.View is null) return;
				switch (e.PropertyName)
				{
					case nameof(TropicalViewModel.DataUrl):
						_ = ReadAsync();
						break;
					case nameof(TropicalViewModel.Moment) or nameof(TropicalViewModel.IsModeActive)
						or nameof(TropicalViewModel.Opacity) or nameof(TropicalViewModel.AnyShown):
						RaiseChanged();
						break;
				}
			};
			// A product's own tick: AnyShown only changes on the first and last, so each row is watched too.
			foreach (var row in viewModel.Kinds)
			{
				row.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(TropicalKindRow.IsShown) && _host.View is not null)
						RaiseChanged();
				};
			}
		}

		public override async Task StartAsync(NativeMapView view)
		{
			view.AddSource(SourceName, _source);
			await ReadAsync();
		}

		public override void Stop(NativeMapView view) => view.RemoveSource(SourceName);

		// The page loads https://tropical/<file>; the same file sits in TropicalService's cache folder.
		private async Task ReadAsync()
		{
			var url = _viewModel.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_service.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			await _readGate.WaitAsync();
			try
			{
				if (path is null || !File.Exists(path))
				{
					_source.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => _source.SetData(bytes));
				_logger.LogInformation("NativeMaps tropical: {Count} zones", _source.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the tropical file");
			}
			finally
			{
				_readGate.Release();
			}
		}

		// Every drawn zone under the click, as one card.
		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits) =>
			TropicalPopup.For(hits.Where(h => h.Source == SourceName && h.Layer is FillStyleLayer).Select(h => h.Properties))
				is { } popup ? new MapOverlayClick(popup) : null;

		// tropical.js's fill and outline, one pair per product, least important first so the most important draws on top.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var vm = _viewModel;
			var shown = vm.IsModeActive ? vm.Kinds.Where(k => k.IsShown).Select(k => k.Product.Id).ToList() : new List<string>();
			var filters = FiltersFor(vm.Moment, shown);
			var layers = new List<StyleLayer>();
			foreach (var product in TropicalProducts.All.OrderByDescending(p => p.Priority))
			{
				var filter = filters.TryGetValue(product.Id, out var f) ? f : NoneFilter;
				var color = ColorRgba.FromHex(product.Fill);
				layers.Add(new FillStyleLayer($"anvil-tropical-fill-{product.Id}", SourceName, GeoJsonSource.DefaultLayerName, color)
					{ Filter = filter, Opacity = FillBase * vm.Opacity });
				layers.Add(new LineStyleLayer($"anvil-tropical-line-{product.Id}", SourceName, GeoJsonSource.DefaultLayerName, color, 1.5)
					{ Filter = filter, Opacity = vm.Opacity });
			}
			return layers;
		}

		// Per shown product: that product AND (live, or in effect at the moment).
		private Dictionary<string, FeatureFilter> FiltersFor(DateTimeOffset? moment, List<string> shown)
		{
			var time = moment?.ToUnixTimeMilliseconds();
			var key = string.Join(",", shown);
			if (_filters is { } kept && kept.Moment == time && kept.Shown == key)
				return kept.Filters;

			FeatureFilter? inEffect = time is { } t
				? FeatureFilter.All(FeatureFilter.Compare("t0", Comparison.LessOrEqual, t), FeatureFilter.Compare("t1", Comparison.Greater, t))
				: null;
			var filters = shown.ToDictionary(id => id, id => inEffect is null
				? FeatureFilter.Is("pid", id)
				: FeatureFilter.All(FeatureFilter.Is("pid", id), inEffect));
			_filters = (time, key, filters);
			return filters;
		}
	}
}
