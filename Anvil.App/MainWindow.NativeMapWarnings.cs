// ===== NATIVE-MAP (bolt-on) warnings, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on, backed out with it =====
//
// NativeMaps draws NowCast's storm-based warnings from the SAME cached file MapLibre fetches (WarningService's
// warnings.geojson), read straight from disk into a GeoJsonSource, with warnings.js's look:
//
//     fill  0.05 x opacity, coloured by phenom          bottom to top: FF, MA, SV, TO (warnings.js sortKey),
//     line  1.0 x opacity, 2.5 / 3.75 / 5 px by tier    then the higher threat tier on top within each
//
// • WHEN: the file is read when the view loads and again every time WarningsViewModel.LastUpdated changes (a refresh that
//   pulled data, after the file is written). The view keeps the old polygons on screen until the new ones are cut.
// • WHAT: the warning layers are appended AFTER the basemap theme's, so changing them never reloads the basemap; the
//   ticks (ShowTornado...), the overall IsVisible and the Opacity slider re-style live. The filters are kept in fields,
//   so an opacity or colour change reloads nothing at all (TileMeshBuilder.BuildsSameMeshes compares filters by object).
// • NOT YET: the fly-to flash, click popups, and drawing warnings under the basemap's boundaries as MapLibre does.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// The name the warnings source is added under; the warning style layers read it.
		private const string NativeWarningsSource = "anvil-warnings";

		// Bottom to top, as warnings.js's sortKey stacks them: a county-sized flash flood polygon must not paint over the
		// tornado warning inside it. The colours are WarningsViewModel's (the same literals as warnings.js).
		private static readonly (string Phenom, string Color)[] NativeWarningKinds =
		[
			("FF", WarningsViewModel.FlashFloodFill),
			("MA", WarningsViewModel.MarineFill),
			("SV", WarningsViewModel.SevereFill),
			("TO", WarningsViewModel.TornadoFill),
		];

		// Outline width by damage-threat tier (WarningService.ThreatTier): 0 base, 1 considerable, 2 destructive/emergency.
		private static readonly double[] NativeWarningTierWidths = [2.5, 3.75, 5];

		// Made once (see the header): one filter per phenom for the fills, one per phenom and tier for the outlines.
		private static readonly Dictionary<string, FeatureFilter> NativeWarningFillFilters =
			NativeWarningKinds.ToDictionary(k => k.Phenom, k => FeatureFilter.Is("phenom", k.Phenom));

		private static readonly Dictionary<(string, int), FeatureFilter> NativeWarningLineFilters =
			NativeWarningKinds.SelectMany(k => Enumerable.Range(0, 3).Select(tier => (k.Phenom, tier)))
				.ToDictionary(key => key, key => FeatureFilter.All(
					FeatureFilter.Is("phenom", key.Phenom),
					key.tier == 0
						? FeatureFilter.Not(FeatureFilter.Any(FeatureFilter.Is("threat_tier", 1), FeatureFilter.Is("threat_tier", 2)))
						: FeatureFilter.Is("threat_tier", key.tier)));

		private readonly GeoJsonSource _nativeWarnings = new();

		// One read at a time: each read takes the file as it is then, so the last one to run always shows the newest data.
		private readonly SemaphoreSlim _nativeWarningsRead = new(1, 1);

		// Called once from InitNativeMap.
		private void InitNativeWarnings() => ViewModel.Warnings.PropertyChanged += OnWarningsChangedForNativeMap;

		private void OnWarningsChangedForNativeMap(object? sender, PropertyChangedEventArgs e)
		{
			if (NativeMapHost.View is not { } view) return;
			switch (e.PropertyName)
			{
				case nameof(WarningsViewModel.LastUpdated):
					_ = ReadNativeWarningsAsync();
					break;
				case nameof(WarningsViewModel.IsVisible) or nameof(WarningsViewModel.Opacity)
					or nameof(WarningsViewModel.ShowTornado) or nameof(WarningsViewModel.ShowSevere)
					or nameof(WarningsViewModel.ShowFlashFlood) or nameof(WarningsViewModel.ShowMarine):
					view.MapStyle = ComposeNativeStyle();
					break;
			}
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeWarningsAsync(NativeMapView view)
		{
			view.AddSource(NativeWarningsSource, _nativeWarnings);
			await ReadNativeWarningsAsync();
		}

		private void StopNativeWarnings(NativeMapView view) => view.RemoveSource(NativeWarningsSource);

		// No file yet (warnings never fetched) = nothing to draw. A file that can't be read or parsed leaves the last
		// polygons up: the next refresh tries again.
		private async Task ReadNativeWarningsAsync()
		{
			var path = Path.Combine(_warningService.CacheDirectory, WarningService.CacheFileName);
			await _nativeWarningsRead.WaitAsync();
			try
			{
				if (!File.Exists(path))
				{
					_nativeWarnings.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => _nativeWarnings.SetData(bytes));
				_logger.LogInformation("NativeMaps warnings: {Count} shapes", _nativeWarnings.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the warnings file");
			}
			finally
			{
				_nativeWarningsRead.Release();
			}
		}

		// The basemap theme with Anvil's overlays appended after it (warnings so far).
		private NativeMapStyle ComposeNativeStyle()
		{
			var basemap = NativeStyleFor(ViewModel.SelectedStyle);
			var warnings = NativeWarningLayers(ViewModel.Warnings);
			return warnings.Count == 0 ? basemap : new NativeMapStyle(basemap.Name, basemap.Layers.Concat(warnings));
		}

		// warnings.js's two layers, split by phenom (and tier for the outline width) because a NativeMaps layer has one
		// colour and one width. Only the ticked kinds, and nothing while the overlay is hidden (IsVisible already folds in
		// NowCast being on and any kind being ticked).
		private static List<StyleLayer> NativeWarningLayers(WarningsViewModel warnings)
		{
			var layers = new List<StyleLayer>();
			if (!warnings.IsVisible) return layers;
			var shown = NativeWarningKinds.Where(k => k.Phenom switch
			{
				"TO" => warnings.ShowTornado,
				"SV" => warnings.ShowSevere,
				"FF" => warnings.ShowFlashFlood,
				_ => warnings.ShowMarine,
			}).ToList();

			foreach (var (phenom, color) in shown)
			{
				layers.Add(new FillStyleLayer($"anvil-warning-fill-{phenom}", NativeWarningsSource, GeoJsonSource.DefaultLayerName,
					ColorRgba.FromHex(color))
				{
					Filter = NativeWarningFillFilters[phenom],
					Opacity = 0.05 * warnings.Opacity,
				});
			}
			foreach (var (phenom, color) in shown)
			{
				for (var tier = 0; tier < NativeWarningTierWidths.Length; tier++)
				{
					layers.Add(new LineStyleLayer($"anvil-warning-line-{phenom}-{tier}", NativeWarningsSource,
						GeoJsonSource.DefaultLayerName, ColorRgba.FromHex(color), NativeWarningTierWidths[tier])
					{
						Filter = NativeWarningLineFilters[(phenom, tier)],
						Opacity = warnings.Opacity,
					});
				}
			}
			return layers;
		}
	}
}
