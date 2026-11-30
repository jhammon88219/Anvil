// ===== NATIVE-MAP (bolt-on) tropical watches and warnings, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the tropical-cyclone zones from the same cached file MapLibre fetches (TropicalService), with
// tropical.js's look, and a click opens the map popup card listing every product at that spot:
//
//     per product   fill: the NWS colour at 0.35 x opacity      outline: the same colour, 1.5 px
//     drawn         product ticked AND a mode running AND (live, or in effect at the moment: t0 <= Moment < t1)
//     order         the NWS priority: LOWER = more important = drawn ON TOP (storm surge over hurricane, say)
//
// • COLOURS ARE DATA (TropicalProducts, the one table; the file carries the same `fill`). NativeMaps colours a layer
//   with one colour, so each product is its own pair of layers, in priority order. Every layer is always present; a
//   product that is not drawn gets a filter that matches nothing, so a tick only re-filters in place.
// • WHEN: the file is read on view load and whenever DataUrl is raised (a new window, or a live refresh rewriting it).
//   The moment (PastCast's displayed frame), the ticks, the mode and the opacity re-style live; filters are remade only
//   when the moment or the ticks change.
// • ORDER: under every other overlay (the alerts, discussions and surveys draw over its big zones), as tropical.js sits
//   below the boundaries.
// • CLICK (MainWindow.NativeMapClicks.cs): yields to every smaller mark (report dots, survey marks, discussions).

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
		private const string NativeTropicalSource = "anvil-tropical";
		private const double NativeTropicalFillBase = 0.35;

		private static readonly FeatureFilter NativeTropicalNone = FeatureFilter.Is("pid", "");

		private readonly GeoJsonSource _nativeTropical = new();

		// The per-product filters for one (moment, shown products): kept while those stay the same.
		private (long? Moment, string Shown, Dictionary<string, FeatureFilter> Filters)? _nativeTropicalFilters;

		// Called once from InitNativeMap.
		private void InitNativeTropical()
		{
			var tropical = ViewModel.Tropical;
			tropical.PropertyChanged += (_, e) =>
			{
				if (NativeMapHost.View is not { } view) return;
				switch (e.PropertyName)
				{
					case nameof(TropicalViewModel.DataUrl):
						_ = ReadNativeTropicalAsync();
						break;
					case nameof(TropicalViewModel.Moment) or nameof(TropicalViewModel.IsModeActive)
						or nameof(TropicalViewModel.Opacity) or nameof(TropicalViewModel.AnyShown):
						view.MapStyle = ComposeNativeStyle();
						break;
				}
			};
			// A product's own tick: AnyShown only changes on the first and last, so each row is watched too.
			foreach (var row in tropical.Kinds)
			{
				row.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(TropicalKindRow.IsShown) && NativeMapHost.View is { } view)
						view.MapStyle = ComposeNativeStyle();
				};
			}
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeTropicalAsync(NativeMapView view)
		{
			view.AddSource(NativeTropicalSource, _nativeTropical);
			await ReadNativeTropicalAsync();
		}

		private void StopNativeTropical(NativeMapView view) => view.RemoveSource(NativeTropicalSource);

		// The page loads https://tropical/<file>; the same file sits in TropicalService's cache folder.
		private async Task ReadNativeTropicalAsync()
		{
			var url = ViewModel.Tropical.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_tropicalService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			await _nativeAlertRead.WaitAsync();
			try
			{
				if (path is null || !File.Exists(path))
				{
					_nativeTropical.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => _nativeTropical.SetData(bytes));
				_logger.LogInformation("NativeMaps tropical: {Count} zones", _nativeTropical.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the tropical file");
			}
			finally
			{
				_nativeAlertRead.Release();
			}
		}

		// For the shared click (MainWindow.NativeMapClicks.cs): every drawn zone under the click, as one card.
		private MapPopup? NativeTropicalCard(IReadOnlyList<FeatureHit> hits) =>
			TropicalPopup.For(hits.Where(h => h.Source == NativeTropicalSource && h.Layer is FillStyleLayer).Select(h => h.Properties));

		// tropical.js's fill and outline, one pair per product, least important first so the most important draws on top.
		private List<StyleLayer> NativeTropicalLayers()
		{
			var vm = ViewModel.Tropical;
			var shown = vm.IsModeActive ? vm.Kinds.Where(k => k.IsShown).Select(k => k.Product.Id).ToList() : new List<string>();
			var filters = NativeTropicalFiltersFor(vm.Moment, shown);
			var layers = new List<StyleLayer>();
			foreach (var product in TropicalProducts.All.OrderByDescending(p => p.Priority))
			{
				var filter = filters.TryGetValue(product.Id, out var f) ? f : NativeTropicalNone;
				var color = ColorRgba.FromHex(product.Fill);
				layers.Add(new FillStyleLayer($"anvil-tropical-fill-{product.Id}", NativeTropicalSource, GeoJsonSource.DefaultLayerName, color)
					{ Filter = filter, Opacity = NativeTropicalFillBase * vm.Opacity });
				layers.Add(new LineStyleLayer($"anvil-tropical-line-{product.Id}", NativeTropicalSource, GeoJsonSource.DefaultLayerName, color, 1.5)
					{ Filter = filter, Opacity = vm.Opacity });
			}
			return layers;
		}

		// Per shown product: that product AND (live, or in effect at the moment).
		private Dictionary<string, FeatureFilter> NativeTropicalFiltersFor(DateTimeOffset? moment, List<string> shown)
		{
			var time = moment?.ToUnixTimeMilliseconds();
			var key = string.Join(",", shown);
			if (_nativeTropicalFilters is { } kept && kept.Moment == time && kept.Shown == key)
				return kept.Filters;

			FeatureFilter? inEffect = time is { } t
				? FeatureFilter.All(FeatureFilter.Compare("t0", Comparison.LessOrEqual, t), FeatureFilter.Compare("t1", Comparison.Greater, t))
				: null;
			var filters = shown.ToDictionary(id => id, id => inEffect is null
				? FeatureFilter.Is("pid", id)
				: FeatureFilter.All(FeatureFilter.Is("pid", id), inEffect));
			_nativeTropicalFilters = (time, key, filters);
			return filters;
		}
	}
}
