// ===== NATIVE-MAP (bolt-on) alerts, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on, backed out with it =====
//
// NativeMaps draws the WARNINGS and WATCHES of both modes from the same cached files MapLibre fetches, each read straight
// from disk into a GeoJsonSource of its own, with the looks of warnings.js and watches.js (past-alerts.js reuses both):
//
//               fill             outline                            bottom to top (the .js sortKey)
//   warnings    0.05 x opacity   1.0 x opacity, 2.5/3.75/5 px by tier   FF, MA, SV, TO, then higher tier on top
//   watches     0.08 x opacity   0.9 x opacity, 2 px                    flood (FA/FL/FF), SV, TO
//
//   NowCast   WarningService / SpcWatchService's cache file    read on view load + every LastUpdated change (a refresh
//                                                              that pulled data, after the file is written)
//   PastCast  PastAlertService's warnings-* / watches-* file   read whenever the overlay's DataUrl changes (a loaded
//                                                              window), drawn only while t0 <= displayed frame < t1
//
// • Layers are appended AFTER the basemap theme's (watches under warnings, as in MapLibre), so changing them never
//   reloads the basemap. The ticks (ShowTornado...), the overall IsVisible and the Opacity slider re-style live.
// • Filters are made ONCE (NowCast) or once per frame time (PastCast) and kept: MapView compares filters as objects, so
//   an opacity change rebuilds nothing, and a new frame time only re-filters the overlay's tiles in place (MapView restyles
//   a cache whose layers didn't move, showing the old shapes until the new ones are ready, so playback doesn't blink).
// • NOT YET: the fly-to flash, click popups, and drawing under the basemap's boundaries as MapLibre does.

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
		// What a kind of alert looks like. Kinds run bottom to top; each is named by the tick that shows it (TO, SV, FF for
		// the flood row, MA) and lists the phenom codes it draws. One outline width = no tiers.
		private sealed record NativeAlertLook(
			(string Tick, string[] Phenoms, string Color)[] Kinds, double FillOpacity, double LineOpacity, double[] TierWidths);

		// warnings.js. The colours are WarningsViewModel's (the same literals).
		private static readonly NativeAlertLook NativeWarningLook = new(
			[
				("FF", ["FF"], WarningsViewModel.FlashFloodFill),
				("MA", ["MA"], WarningsViewModel.MarineFill),
				("SV", ["SV"], WarningsViewModel.SevereFill),
				("TO", ["TO"], WarningsViewModel.TornadoFill),
			],
			FillOpacity: 0.05, LineOpacity: 1.0, TierWidths: [2.5, 3.75, 5]);

		// watches.js. Its TO red is a touch different from the warnings' (mirrored here as a literal); flood is WatchFlood's.
		private static readonly NativeAlertLook NativeWatchLook = new(
			[
				("FF", ["FA", "FL", "FF"], WatchFlood.Color),
				("SV", ["SV"], "#FFD21A"),
				("TO", ["TO"], "#FF3B30"),
			],
			FillOpacity: 0.08, LineOpacity: 0.9, TierWidths: [2]);

		// One overlay on the native map: its source, its look, the view model with its ticks and opacity, where its file
		// is, and (PastCast) the moment it shows.
		private sealed class NativeAlertOverlay(string sourceName, string idPrefix, NativeAlertLook look,
			PhenomOverlayViewModel viewModel, string reloadOn, Func<string?> filePath, Func<DateTimeOffset?>? frameTime = null,
			Func<bool>? wholeWindowWhenNoFrame = null)
		{
			// PastCast Reports only: no frame to follow, so the whole range is drawn.
			private bool WholeWindow() => wholeWindowWhenNoFrame?.Invoke() == true;

			private (long? Time, Dictionary<(string, int?), FeatureFilter> Filters)? _filters;

			public string SourceName => sourceName;

			public string What => idPrefix;

			public GeoJsonSource Source { get; } = new();

			public PhenomOverlayViewModel ViewModel => viewModel;

			/// <summary>The view-model property that means "the file changed: read it again".</summary>
			public string ReloadOn => reloadOn;

			public string? FilePath => filePath();

			public bool IsTimed => frameTime != null;

			// Only the ticked kinds, and nothing while the overlay is hidden (IsVisible folds in its mode being on and any
			// kind being ticked) or, for PastCast, before there is a frame to show.
			public IEnumerable<StyleLayer> Layers()
			{
				if (!viewModel.IsVisible || Filters() is not { } filters) yield break;
				var shown = look.Kinds.Where(k => k.Tick switch
				{
					"TO" => viewModel.ShowTornado,
					"SV" => viewModel.ShowSevere,
					"FF" => viewModel.ShowFlashFlood,
					_ => viewModel.ShowMarine,
				}).ToList();

				foreach (var (tick, _, color) in shown)
				{
					yield return new FillStyleLayer($"{idPrefix}-fill-{tick}", sourceName, GeoJsonSource.DefaultLayerName, ColorRgba.FromHex(color))
					{
						Filter = filters[(tick, null)],
						Opacity = look.FillOpacity * viewModel.Opacity,
					};
				}
				foreach (var (tick, _, color) in shown)
				{
					for (var tier = 0; tier < look.TierWidths.Length; tier++)
					{
						yield return new LineStyleLayer($"{idPrefix}-line-{tick}-{tier}", sourceName, GeoJsonSource.DefaultLayerName,
							ColorRgba.FromHex(color), look.TierWidths[tier])
						{
							Filter = filters[(tick, tier)],
							Opacity = look.LineOpacity * viewModel.Opacity,
						};
					}
				}
			}

			// Kept until the frame time moves (NowCast: forever), so an unchanged filter is the same object.
			private Dictionary<(string, int?), FeatureFilter>? Filters()
			{
				long? time = null;
				if (frameTime != null)
				{
					// Reports only has no frame: draw every alert of the range (no time filter, as NowCast).
					if (frameTime() is { } frame) time = frame.ToUnixTimeMilliseconds();
					else if (!WholeWindow()) return null;
				}
				if (_filters is not { } kept || kept.Time != time)
					_filters = kept = (time, MakeFilters(time));
				return kept.Filters;
			}

			// Per kind: one filter for the fill and one per tier for the outline. With tiers, tier 0 is anything not 1 or 2
			// (WarningService.ThreatTier). With a time, only what was in effect then: t0 <= time < t1 (Unix ms, as
			// PastAlertService writes them).
			private Dictionary<(string, int?), FeatureFilter> MakeFilters(long? time)
			{
				var filters = new Dictionary<(string, int?), FeatureFilter>();
				foreach (var (tick, phenoms, _) in look.Kinds)
				{
					var kind = FeatureFilter.IsAnyOf("phenom", phenoms);
					filters[(tick, null)] = InEffect(kind);
					for (var tier = 0; tier < look.TierWidths.Length; tier++)
					{
						filters[(tick, tier)] = InEffect(look.TierWidths.Length == 1 ? kind
							: FeatureFilter.All(kind, tier == 0
								? FeatureFilter.Not(FeatureFilter.Any(FeatureFilter.Is("threat_tier", 1), FeatureFilter.Is("threat_tier", 2)))
								: FeatureFilter.Is("threat_tier", tier)));
					}
				}
				return filters;

				FeatureFilter InEffect(FeatureFilter filter) => time is not { } t
					? filter
					: FeatureFilter.All(filter,
						FeatureFilter.Compare("t0", Comparison.LessOrEqual, t),
						FeatureFilter.Compare("t1", Comparison.Greater, t));
			}
		}

		// Bottom to top: watches under warnings, NowCast's then PastCast's (only one mode draws at a time).
		private NativeAlertOverlay[] _nativeAlerts = [];

		// One file read at a time: each read takes its file as it is then, so the last one to run shows the newest data.
		private readonly SemaphoreSlim _nativeAlertRead = new(1, 1);

		// Called once from InitNativeMap.
		private void InitNativeAlerts()
		{
			var past = ViewModel.PastAlerts;
			_nativeAlerts =
			[
				new("anvil-watches", "anvil-watch", NativeWatchLook, ViewModel.Watches, nameof(WatchesViewModel.LastUpdated),
					() => Path.Combine(_spcWatchService.CacheDirectory, SpcWatchService.CacheFileName)),
				new("anvil-warnings", "anvil-warning", NativeWarningLook, ViewModel.Warnings, nameof(WarningsViewModel.LastUpdated),
					() => Path.Combine(_warningService.CacheDirectory, WarningService.CacheFileName)),
				new("anvil-past-watches", "anvil-past-watch", NativeWatchLook, past.Watches, nameof(PastPhenomOverlay.DataUrl),
					() => PastAlertFile(past.Watches.DataUrl), () => past.FrameTime, () => past.ShowsWholeWindow),
				new("anvil-past-warnings", "anvil-past-warning", NativeWarningLook, past.Warnings, nameof(PastPhenomOverlay.DataUrl),
					() => PastAlertFile(past.Warnings.DataUrl), () => past.FrameTime, () => past.ShowsWholeWindow),
			];

			foreach (var overlay in _nativeAlerts)
			{
				overlay.ViewModel.PropertyChanged += (_, e) =>
				{
					if (NativeMapHost.View is not { } view) return;
					if (e.PropertyName == overlay.ReloadOn)
						_ = ReadNativeAlertFileAsync(overlay);
					else if (IsAlertLookProperty(e.PropertyName))
						view.MapStyle = ComposeNativeStyle();
				};
			}
			past.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(PastAlertsViewModel.FrameTime) or nameof(PastAlertsViewModel.ShowsWholeWindow)
					&& NativeMapHost.View is { } view)
					view.MapStyle = ComposeNativeStyle();
			};
		}

		private static bool IsAlertLookProperty(string? name) =>
			name is nameof(PhenomOverlayViewModel.IsVisible) or nameof(PhenomOverlayViewModel.Opacity)
				or nameof(PhenomOverlayViewModel.ShowTornado) or nameof(PhenomOverlayViewModel.ShowSevere)
				or nameof(PhenomOverlayViewModel.ShowFlashFlood) or nameof(PhenomOverlayViewModel.ShowMarine);

		// The page loads https://pastalerts/<file>; the same file sits in PastAlertService's cache folder. Empty = no window.
		private string? PastAlertFile(string url) =>
			Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_pastAlertService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeAlertsAsync(NativeMapView view)
		{
			foreach (var overlay in _nativeAlerts)
				view.AddSource(overlay.SourceName, overlay.Source);
			foreach (var overlay in _nativeAlerts)
				await ReadNativeAlertFileAsync(overlay);
		}

		private void StopNativeAlerts(NativeMapView view)
		{
			foreach (var overlay in _nativeAlerts)
				view.RemoveSource(overlay.SourceName);
		}

		// No file (never fetched, or no replay loaded) = nothing to draw. A file that can't be read or parsed leaves the
		// last shapes up: the next refresh or load tries again.
		private async Task ReadNativeAlertFileAsync(NativeAlertOverlay overlay)
		{
			await _nativeAlertRead.WaitAsync();
			try
			{
				if (overlay.FilePath is not { } path || !File.Exists(path))
				{
					overlay.Source.Clear();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => overlay.Source.SetData(bytes));
				_logger.LogInformation("NativeMaps {What}: {Count} shapes", overlay.What, overlay.Source.ShapeCount);
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the {What} file", overlay.What);
			}
			finally
			{
				_nativeAlertRead.Release();
			}
		}

		// The basemap theme with Anvil's overlays appended after it, bottom to top: tropical zones, the SPC outlook and
		// discussions (big areas), the alerts, the damage surveys, the storm cells, then the state isolation's hover, mask and outline, which cover
		// everything, the storm report dots over even those, and the radar-site keys on top of all (each family's
		// MainWindow.NativeMap*.cs has its layers).
		// The model field's image goes INTO the basemap, just under its first boundary layer (model-field.js's place), and
		// the radar's just over it (radar.js beforeId).
		private NativeMapStyle ComposeNativeStyle()
		{
			var theme = NativeStyleFor(ViewModel.SelectedStyle);
			var boundaries = theme.Layers.ToList().FindIndex(l => l.Id.StartsWith("boundaries", StringComparison.Ordinal));
			var basemapLayers = theme.Layers.ToList();
			basemapLayers.InsertRange(boundaries < 0 ? basemapLayers.Count : boundaries, NativeRadarLayers().Prepend(NativeModelFieldLayer()));
			var basemap = new NativeMapStyle(theme.Name, basemapLayers);
			var overlays = NativeTropicalLayers()
				.Concat(NativeOutlookLayers())
				.Concat(NativeDiscussionLayers())
				.Concat(_nativeAlerts.SelectMany(o => o.Layers()))
				.Concat(NativeDamageSurveyLayers())
				.Concat(NativeStormCellLayers())
				.Concat(NativeScopeLayers())
				.Concat(NativeCountyLayers())
				.Concat(NativeStateLayers(basemap))
				.Concat(NativeStormReportLayers())
				.Concat(NativeSiteKeyLayers())
				.ToList();
			return new NativeMapStyle(basemap.Name, basemap.Layers.Concat(overlays));
		}
	}
}
