// ===== NATIVE-MAP (bolt-on) warnings, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on, backed out with it =====
//
// NativeMaps draws the storm-based warnings of BOTH modes from the same cached files MapLibre fetches, read straight from
// disk into a GeoJsonSource each, with warnings.js's look (past-alerts.js reuses it too):
//
//     fill  0.05 x opacity, coloured by phenom          bottom to top: FF, MA, SV, TO (warnings.js sortKey),
//     line  1.0 x opacity, 2.5 / 3.75 / 5 px by tier    then the higher threat tier on top within each
//
//   NowCast   WarningService's warnings.geojson     read on view load + every WarningsViewModel.LastUpdated change
//   PastCast  PastAlertService's warnings-*.geojson  read whenever PastAlerts.Warnings.DataUrl changes (a loaded window),
//             drawn only while t0 <= displayed frame < t1 (PastAlerts.FrameTime), like past-alerts.js's time filter
//
// • The warning layers are appended AFTER the basemap theme's, so changing them never reloads the basemap. The ticks
//   (ShowTornado...), the overall IsVisible and the Opacity slider re-style live.
// • Filters are made ONCE (live) or once per frame time (PastCast) and kept: MapView compares filters as objects, so an
//   opacity change rebuilds nothing, and a new frame time only re-filters the warnings' tiles in place (MapView restyles a
//   cache whose layers didn't move, showing the old shapes until the new ones are ready, so playback doesn't blink).
// • NOT YET: PastCast's watches, the fly-to flash, click popups, and drawing under the basemap's boundaries as MapLibre does.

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
		// The names the two warning sources are added under; their style layers read them.
		private const string NativeWarningsSource = "anvil-warnings";
		private const string NativePastWarningsSource = "anvil-past-warnings";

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

		// NowCast's filters, made once (see the header). Key: (phenom, tier), tier null = the fill.
		private static readonly Dictionary<(string, int?), FeatureFilter> NativeLiveWarningFilters = NativeWarningFilters(null);

		private readonly GeoJsonSource _nativeWarnings = new();
		private readonly GeoJsonSource _nativePastWarnings = new();

		// PastCast's filters for the frame time they were made for.
		private (long Time, Dictionary<(string, int?), FeatureFilter> Filters)? _nativePastWarningFilters;

		// One file read at a time: each read takes its file as it is then, so the last one to run shows the newest data.
		private readonly SemaphoreSlim _nativeWarningsRead = new(1, 1);

		// Called once from InitNativeMap.
		private void InitNativeWarnings()
		{
			ViewModel.Warnings.PropertyChanged += OnLiveWarningsChangedForNativeMap;
			ViewModel.PastAlerts.Warnings.PropertyChanged += OnPastWarningsChangedForNativeMap;
			ViewModel.PastAlerts.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(PastAlertsViewModel.FrameTime) && NativeMapHost.View is { } view)
					view.MapStyle = ComposeNativeStyle();
			};
		}

		private void OnLiveWarningsChangedForNativeMap(object? sender, PropertyChangedEventArgs e)
		{
			if (NativeMapHost.View is not { } view) return;
			if (e.PropertyName == nameof(WarningsViewModel.LastUpdated))
				_ = ReadNativeLiveWarningsAsync();
			else if (IsWarningLookProperty(e.PropertyName))
				view.MapStyle = ComposeNativeStyle();
		}

		private void OnPastWarningsChangedForNativeMap(object? sender, PropertyChangedEventArgs e)
		{
			if (NativeMapHost.View is not { } view) return;
			if (e.PropertyName == nameof(PastPhenomOverlay.DataUrl))
				_ = ReadNativePastWarningsAsync();
			else if (IsWarningLookProperty(e.PropertyName))
				view.MapStyle = ComposeNativeStyle();
		}

		private static bool IsWarningLookProperty(string? name) =>
			name is nameof(PhenomOverlayViewModel.IsVisible) or nameof(PhenomOverlayViewModel.Opacity)
				or nameof(PhenomOverlayViewModel.ShowTornado) or nameof(PhenomOverlayViewModel.ShowSevere)
				or nameof(PhenomOverlayViewModel.ShowFlashFlood) or nameof(PhenomOverlayViewModel.ShowMarine);

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeWarningsAsync(NativeMapView view)
		{
			view.AddSource(NativeWarningsSource, _nativeWarnings);
			view.AddSource(NativePastWarningsSource, _nativePastWarnings);
			await ReadNativeLiveWarningsAsync();
			await ReadNativePastWarningsAsync();
		}

		private void StopNativeWarnings(NativeMapView view)
		{
			view.RemoveSource(NativeWarningsSource);
			view.RemoveSource(NativePastWarningsSource);
		}

		private Task ReadNativeLiveWarningsAsync() =>
			ReadNativeOverlayFileAsync(_nativeWarnings, Path.Combine(_warningService.CacheDirectory, WarningService.CacheFileName), "warnings");

		// The page loads https://pastalerts/<file>; the same file sits in PastAlertService's cache folder.
		private Task ReadNativePastWarningsAsync()
		{
			var url = ViewModel.PastAlerts.Warnings.DataUrl;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_pastAlertService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			return ReadNativeOverlayFileAsync(_nativePastWarnings, path, "PastCast warnings");
		}

		// No file (never fetched, or no replay loaded) = nothing to draw. A file that can't be read or parsed leaves the
		// last polygons up: the next refresh or load tries again.
		private async Task ReadNativeOverlayFileAsync(GeoJsonSource source, string? path, string what)
		{
			await _nativeWarningsRead.WaitAsync();
			try
			{
				if (path is null || !File.Exists(path))
				{
					source.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => source.SetData(bytes));
				_logger.LogInformation("NativeMaps {What}: {Count} shapes", what, source.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the {What} file", what);
			}
			finally
			{
				_nativeWarningsRead.Release();
			}
		}

		// The basemap theme with Anvil's overlays appended after it: NowCast's warnings, then PastCast's (only one mode
		// draws at a time; each overlay's IsVisible folds its mode in).
		private NativeMapStyle ComposeNativeStyle()
		{
			var basemap = NativeStyleFor(ViewModel.SelectedStyle);
			var overlays = new List<StyleLayer>();
			overlays.AddRange(NativeWarningLayers(ViewModel.Warnings, NativeWarningsSource, "anvil-warning", NativeLiveWarningFilters));
			if (NativePastWarningFilters() is { } pastFilters)
				overlays.AddRange(NativeWarningLayers(ViewModel.PastAlerts.Warnings, NativePastWarningsSource, "anvil-past-warning", pastFilters));
			return overlays.Count == 0 ? basemap : new NativeMapStyle(basemap.Name, basemap.Layers.Concat(overlays));
		}

		// The filters for the displayed frame, remade only when the frame moves. No frame = nothing drawn, as in
		// past-alerts.js.
		private Dictionary<(string, int?), FeatureFilter>? NativePastWarningFilters()
		{
			if (ViewModel.PastAlerts.FrameTime is not { } frame) return null;
			var time = frame.ToUnixTimeMilliseconds();
			if (_nativePastWarningFilters is not { } kept || kept.Time != time)
				_nativePastWarningFilters = kept = (time, NativeWarningFilters(time));
			return kept.Filters;
		}

		// One filter per phenom for the fills and one per phenom and tier for the outlines. With a time, each also keeps
		// only what was in effect then: t0 <= time < t1 (Unix ms, as PastAlertService writes them).
		private static Dictionary<(string, int?), FeatureFilter> NativeWarningFilters(long? time)
		{
			var filters = new Dictionary<(string, int?), FeatureFilter>();
			foreach (var (phenom, _) in NativeWarningKinds)
			{
				filters[(phenom, null)] = InEffect(FeatureFilter.Is("phenom", phenom));
				for (var tier = 0; tier < NativeWarningTierWidths.Length; tier++)
				{
					var tierFilter = tier == 0
						? FeatureFilter.Not(FeatureFilter.Any(FeatureFilter.Is("threat_tier", 1), FeatureFilter.Is("threat_tier", 2)))
						: FeatureFilter.Is("threat_tier", tier);
					filters[(phenom, tier)] = InEffect(FeatureFilter.All(FeatureFilter.Is("phenom", phenom), tierFilter));
				}
			}
			return filters;

			FeatureFilter InEffect(FeatureFilter filter) => time is not { } t
				? filter
				: FeatureFilter.All(filter,
					FeatureFilter.Compare("t0", Comparison.LessOrEqual, t),
					FeatureFilter.Compare("t1", Comparison.Greater, t));
		}

		// warnings.js's two layers, split by phenom (and tier for the outline width) because a NativeMaps layer has one
		// colour and one width. Only the ticked kinds, and nothing while the overlay is hidden (IsVisible already folds in
		// its mode being on and any kind being ticked).
		private static List<StyleLayer> NativeWarningLayers(PhenomOverlayViewModel warnings, string source, string idPrefix,
			Dictionary<(string, int?), FeatureFilter> filters)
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
				layers.Add(new FillStyleLayer($"{idPrefix}-fill-{phenom}", source, GeoJsonSource.DefaultLayerName, ColorRgba.FromHex(color))
				{
					Filter = filters[(phenom, null)],
					Opacity = 0.05 * warnings.Opacity,
				});
			}
			foreach (var (phenom, color) in shown)
			{
				for (var tier = 0; tier < NativeWarningTierWidths.Length; tier++)
				{
					layers.Add(new LineStyleLayer($"{idPrefix}-line-{phenom}-{tier}", source, GeoJsonSource.DefaultLayerName,
						ColorRgba.FromHex(color), NativeWarningTierWidths[tier])
					{
						Filter = filters[(phenom, tier)],
						Opacity = warnings.Opacity,
					});
				}
			}
			return layers;
		}
	}
}
