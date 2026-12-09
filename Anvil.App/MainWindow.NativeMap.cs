// ===== THE MAP: NativeMaps (the WebView MapLibre page was archived with radar engine V1, 2026-12-04) =====
//
// • NativeMapHost (Controls/Composites) is the map in MainWindow.xaml; all the chrome declared after it (headers, rail,
//   strip, panes) sits on top. Menus anchor on, and focus goes to, MapSurface (the host).
// • STARTUP: the view's first load starts the camera on the main region (CONUS), opens the basemap, starts every layer
//   below, then runs the view models' map-ready fan-out once (MapViewModel.OnMapsReadyAsync; the page's 'mapReady'
//   message used to fire it).
// • THE BASEMAP: the THEME (Anvil's five style ids map 1:1 onto NativeMaps' five Protomaps themes, live) and the SOURCE:
//   online tiles when they are on (a TileJSON URL or a {z}/{x}/{y} template, as UrlTileSource), otherwise the offline map
//   file (a PMTiles archive). Re-opened live when Settings changes either. A remote PMTiles URL isn't readable yet, so
//   then the offline file is drawn and the status says so (Settings, Dev, Map).
// • Overlays are appended to the basemap theme by ComposeNativeStyle, one
//   partial file per family: MainWindow.NativeMapAlerts.cs (warnings + watches, NowCast + PastCast) and
//   MainWindow.NativeMapDiscussions.cs (MDs/MPDs, with the first click on the native map) and
//   MainWindow.NativeMapStates.cs (the CONUS / state mask, hover, click-to-isolate, framing) and
//   MainWindow.NativeMapStormReports.cs (the report dots, with the map popup card NativeMapHost shows),
//   MainWindow.NativeMapDamageSurveys.cs, MainWindow.NativeMapTropical.cs and MainWindow.NativeMapStormCells.cs (all with
//   cards; cells with NativeMaps icons) so far. Clicks on any of them go through ONE handler, MainWindow.NativeMapClicks.cs,
//   which picks who answers. MainWindow.NativeMapMarkers.cs has the radar-site keys, reticle and search pin: XAML in
//   NativeMapHost's map overlay, fed by MapService.Markers (MapMarkersMirror). MainWindow.NativeMapOutlook.cs draws the
//   SPC outlook (hatched with NativeMaps' FillHatch) from MapService.Outlook (MapOutlookMirror), and
//   MainWindow.NativeMapCounties.cs the county names. MainWindow.NativeMapScope.cs draws the range rings and ruler from
//   MapService.Scope (MapScopeMirror), whose site and reach radar engine V2 reports for the shown frame.
//   MainWindow.NativeMapModelField.cs draws ForeCast's model field (a NativeMaps image layer) from MapService.ModelField.
// • RADAR (engine V2, docs/radar-engine-v2-plan.md): MainWindow.NativeMapRadar.cs decodes the loop's cached tilt files in
//   C# (RadarSweepReader, RadarSweepImage, RadarRamps) and draws the shown frame, following MapService.Radar (MapRadarMirror).
//   V2 is the only radar engine and makes the reports the loop runs on (MainWindow.NativeMapRadarReports.cs,
//   MainWindow.NativeMapStormMotion.cs). The loop itself is still V1's fenced C# (RadarViewModel, RadarLoopEngine).
// • DOUBLE / QUAD PANES: the one native view is split by NativeMaps' Panes (NativeMapHost binds Radar.PaneLayout), every
//   pane drawn from the same camera and tiles; per-pane differences are hidden layers (the model field's compare panes).

using System;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Themes.Protomaps;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// One HTTP client for every online source the native view opens, so connections are shared across re-opens.
		private static readonly HttpClient NativeTileHttp = UrlTileSource.CreateHttpClient();

		// The source the native view is drawing (an offline archive or online tiles), which open is the newest, and the
		// camera it last showed (kept if the view is rebuilt).
		private ITileSource? _nativeSource;
		private int _nativeSourceVersion;
		private MapCameraState? _nativeCamera;

		// The one-world map's knobs (NativeMaps MapCamera), set on each load. NativeWorldFill: how much of the map's shorter
		// side the whole world fills when zoomed all the way out (0.8 = 80 percent, a margin of backdrop round it; 0 = no
		// limit). NativeWorldKeep: how much map always stays on screen, as a share of the shorter side (0.8 = 720 px of a
		// 1600 x 900 map); lower lets the world be dragged further off, edges and all. Best kept equal to NativeWorldFill:
		// lower, a fully zoomed-out world can be pushed partly off; higher, zooming in near the map's edge nudges the map
		// away from the cursor. NativeKeepsWorldInView: the edge rule that NativeWorldKeep
		// sets; false turns it off, to check whether it is behind a problem. The panes and bars over the map play no part
		// in any of these (DevJohn, 2026-12-09).
		private const double NativeWorldFill = 0.8;
		private const double NativeWorldKeep = 0.8;
		private const bool NativeKeepsWorldInView = true;

		// See-through water (a backdrop is on): one style per palette at the current Water tint (Settings → Appearance).
		// A new tint empties the cache, so a slider drag builds only the palette on screen.
		private readonly System.Collections.Generic.Dictionary<ProtomapsPalette, NativeMapStyle> _seeThroughWaterStyles = new();
		private double _seeThroughWaterTint = -1;
		private bool _nativeTileFailureReported;

		// The view models' map-ready fan-out has run (once per run, on the native view's first load).
		private bool _mapReadyFired;

		// The element the map shows in; menus anchor on it and focus goes to it.
		private UIElement MapSurface => NativeMapHost;

		// Called once from the constructor, after InitializeComponent.
		private void InitNativeMap()
		{
			ViewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapViewModel.SelectedStyle) && NativeMapHost.View is { } view)
					view.MapStyle = ComposeNativeStyle();
			};
			_settingsService.Settings.PropertyChanged += OnNativeMapFileSettingChanged;
			InitNativeAlerts();
			InitNativeDiscussions();
			InitNativeStates();
			InitNativeStormReports();
			InitNativeDamageSurveys();
			InitNativeTropical();
			InitNativeStormCells();
			InitNativeMarkers();
			InitNativeCounties();
			InitNativeOutlook();
			InitNativeScope();
			InitNativeModelField();
			InitNativeRadar();
			InitNativeInspect();
		}

		private async void OnNativeMapViewLoaded(object sender, RoutedEventArgs e)
		{
			var view = (NativeMapView)sender;
			_logger.LogInformation("Map engine: NativeMapView loaded, {Width}x{Height}", view.ActualWidth, view.ActualHeight);
			// Every step is logged and any failure lands on the Dev page: an async void handler otherwise fails silently.
			try
			{
				_nativeTileFailureReported = false;
				view.MapStyle = ComposeNativeStyle();
				view.TileFailed += OnNativeTileFailed;
				view.Rendered += OnNativeMapDrawn;
				view.Camera.WorldFill = NativeWorldFill;
				view.Camera.WorldKeep = NativeWorldKeep;
				view.Camera.KeepsWorldInView = NativeKeepsWorldInView;

					// First load: start on the main region (CONUS). A later load (the view rebuilt) keeps the camera it had.
				if (_nativeCamera is null)
				{
					var main = ViewModel.MainRegion;
					_nativeCamera = new MapCameraState(main?.Longitude ?? -95.5, main?.Latitude ?? 37.0, main?.Zoom ?? 4, 0, 0);
				}
				ApplyNativeCamera(view, _nativeCamera);
				view.CameraChanged += OnNativeCameraChanged;

				await OpenNativeSourceAsync(view);
				await StartNativeAlertsAsync(view);
				await StartNativeDiscussionsAsync(view);
				await StartNativeStatesAsync(view);
				await StartNativeStormReportsAsync(view);
				await StartNativeDamageSurveysAsync(view);
				await StartNativeTropicalAsync(view);
				StartNativeStormCells(view);
				StartNativeSiteKeys(view);
				await StartNativeOutlookAsync(view);
				await StartNativeCountiesAsync(view);
				StartNativeScope(view);
				await StartNativeModelFieldAsync(view);
				StartNativeRadar(view);
				StartNativeInspect(view);
				StartNativeClicks(view);
				_logger.LogInformation("Map engine: NativeMaps ready. {Status}", ViewModel.MapEngine.Status);

				// MAP READY, once per run: the view models' map-ready fan-out (overlays, the home radar, a restored state).
				// The page's 'mapReady' message used to fire this; the native view is the map now.
				if (!_mapReadyFired)
				{
					_mapReadyFired = true;
					LaunchTiming.Mark("map view");
#if DEBUG
					// DEV-ONLY UI-thread heartbeat (perf.ui): is input to the map delayed on THIS thread? Grep perf.ui.
					UiThreadProbe.Start();
#endif
					FrameNativeRestoredState(view);
					await ViewModel.OnMapsReadyAsync();
					LaunchTiming.Mark("map-ready");
					LaunchTiming.LogMarks(_logger);
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "Map engine: NativeMaps failed to start");
				ViewModel.MapEngine.Status = $"NativeMaps failed to start: {ex.GetType().Name}: {ex.Message}";
			}
		}

		// Each native map draw's time on the UI thread, for the perf.ui line (UiThreadProbe): the startup freeze hunt.
		private static void OnNativeMapDrawn(object? sender, EventArgs e)
		{
			if (sender is not NativeMapView view) return;
			var t = view.LastDrawTimings;
			RadarPerfCounters.NoteMapDraw(t.Total, t.Tiles, t.Labels, t.Layers, t.Present, t.NewGpuTiles);
		}

		private static void ApplyNativeCamera(NativeMapView view, MapCameraState camera)
		{
			view.CenterLongitude = camera.Longitude;
			view.CenterLatitude = camera.Latitude;
			view.Zoom = camera.Zoom;
			view.Bearing = camera.Bearing;
			view.Pitch = camera.Pitch;
		}

		private void OnNativeMapViewUnloaded(object sender, RoutedEventArgs e)
		{
			var view = (NativeMapView)sender;
			view.CameraChanged -= OnNativeCameraChanged;
			view.TileFailed -= OnNativeTileFailed;
			view.Rendered -= OnNativeMapDrawn;
			StopNativeAlerts(view);
			StopNativeDiscussions(view);
			StopNativeStates(view);
			StopNativeStormReports(view);
			StopNativeDamageSurveys(view);
			StopNativeTropical(view);
			StopNativeStormCells(view);
			StopNativeSiteKeys(view);
			StopNativeOutlook(view);
			StopNativeCounties(view);
			StopNativeScope(view);
			StopNativeClicks(view);
			StopNativeInspect(view);
			StopNativeRadar();
			view.RemoveSource(ProtomapsTheme.SourceName);
			(_nativeSource as IDisposable)?.Dispose();
			_nativeSource = null;
			_nativeSourceVersion++; // an open still in flight disposes what it opens
		}

		private void OnNativeCameraChanged(object? sender, EventArgs e)
		{
			if (sender is NativeMapView view)
				_nativeCamera = new MapCameraState(view.CenterLongitude, view.CenterLatitude, view.Zoom, view.Bearing, view.Pitch);
		}

		// Raised on a background thread. Logged every time; shown on the Dev page once per switch so it can't flood.
		private void OnNativeTileFailed(object? sender, TileLoadFailedEventArgs e)
		{
			_logger.LogWarning(e.Exception, "NativeMaps tile {Tile} failed", e.Tile);
			if (_nativeTileFailureReported) return;
			_nativeTileFailureReported = true;
			DispatcherQueue.TryEnqueue(() => ViewModel.MapEngine.Status += " A tile failed to load (see the log).");
		}

		// The basemap source changed (Settings → Storage's map in use, or the online tiles switch / URL): the native view
		// re-opens it, like the WebView's live switch.
		private void OnNativeMapFileSettingChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is not (nameof(AppSettings.BasemapFilePath) or nameof(AppSettings.MapDataFolder)
				or nameof(AppSettings.UseOnlineTiles) or nameof(AppSettings.OnlineTilesUrl))) return;
			DispatcherQueue.TryEnqueue(async () =>
			{
				if (NativeMapHost.View is { } view) await OpenNativeSourceAsync(view);
			});
		}

		// Online when MapLibre is online (the same IsOnlineTilesActive rule), otherwise the offline file. Status lines
		// never show the online URL: it carries the API key.
		private async Task OpenNativeSourceAsync(NativeMapView view)
		{
			var version = ++_nativeSourceVersion;
			ITileSource source;
			string drawing;
			try
			{
				if (ViewModel.IsOnlineTilesActive && OpenOnlineSourceAsync(ViewModel.OnlineTilesUrl) is { } online)
				{
					source = await online;
					drawing = "online tiles";
				}
				else
				{
					var file = _settingsService.MapDataFileName;
					var path = Path.Combine(_settingsService.MapDataFolder, file);
					if (!File.Exists(path))
					{
						if (version != _nativeSourceVersion) return;
						view.RemoveSource(ProtomapsTheme.SourceName);
						ViewModel.MapEngine.Status = $"NativeMaps has no map to draw: {path} is missing.";
						return;
					}
					source = await PmtilesArchive.OpenFileAsync(path);
					drawing = ViewModel.IsOnlineTilesActive
						? $"{file}. MapLibre is on remote PMTiles, which NativeMaps can't read yet"
						: file;
				}
			}
			catch (Exception ex)
			{
				_logger.LogError(ex, "NativeMaps could not open its basemap source");
				if (version == _nativeSourceVersion)
					ViewModel.MapEngine.Status = $"NativeMaps could not open its map: {ex.Message}";
				return;
			}

			// The view was switched away, or a newer open started, while this one opened: don't leak the source.
			if (!ReferenceEquals(NativeMapHost.View, view) || version != _nativeSourceVersion)
			{
				(source as IDisposable)?.Dispose();
				return;
			}

			var previous = _nativeSource;
			view.AddSource(ProtomapsTheme.SourceName, source); // replaces the previous source under the same name
			_nativeSource = source;
			(previous as IDisposable)?.Dispose();

			ViewModel.MapEngine.Status = $"NativeMaps is drawing {drawing}.";
			_logger.LogInformation("NativeMaps basemap source: {Kind}", source.GetType().Name);
		}

		// Anvil's one online URL setting has three forms, told apart the way map.js's tileSourceFor does: a remote PMTiles
		// archive (not readable by NativeMaps yet: null, so the offline file is drawn), a TileJSON document (the Protomaps
		// API default), or a raw {z}/{x}/{y} template (the Protomaps basemap tops out at z15, as in map.js).
		private static Task<UrlTileSource>? OpenOnlineSourceAsync(string url)
		{
			if (url.StartsWith("pmtiles://", StringComparison.OrdinalIgnoreCase)) return null;
			var path = url.Split('?')[0];
			if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
				return UrlTileSource.FromTileJsonAsync(url, NativeTileHttp);
			return Task.FromResult(new UrlTileSource(url, 0, 15, NativeTileHttp));
		}

		// Anvil's style ids (StyleProvider) → the matching NativeMaps theme. An imported style has no native twin, so it
		// gets Data Viz Black, Anvil's default look. With a BACKDROP picked (Settings → Appearance) the water is see-through,
		// so the backdrop behind the map shows in the ocean and lakes, tinted by the theme's water colour as much as the
		// Water tint says (0% clear, 100% solid).
		private NativeMapStyle NativeStyleFor(MapStyle? style)
		{
			var (solid, palette) = style?.Id switch
			{
				"regular" => (ProtomapsTheme.Light, ProtomapsPalette.Light),
				"dark" => (ProtomapsTheme.Dark, ProtomapsPalette.Dark),
				"dataVizlight" => (ProtomapsTheme.DataVizLight, ProtomapsPalette.DataVizLight),
				"dataVizGrayscale" => (ProtomapsTheme.Grayscale, ProtomapsPalette.Grayscale),
				_ => (ProtomapsTheme.DataVizBlack, ProtomapsPalette.DataVizBlack),
			};
			if (ViewModel.Theme.SelectedBackdrop.Kind == BackdropKind.None)
				return solid;
			// Built once per palette and tint: ComposeNativeStyle runs on every overlay change.
			var tint = ViewModel.Theme.WaterTint;
			if (tint != _seeThroughWaterTint)
			{
				_seeThroughWaterStyles.Clear();
				_seeThroughWaterTint = tint;
			}
			if (!_seeThroughWaterStyles.TryGetValue(palette, out var seeThrough))
			{
				seeThrough = ProtomapsTheme.Create(palette, waterOpacity: (float)(tint / 100));
				_seeThroughWaterStyles[palette] = seeThrough;
			}
			return seeThrough;
		}
	}
}
