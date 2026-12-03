// ===== NATIVE-MAP (bolt-on, dev switch, 2026-11-23) — grep "NATIVE-MAP (bolt-on)" for every hook =====
//
//   Settings → Dev → Map engine   [ MapLibre (WebView) | NativeMaps ]
//
//   MapLibre picked:  ┌ WebView2 map (every overlay) ┐        NativeMaps picked:  ┌ NativeMapView (the whole map) ──┐
//                     │                              │                            │   drawn where the WebView was;   │
//                     └──────────────────────────────┘                            └ the WebView is hidden underneath ┘
//
// • NativeMapHost (Controls/Composites) is declared straight after the WebView in MainWindow.xaml; its MapView sits behind
//   x:Load = IsActive = MapEngine.IsNativeMaps, so it is only BUILT while picked, and all the chrome declared after it
//   (headers, rail, strip, panes) still sits on top. (x:Load straight in a Window never builds: hence the UserControl.)
// • ONE MAP ENGINE (docs/radar-cutover-plan.md phase 6): once its page has loaded, the WebView is hidden while NativeMaps
//   is picked (MapEngineViewModel.ShowsWebMap), so the page stops drawing. It still takes every command, so every overlay
//   keeps its state and switching back is quick. Menus anchor on, and focus goes to, MapSurface: whichever one shows.
// • HANDED ACROSS: the camera (window.getCamera → the view on load; the view's last camera → window.jumpCamera on the way
//   back), the basemap THEME (Anvil's five style ids map 1:1 onto NativeMaps' five Protomaps themes, live), and the
//   basemap SOURCE: online tiles when MapLibre is online (a TileJSON URL or a {z}/{x}/{y} template, as UrlTileSource),
//   otherwise the offline map file (a PMTiles archive). Re-opened live when Settings changes either. A remote PMTiles
//   URL isn't readable yet, so then the offline file is drawn and the status says so.
// • What NativeMaps draws of Anvil so far is MapEngineViewModel.Layers (the Dev page's coverage list) — tick a layer
//   there in the same change that ports it. Overlays are appended to the basemap theme by ComposeNativeStyle, one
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
//   MapService.Scope (MapScopeMirror), whose site and reach the page's radar-scope.js reports (scopeReach).
//   MainWindow.NativeMapModelField.cs draws ForeCast's model field (a NativeMaps image layer) from MapService.ModelField.
// • RADAR (engine V2, docs/radar-engine-v2-plan.md): MainWindow.NativeMapRadar.cs decodes the loop's cached tilt files in
//   C# (RadarSweepReader, RadarSweepImage, RadarRamps) and draws the shown frame, following MapService.Radar (MapRadarMirror).
//   While the native map shows, V2 is the ONLY radar engine (docs/radar-cutover-plan.md phase 5): the page's loop is
//   emptied and V2 makes the reports V1 runs on (MainWindow.NativeMapRadarReports.cs, MainWindow.NativeMapStormMotion.cs);
//   switching back hands the page the whole loop again (MapService.SetRadarOnPageAsync).
// • DOUBLE / QUAD PANES: the one native view is split by NativeMaps' Panes (NativeMapHost binds Radar.PaneLayout), every
//   pane drawn from the same camera and tiles; per-pane differences are hidden layers (the model field's compare panes).
//
// BACK OUT = delete this file, MainWindow.NativeMapAlerts.cs, MainWindow.NativeMapDiscussions.cs, MainWindow.NativeMapStates.cs,
// MainWindow.NativeMapStormReports.cs, MainWindow.NativeMapDamageSurveys.cs, MainWindow.NativeMapTropical.cs,
// MainWindow.NativeMapStormCells.cs, MainWindow.NativeMapMarkers.cs, MainWindow.NativeMapOutlook.cs,
// MainWindow.NativeMapCounties.cs, MainWindow.NativeMapScope.cs, MapMarkersMirror.cs, MapOutlookMirror.cs,
// MapScopeMirror.cs, SpcOutlookMap.cs, RadarScope.cs, NativeScopeOverlay.cs, radar-scope.js's postReach,
// MainWindow.NativeMapModelField.cs, MapModelFieldMirror.cs, ModelFieldMap.cs, MainWindow.NativeMapRadar.cs,
// MainWindow.NativeMapRadarReports.cs, MainWindow.NativeMapStormMotion.cs, MainWindow.NativeMapRadarDiagnostics.cs,
// MapRadarMirror.cs, Models/RadarV2/, MainWindow.NativeMapInspect.cs, NativeInspectOverlay.cs,
// MainWindow.NativeMapClicks.cs, NativeMapHost.xaml(.cs), MapEngineViewModel.cs, MapCameraState.cs and every block tagged NATIVE-MAP (bolt-on) in
// MainWindow.xaml(.cs), MapViewModel.cs, IMapService.cs, MapService.cs (with RadarOnPage), WebMessageRouter.cs (with
// RadarFromPage), map.js and DevSettingsTab.xaml.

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
		// camera it last showed (handed back to the WebView map).
		private ITileSource? _nativeSource;
		private int _nativeSourceVersion;
		private MapCameraState? _nativeCamera;
		private bool _nativeTileFailureReported;

		// The native view loaded before the WebView page could hand over its camera (launch on NativeMaps).
		private bool _nativeCameraPending;

		// The element the map shows in: the native host while the WebView is hidden, else the WebView. Both fill the same
		// grid cell, so a point means the same on either; menus anchor on it and focus goes to it.
		private UIElement MapSurface =>
			ViewModel.MapEngine.ShowsWebMap ? MainMapWebView : NativeMapHost;

		// Called once from the constructor, after InitializeComponent.
		private void InitNativeMap()
		{
			ViewModel.MapEngine.PropertyChanged += OnMapEnginePropertyChanged;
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

		// To NativeMaps: x:Load builds the view; this only reports whether it did. Back to MapLibre: put the WebView map
		// where the native one was looking. (x:Load drops the native view itself.)
		private void OnMapEnginePropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(MapEngineViewModel.IsNativeMaps)) return;
			if (ViewModel.MapEngine.IsNativeMaps)
			{
				_logger.LogInformation("Map engine: switching to NativeMaps");
				ViewModel.MapEngine.Status = "Starting NativeMaps...";
				// The x:Load binding runs in this same change notification, so by the next dispatcher turn the view is
				// either built or it never will be. If it isn't, say so instead of leaving the old status up.
				DispatcherQueue.TryEnqueue(() =>
				{
					if (!ViewModel.MapEngine.IsNativeMaps) return;
					if (NativeMapHost.View is not { } view)
					{
						_logger.LogWarning("Map engine: x:Load did not create NativeMapView");
						ViewModel.MapEngine.Status = "NativeMaps view was not created (x:Load did not build it). See the log.";
					}
					else
					{
						_logger.LogInformation("Map engine: NativeMapView created, loaded={Loaded}", view.IsLoaded);
					}
				});
				return;
			}
			if (_nativeCamera is { } camera) _ = _mapService.JumpToAsync(camera);
			ViewModel.MapEngine.Status = "MapLibre is drawing the map.";
			_logger.LogInformation("Map engine: MapLibre");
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

				// Start where the WebView map is looking (its primary pane). At launch (a Debug build starts on NativeMaps)
				// the page isn't ready yet and has no camera: OnMapReadyForNativeMapAsync takes it once the page is up.
				_nativeCamera = await _mapService.GetCameraAsync();
				_logger.LogInformation("Map engine: camera from MapLibre {Camera}", _nativeCamera);
				_nativeCameraPending = _nativeCamera is null;
				if (_nativeCamera is { } camera)
					ApplyNativeCamera(view, camera);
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

		// The WebView page just reported ready. A native view that loaded before it (at launch) still has no camera: take the
		// page's starting view now. (Not skipped when the native camera has moved since: the view raises CameraChanged on
		// its first draw too, so that can't tell a user's pan from start-up, and map-ready comes within moments of launch.)
		private async Task OnMapReadyForNativeMapAsync()
		{
			if (!_nativeCameraPending || NativeMapHost.View is not { } view) return;
			try
			{
				if (await _mapService.GetCameraAsync() is not { } camera) return;
				_nativeCameraPending = false;
				ApplyNativeCamera(view, camera);
				FrameNativeRestoredState(view);
				_logger.LogInformation("Map engine: camera from MapLibre once ready {Camera}", camera);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Map engine: could not take MapLibre's camera at map-ready");
			}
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
		// gets Data Viz Black, Anvil's default look.
		private static NativeMapStyle NativeStyleFor(MapStyle? style) => style?.Id switch
		{
			"regular" => ProtomapsTheme.Light,
			"dark" => ProtomapsTheme.Dark,
			"dataVizlight" => ProtomapsTheme.DataVizLight,
			"dataVizGrayscale" => ProtomapsTheme.Grayscale,
			_ => ProtomapsTheme.DataVizBlack,
		};
	}
}
