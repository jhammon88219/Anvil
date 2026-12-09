// ===== THE MAP: NativeMaps (the WebView MapLibre page was archived with radar engine V1, 2026-12-04) =====
//
// This file is the window's glue for the map. The map's own parts live in the Map folder:
//
//   Map/MapBasemap.cs        the theme and the tile source (offline file or online tiles)
//   Map/MapOverlayStack.cs   every overlay in draw order: builds the map's style and answers its clicks
//   Map/MapOverlay.cs        what one overlay is
//
// MOVING OUT (2026-12-09): the overlay families still live in the MainWindow.NativeMap*.cs partial files and join the
// stack through MapOverlayBridge (BuildNativeOverlays below). They move into Map/MapOverlays one at a time.
//
// - NativeMapHost (Controls/Composites) is the map in MainWindow.xaml; all the chrome declared after it (headers, rail,
//   strip, panes) sits on top. Menus anchor on, and focus goes to, MapSurface (the host).
// - STARTUP: the view's first load starts the camera on the main region (CONUS), opens the basemap, starts every layer
//   below, then runs the view models' map-ready fan-out once (MapViewModel.OnMapsReadyAsync; the page's 'mapReady'
//   message used to fire it).
// - The families: MainWindow.NativeMapAlerts.cs (warnings and watches, NowCast and PastCast),
//   MainWindow.NativeMapDiscussions.cs (MDs and MPDs), MainWindow.NativeMapStates.cs (the CONUS or state mask, hover,
//   click-to-isolate, framing), MainWindow.NativeMapStormReports.cs (the report dots, with the map popup card NativeMapHost
//   shows), MainWindow.NativeMapDamageSurveys.cs, MainWindow.NativeMapTropical.cs and MainWindow.NativeMapStormCells.cs
//   (all with cards; cells with NativeMaps icons). MainWindow.NativeMapMarkers.cs has the radar-site keys, reticle and
//   search pin: XAML in NativeMapHost's map overlay, fed by MapService.Markers (MapMarkersMirror).
//   MainWindow.NativeMapOutlook.cs draws the SPC outlook (hatched with NativeMaps' FillHatch) from MapService.Outlook
//   (MapOutlookMirror), and MainWindow.NativeMapCounties.cs the county names. MainWindow.NativeMapScope.cs draws the range
//   rings and ruler from MapService.Scope (MapScopeMirror), whose site and reach radar engine V2 reports for the shown
//   frame. MainWindow.NativeMapModelField.cs draws ForeCast's model field (a NativeMaps image layer) from
//   MapService.ModelField.
// - RADAR (engine V2, docs/radar-engine-v2-plan.md): MainWindow.NativeMapRadar.cs decodes the loop's cached tilt files in
//   C# (RadarSweepReader, RadarSweepImage, RadarRamps) and draws the shown frame, following MapService.Radar (MapRadarMirror).
//   V2 is the only radar engine and makes the reports the loop runs on (MainWindow.NativeMapRadarReports.cs,
//   MainWindow.NativeMapStormMotion.cs). The loop itself is still V1's fenced C# (RadarViewModel, RadarLoopEngine).
// - DOUBLE AND QUAD PANES: the one native view is split by NativeMaps' Panes (NativeMapHost binds Radar.PaneLayout), every
//   pane drawn from the same camera and tiles; per-pane differences are hidden layers (the model field's compare panes).

using System;
using Anvil.Map;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// The camera the native view last showed (kept if the view is rebuilt).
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

		// Both made in InitNativeMap, from the constructor, so never null after it.
		private MapBasemap _basemap = null!;
		private MapOverlayStack _overlays = null!;

		// The view models' map-ready fan-out has run (once per run, on the native view's first load).
		private bool _mapReadyFired;

		// The element the map shows in; menus anchor on it and focus goes to it.
		private UIElement MapSurface => NativeMapHost;

		// Called once from the constructor, after InitializeComponent.
		private void InitNativeMap()
		{
			_basemap = new MapBasemap(ViewModel, _settingsService, NativeMapHost, _logger, DispatcherQueue);
			_overlays = new MapOverlayStack(NativeMapHost, _logger, BuildNativeOverlays());
			_overlays.Changed += (_, _) =>
			{
				if (NativeMapHost.View is { } view) view.MapStyle = ComposeNativeStyle();
			};
			ViewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapViewModel.SelectedStyle) && NativeMapHost.View is { } view)
					view.MapStyle = ComposeNativeStyle();
			};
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

		// Every overlay, bottom to top (MapOverlayStack's header has the order and why). TEMPORARY bridges to the families
		// still in the MainWindow.NativeMap*.cs files; each is replaced by its own class as it moves to Map/MapOverlays.
		private MapOverlay[] BuildNativeOverlays() =>
		[
			// Inside the basemap, under its boundaries: the model field's image, then the radar just over it.
			new MapOverlayBridge(_ => [NativeModelFieldLayer()], MapOverlayZone.UnderBoundaries),
			new MapOverlayBridge(_ => NativeRadarLayers(), MapOverlayZone.UnderBoundaries),
			// After the basemap.
			new MapOverlayBridge(_ => NativeTropicalLayers(),
				click: hits => NativeTropicalCard(hits) is { } tropical ? new MapOverlayClick(tropical) : null),
			new MapOverlayBridge(_ => NativeOutlookLayers()),
			new MapOverlayBridge(_ => NativeDiscussionLayers(),
				click: hits => SelectNativeDiscussion(hits) ? new MapOverlayClick(null) : null),
			new MapOverlayBridge(_ => NativeAlertLayers()),
			new MapOverlayBridge(_ => NativeDamageSurveyLayers(),
				click: hits => NativeDamageSurveyCard(hits) is { } survey ? new MapOverlayClick(survey) : null),
			new MapOverlayBridge(_ => NativeStormCellLayers(),
				click: hits => NativeStormCellCard(hits) is { } cell ? new MapOverlayClick(cell.Popup, cell.At) : null),
			new MapOverlayBridge(_ => NativeScopeLayers()),
			new MapOverlayBridge(_ => NativeCountyLayers()),
			new MapOverlayBridge(basemap => NativeStateLayers(basemap)),
			new MapOverlayBridge(_ => NativeStormReportLayers(),
				click: hits => NativeStormReportCard(hits) is { } report ? new MapOverlayClick(report.Popup, report.At) : null),
			new MapOverlayBridge(_ => NativeSiteKeyLayers(), clickBeforeQuery: TryNativeSiteKeyClick),
		];

		// The map's whole style: the basemap theme with every overlay in its place.
		private NativeMapStyle ComposeNativeStyle() => _overlays.ComposeStyle(_basemap.Theme());

		private async void OnNativeMapViewLoaded(object sender, RoutedEventArgs e)
		{
			var view = (NativeMapView)sender;
			_logger.LogInformation("Map engine: NativeMapView loaded, {Width}x{Height}", view.ActualWidth, view.ActualHeight);
			// Every step is logged and any failure lands on the Dev page: an async void handler otherwise fails silently.
			try
			{
				view.MapStyle = ComposeNativeStyle();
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

				await _basemap.StartAsync(view);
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
				_overlays.Start(view);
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
			_overlays.Stop(view);
			StopNativeInspect(view);
			StopNativeRadar();
			_basemap.Stop(view);
		}

		private void OnNativeCameraChanged(object? sender, EventArgs e)
		{
			if (sender is NativeMapView view)
				_nativeCamera = new MapCameraState(view.CenterLongitude, view.CenterLatitude, view.Zoom, view.Bearing, view.Pitch);
		}
	}
}
