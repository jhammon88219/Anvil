// ===== THE MAP: NativeMaps =====
//
// This file is the window's glue for the map. The map's own parts live in the Map folder:
//
//   Map/MapBasemap.cs        the theme and the tile source (offline file or online tiles)
//   Map/MapOverlayStack.cs   every overlay in draw order: builds the map's style and answers its clicks
//   Map/MapOverlay.cs        what one overlay is
//
//   Map/MapMarkers.cs        the reticle and search pin (XAML in NativeMapHost), fed by MapService.Markers
//   Map/MapOverlays/         one class per overlay family (MapOverlayRadar is split over five files)
//
// - NativeMapHost (Controls/Composites) is the map in MainWindow.xaml; all the chrome declared after it (headers, tools
//   tab, strip, panes) sits on top. Menus anchor on, and focus goes to, MapSurface (the host).
// - STARTUP: the view's first load starts the camera on the main region (CONUS), opens the basemap, starts every overlay
//   (bottom to top), then runs the view models' map-ready fan-out once (MapViewModel.OnMapsReadyAsync).
// - STYLE: any overlay's change, a new basemap style or a theme change rebuilds the map's whole style (RefreshNativeStyle).
// - RADAR (engine V2, docs/radar-engine-v2-plan.md): MapOverlayRadar decodes the loop's cached tilt files in C# and draws
//   the shown frame, following MapService.Radar (MapRadarMirror). The loop itself is fenced C# (RadarViewModel,
//   RadarLoopEngine).
// - DOUBLE AND QUAD PANES: the one native view is split by NativeMaps' Panes (NativeMapHost binds Radar.PaneLayout), every
//   pane drawn from the same camera and tiles; per-pane differences are hidden layers (MapOverlayRadar.ApplyPaneLayers).

using System;
using System.Threading;
using Anvil.Map;
using Anvil.Map.MapOverlays;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Anvil.Diagnostics;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Controls.Windows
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

		// Where the first load starts when no main region is set: the middle of CONUS.
		private const double FallbackLongitude = -95.5;
		private const double FallbackLatitude = 37.0;
		private const double FallbackZoom = 4;

		// One file read at a time for the overlays that read the services' JSON files (alerts, discussions, damage
		// surveys, tropical), so a burst of them never floods the disk.
		private readonly SemaphoreSlim _mapFileRead = new(1, 1);

		// Made in InitNativeMap, from the constructor, so never null after it.
		private MapBasemap _basemap = null!;
		private MapOverlayStack _overlays = null!;
		private MapOverlayStates _overlayStates = null!;

		// Null only when the map service has no marker mirror (then there are no keys, reticle or pin).
		private MapMarkers? _markers;

		// The view models' map-ready fan-out has run (once per run, on the native view's first load).
		private bool _mapReadyFired;

		// The element the map shows in; menus anchor on it and focus goes to it.
		private UIElement MapSurface => NativeMapHost;

		// Called once from the constructor, after InitializeComponent.
		private void InitNativeMap()
		{
			_basemap = new MapBasemap(ViewModel, _settingsService, NativeMapHost, _logger, DispatcherQueue);
			var mirror = (_mapService as MapService)?.Markers;
			if (mirror is not null)
				_markers = new MapMarkers(mirror, ViewModel.Markers, _mapService, NativeMapHost, DispatcherQueue);
			var siteKeys = new MapOverlaySiteKeys(mirror, ViewModel, NativeMapHost, _settingsService, OnRadarSiteMenuRequested, _logger, DispatcherQueue);
			_overlayStates = new MapOverlayStates(ViewModel, siteKeys, mirror, NativeMapHost, _logger);
			_overlays = new MapOverlayStack(NativeMapHost, ViewModel, _logger, BuildNativeOverlays(siteKeys));
			_overlays.Changed += (_, _) => RefreshNativeStyle();
			ViewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapViewModel.SelectedStyle)) RefreshNativeStyle();
			};
			// Several overlays take their ink from the theme (the outlook's, the county names').
			NativeMapHost.ActualThemeChanged += (_, _) => RefreshNativeStyle();
		}

		// Every overlay, bottom to top (MapOverlayStack's header has the order and why).
		private MapOverlay[] BuildNativeOverlays(MapOverlaySiteKeys siteKeys)
		{
			var mapService = _mapService as MapService;
			var modelField = new MapOverlayModelField(mapService?.ModelField, _hrrrService, NativeMapHost, _logger, DispatcherQueue);
			return
			[
				// Inside the basemap, under its boundaries: the model field's image, then the radar just over it.
				modelField,
				new MapOverlayRadar(mapService?.Radar, mapService?.Scope, modelField, ViewModel, _radarService, NativeMapHost,
					_logger, DispatcherQueue),
				// After the basemap.
				new MapOverlayTropical(ViewModel.Tropical, _tropicalService, NativeMapHost, _mapFileRead, _logger),
				new MapOverlayOutlook(mapService?.Outlook, _spcOutlookService, NativeMapHost, _logger, DispatcherQueue),
				new MapOverlayDiscussions(ViewModel, _discussionService, NativeMapHost, _mapFileRead, _logger),
				new MapOverlayAlerts(ViewModel, _spcWatchService, _warningService, _pastAlertService, NativeMapHost, _mapFileRead, _logger),
				new MapOverlayDamageSurveys(ViewModel, _damageSurveyService, _settingsService, NativeMapHost, _mapFileRead, _logger),
				new MapOverlayStormCells(ViewModel, NativeMapHost, _logger, DispatcherQueue),
				new MapOverlayScope(mapService?.Scope, ViewModel, NativeMapHost, DispatcherQueue),
				new MapOverlayCounties(ViewModel, NativeMapHost, _logger),
				_overlayStates,
				new MapOverlayStormReports(ViewModel, _stormReportService, NativeMapHost, _logger),
				siteKeys,
			];
		}

		// The map's whole style: the basemap theme with every overlay in its place. In Debug, the Map Tuner's layer edits
		// go on last (its palette edits are already in the theme, through MapBasemap.PaletteTuning).
		private NativeMapStyle ComposeNativeStyle()
		{
			var style = _overlays.ComposeStyle(_basemap.Theme());
#if DEBUG
			if (_mapTuner is { } tuner) style = tuner.TuneLayers(style, _overlays.LayerOwners);
#endif
			return style;
		}

		// Re-composes the style onto the view, if it is loaded yet (its first load composes it anyway).
		private void RefreshNativeStyle()
		{
			if (NativeMapHost.View is { } view) view.MapStyle = ComposeNativeStyle();
		}

		private async void OnNativeMapViewLoaded(object sender, RoutedEventArgs e)
		{
			var view = (NativeMapView)sender;
			_logger.LogInformation("Map engine: NativeMapView loaded, {Width}x{Height}", view.ActualWidth, view.ActualHeight);
			// Every step is logged and any failure lands on the Dev page: an async void handler otherwise fails silently.
			try
			{
#if DEBUG
				MapZoomTrace.Start(); // zoom trace (temporary, docs/bugs.md U18)
#endif
				view.MapStyle = ComposeNativeStyle();
				view.Rendered += OnNativeMapDrawn;
				view.Camera.WorldFill = NativeWorldFill;
				view.Camera.WorldKeep = NativeWorldKeep;
				view.Camera.KeepsWorldInView = NativeKeepsWorldInView;

				// First load: start on the main region (CONUS). A later load (the view rebuilt) keeps the camera it had.
				if (_nativeCamera is null)
				{
					var main = ViewModel.MainRegion;
					_nativeCamera = new MapCameraState(main?.Longitude ?? FallbackLongitude, main?.Latitude ?? FallbackLatitude,
						main?.Zoom ?? FallbackZoom, 0, 0);
				}
				ApplyNativeCamera(view, _nativeCamera);
				view.CameraChanged += OnNativeCameraChanged;
				view.MapClicked += OnMapClickedForPaneKeys; // before the overlays, so a card a click opens keeps the focus

				await _basemap.StartAsync(view);
				// Every overlay (bottom to top) and the click handler.
				await _overlays.StartAsync(view);
				_logger.LogInformation("Map engine: NativeMaps ready. {Status}", ViewModel.MapEngine.Status);

				// MAP READY, once per run: the view models' map-ready fan-out (overlays, the home radar, a restored state).
				if (!_mapReadyFired)
				{
					_mapReadyFired = true;
					LaunchTiming.Mark("map view");
					// UI-thread heartbeat (perf.ui): is input to the map delayed on THIS thread? Grep perf.ui. All run long in
					// Debug; in Release only the launch, so a Release first paint can be compared with a Debug one.
#if DEBUG
					UiThreadProbe.Start();
#else
					UiThreadProbe.Start(stopAfter: TimeSpan.FromMinutes(3));
#endif
					_overlayStates.FrameRestoredState(view);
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
			view.MapClicked -= OnMapClickedForPaneKeys;
			view.Rendered -= OnNativeMapDrawn;
			_overlays.Stop(view);
			_basemap.Stop(view);
		}

		private void OnNativeCameraChanged(object? sender, EventArgs e)
		{
			if (sender is NativeMapView view)
				_nativeCamera = new MapCameraState(view.CenterLongitude, view.CenterLatitude, view.Zoom, view.Bearing, view.Pitch);
#if DEBUG
			_mapTuner?.OnZoomChanged(); // its faded rows follow the zoom
#endif
		}
	}
}
