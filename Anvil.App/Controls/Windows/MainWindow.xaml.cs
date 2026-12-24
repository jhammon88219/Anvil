using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Extensions.Logging;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Anvil.Dialogs;
using System;
using Anvil.Diagnostics;
using Anvil.Windowing;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow : Window
	{
		public MapViewModel ViewModel { get; }

		/// <summary>DEV-ONLY site-sweep engine. Non-null only in Debug builds (see the ctor). Handed to the
		/// Settings window, whose Dev tab exists only in Debug.</summary>
		public SiteSweepViewModel? SweepVm { get; }

		/// <summary>DEV-ONLY load-time seeding run. Non-null only in Debug builds; handed to the Dev tab.</summary>
		public LoadTimeSeedingViewModel? SeedVm { get; }

		// ===== TOP MENU BAR: what is greyed =====
		// Greyed while the PastCast loading screen is up (Radar.AreControlsLocked).
		public bool Free(bool locked) => !locked;
		public bool FreeAnd(bool can, bool locked) => can && !locked;
		// View, Ghost rows: the ticks only matter while NowCast and ForeCast both run (ghost rows show only then).
		public bool BothCasts(bool now, bool fore) => now && fore;

		// -- SITE MENU -- the menu a map site key's chevron opens. Its items are DECLARED in MainWindow.xaml
		// (SiteMenu); RadarSiteMenu describes one open (labels, icons, enabled) and does what the items do.
		private readonly RadarSiteMenu _siteMenu;
		private RadarSiteMenuState? _siteMenuState; // the site the open menu is about

		// The point is in the native map host's DIPs, so it needs no conversion. Shown at MapSurface (the native host).
		private void OnRadarSiteMenuRequested(string id, double x, double y)
		{
			var state = _siteMenu.Describe(id);
			if (state is null)
			{
				return; // an unknown id does nothing
			}

			_siteMenuState = state;
			SiteMenuHeader.Text = state.Title;
			SiteMenuHeader.KeyboardAcceleratorTextOverride = state.Status;
			SiteMenuLoad.Text = state.LoadText;
			SiteMenuLoadIcon.Symbol = state.LoadSymbol;
			SiteMenuLoad.IsEnabled = state.CanLoad;
			SiteMenuLoad.KeyboardAcceleratorTextOverride = state.LoadReason;
			SiteMenuHome.Text = state.HomeText;
			SiteMenuFavorite.Text = state.FavoriteText;
			SiteMenuFavoriteIcon.Symbol = state.FavoriteSymbol;
			SiteMenu.ShowAt(MapSurface, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions
			{
				Position = new global::Windows.Foundation.Point(x, y),
				Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft,
			});
		}

		private void OnSiteMenuLoad(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.Load(s.Row);
		}

		private void OnSiteMenuAtlas(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.OpenInAtlas(s.Row);
		}

		private void OnSiteMenuHome(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.ToggleHome(s.Row);
		}

		private void OnSiteMenuFavorite(object sender, RoutedEventArgs e)
		{
			if (_siteMenuState is { } s) _siteMenu.ToggleFavorite(s.Row);
		}

		// ===== TOP MENU BAR (2026-11-01) =====
		// Its height moves the temporal panes' top, the top row of pane headers (they sit under it) and the caption band
		// (the bar IS the caption now).
		private void OnTopChromeSizeChanged(object sender, SizeChangedEventArgs e)
		{
			KeepHiddenTopBarHidden(); // FULL-SCREEN (bolt-on)
			ApplyPaneLayerMargin();
			PlacePaneHeaders();
			UpdateCaptionBand();
			UpdateNotchInputRegions();
		}

		// View menu -> the pane items (ToggleMenuFlyoutItem IsChecked is ONE-WAY to the VM's "open" tick; the item has
		// already flipped itself by Click, so it is re-asserted from the VM's answer).
		private void OnViewPastPaneClick(object sender, RoutedEventArgs e) => TogglePaneFromMenu(TemporalMode.Past, ViewPastPaneItem);
		private void OnViewNowPaneClick(object sender, RoutedEventArgs e) => TogglePaneFromMenu(TemporalMode.Now, ViewNowPaneItem);
		private void OnViewForePaneClick(object sender, RoutedEventArgs e) => TogglePaneFromMenu(TemporalMode.Fore, ViewForePaneItem);

		private async void OnViewResetLayoutClick(object sender, RoutedEventArgs e)
		{
			if (await Dialogs.ConfirmResetDialog.ConfirmAsync(TopChrome, $"Reset the {ViewModel.TemporalLayoutName} layout?",
				"Every section docks again at its normal size, and the panes show in full. Your layers and your other layouts stay as they are."))
			{
				ViewModel.ResetTemporalLayout();
			}
		}

		private void TogglePaneFromMenu(TemporalMode mode, ToggleMenuFlyoutItem item)
		{
			ViewModel.TogglePane(mode);
			item.IsChecked = mode switch
			{
				TemporalMode.Past => ViewModel.IsPastPaneOpen,
				TemporalMode.Now => ViewModel.IsNowPaneOpen,
				_ => ViewModel.IsForePaneOpen,
			};
		}

		// Temporal Mode menu (Composites/TemporalModeMenu): every click there closes the flyout, like a menu.
		private void OnTemporalModeMenuActed(object? sender, EventArgs e) => TemporalModeFlyout.Hide();

		// View's pane items: the shortcut while enabled; while disabled, what to do first (a disabled item shows no
		// tooltip in WinUI, so the hint sits in the shortcut column where it is always visible).
		public string PastPaneAccel(bool canPick) => canPick ? "Ctrl+1" : "Turn on PastCast first";
		public string NowPaneAccel(bool canPick) => canPick ? "Ctrl+2" : "Turn on NowCast first";
		public string ForePaneAccel(bool canPick) => canPick ? "Ctrl+3" : "Turn on ForeCast first";

		// The menu bar's Atlas and Settings items: each closes its window if open, else opens it (Atlas on Radar sites).
		// -- ATLAS + SETTINGS MENUS: one item per page, Tag = the page index (MainWindow.xaml) --
		/// <summary>An item's tick: the window is open AND on this page.</summary>
		public bool IsWindowPage(bool isOpen, int selected, int page) => isOpen && selected == page;

		/// <summary>The Settings menu's Dev item + its rule: Debug builds only (the page doesn't exist in Release).</summary>
#if DEBUG
		public Visibility DevOnly => Visibility.Visible;
#else
		public Visibility DevOnly => Visibility.Collapsed;
#endif

		private void OnAtlasPageClick(object sender, RoutedEventArgs e)
		{
			if (sender is not ToggleMenuFlyoutItem item || !int.TryParse(item.Tag as string, out var page)) return;
			ViewModel.AtlasTabIndex = page;
			ViewModel.IsAtlasOpen = true;
			item.IsChecked = true; // RE-ASSERT: the page already showing changes no property (see the XAML)
		}

		private void OnSettingsPageClick(object sender, RoutedEventArgs e)
		{
			if (sender is not ToggleMenuFlyoutItem item || !int.TryParse(item.Tag as string, out var page)) return;
			ViewModel.OpenSettings((SettingsTab)page);
			item.IsChecked = true; // RE-ASSERT: the page already showing changes no property (see the XAML)
		}

		// A temporal pane's body drew for the first time: the LAUNCH WINDOWS show the next restored pane on it.
		private void OnTemporalPaneShown(object? sender, EventArgs e)
		{
			ViewModel.OnTemporalPaneShown();
			if (sender is Controls.TemporalPanes.TemporalPane pane)
			{
				LaunchTiming.LogMoment(_logger, $"pane temporal.{pane.Mode} drawn");
			}
		}

		// Opens the site-sweep results pop-up (Save / Close). Raised by the dev window on run completion
		// or its Report button. async void: an escaped exception would end the app, so it is logged instead.
		private async void OnSweepReportRequested(object? sender, SweepReport report)
		{
			try
			{
				var dialog = new SweepReportDialog(report, WinRT.Interop.WindowNative.GetWindowHandle(this))
				{
					XamlRoot = Content.XamlRoot,
				};
				await dialog.ShowAsync();
			}
			catch (Exception ex)
			{
				CrashLog.Write("Site sweep: the report dialog failed", ex);
			}
		}

		// The map service: the mirrors the native map draws from (markers, outlooks, scope, model field, radar).
		private readonly IMapService _mapService;

		// The data layers whose on-disk caches the native map's layers read their files from (the native map's
		// layer code turns a cache URL into a path under the service's CacheDirectory).
		private readonly ISpcOutlookService _spcOutlookService;
		private readonly ISpcWatchService _spcWatchService;
		private readonly IWarningService _warningService;
		private readonly IStormReportService _stormReportService;
		private readonly IDamageSurveyService _damageSurveyService;
		private readonly IPastAlertService _pastAlertService;
		private readonly IMesoDiscussionService _discussionService;
		private readonly ITropicalService _tropicalService;
		private readonly IHrrrService _hrrrService;

		// Level II radar data layer (fetch + cache of .V06 volumes); radar engine V2 reads its volumes from the cache.
		private readonly ILevel2RadarService _radarService;

		// App settings (the offline basemap folder and file the native map opens, ...).
		private readonly ISettingsService _settingsService;

		// Hosts each app-wide panel in its own OS window (multi-monitor). MainWindow registers each window
		// with it after construction (below).
		private readonly WindowManager _windows;

		// DragDock's floating windows (the warning cards when floated). Not a WindowManager panel: no taskbar button,
		// and its open state is the part's dock state, not a flag on the view model.
		private readonly DragDock.WinUI.DockFloatingWindows _dockWindows = new();

		/// <summary>Serilog-backed log for this window (launch timing, pane draws, the native map's reports).</summary>
		private readonly ILogger<MainWindow> _logger;

		public MainWindow(
			MapViewModel viewModel,
			MapService mapService,
			ISpcOutlookService spcOutlookService,
			ISpcWatchService spcWatchService,
			IWarningService warningService,
			IStormReportService stormReportService,
			IDamageSurveyService damageSurveyService,
			IPastAlertService pastAlertService,
			IMesoDiscussionService discussionService,
			ITropicalService tropicalService,
			IHrrrService hrrrService,
			ILevel2RadarService radarService,
			ISettingsService settingsService,
			WindowManager windows,
			ILogger<MainWindow> logger,
			ISavedEventLibrary savedEventLibrary,
			RadarSiteMenu siteMenu)
		{
			// The DI container (App.ConfigureServices) built the whole graph and injected it here; this
			// window wires only the view-coupled bits the container can't.
			// Important: ViewModel must be assigned BEFORE InitializeComponent - Maximize() below can make x:Bind
			// evaluate synchronously, and a null ViewModel then silently breaks every binding.
			ViewModel = viewModel;
			_mapService = mapService;
			_spcOutlookService = spcOutlookService;
			_spcWatchService = spcWatchService;
			_warningService = warningService;
			_stormReportService = stormReportService;
			_damageSurveyService = damageSurveyService;
			_pastAlertService = pastAlertService;
			_discussionService = discussionService;
			_tropicalService = tropicalService;
			_hrrrService = hrrrService;
			_radarService = radarService;
			_settingsService = settingsService;
			_windows = windows;
			_logger = logger;

			// Start the dedicated radar diagnostics for this run: a per-launch JSONL event stream +
			// a derived markdown report under a package-local Diagnostics/ folder (kept ~6 months under a
			// size cap; see RadarDiagnostics). This is the primary tool for chasing intermittent radar issues.
			// RadarLevel2\Diagnostics - BESIDE the volume cache (RadarLevel2\Volumes = CacheDirectory), not inside it.
			Services.RadarDiagnostics.Init(Services.Level2RadarService.DiagnosticsDirectory);
			Services.FirstPaintTrace.Start(); // which build this run is, and where a first picture's wait goes (log only)

#if DEBUG
			// DEV-ONLY automated site sweep. Constructed only in Debug; the Dev Tools window, which is the only thing
			// that reaches it, is registered only in Debug (MainWindow.DevTools.cs). (The engine TYPE lives
			// in Anvil.Core and ships with it, but is never constructed here in Release.)
			SweepVm = new SiteSweepViewModel(ViewModel.Radar);

			// DEV-ONLY load-time seeding run: every built-in event x window x cold/warm into the (Debug-only) load-time log.
			SeedVm = new LoadTimeSeedingViewModel(ViewModel.Radar, savedEventLibrary, _radarService, _mapService, ViewModel.LoadTimes);
#endif

			// A map site key's chevron -> its WinUI menu (SiteMenu, declared in MainWindow.xaml), under the key.
			_siteMenu = siteMenu;

			ExtendsContentIntoTitleBar = true;
			InitializeComponent();

			// The theme's BASE palette, applied to the whole XAML tree. This one line is what makes WinUI's
			// several hundred system brushes (text ranks, card strokes, focus rects, every stock control)
			// resolve to the same light/dark ground the theme's own surfaces in Controls/Styles.xaml are
			// authored against. Set straight after InitializeComponent, before the first render, so nothing
			// paints on the other palette first. A panel window that is ALREADY open needs the change pushed
			// to it (ApplyAppTheme); one opened later copies this window's ActualTheme itself.
			// The theme applied is the DRAWN one: with Theme on System it follows Windows, so Windows' light or dark is
			// read first, and every later change flips it live (MainWindow.Theme.cs).
			StartFollowingWindowsTheme();
			ApplyAppTheme();

			// The identity can change at runtime, and the WinUI half of it lives out here: Core raises the
			// property, the view turns it into a palette. (The map half is pushed by the view model itself,
			// as one ApplyThemeAsync command.)
			ViewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapViewModel.SelectedTheme)) ApplyAppTheme();
			};

			// The strip, the tools tab and the pane headers follow every change that moves them
			// (MainWindow.Layout.cs).
			InitLayoutHooks();

			// The caption band and its passthrough holes; the system caption buttons hidden (MainWindow.Caption.cs).
			InitCaption();

			// FULL-SCREEN (bolt-on): F11 / Esc / the map's forwarded keys / the probe timer (MainWindow.FullScreen.cs).
			InitFullScreen();

			// 1 to 7 and Up / Down: product and tilt on the pane last clicked (MainWindow.PaneKeys.cs).
			InitPaneKeys();
			// Space and Left / Right: the loop's play / stop and frame steps (MainWindow.LoopKeys.cs).
			InitLoopKeys();

			// The native map's start-up: its style, data layers and events (MainWindow.NativeMap.cs).
			InitNativeMap();

			RegisterPanelWindows();
			InitThemeTuner(); // Debug only: the Dev menu's Theme Tuner (MainWindow.ThemeTuner.cs)
			InitMapTuner(); // Debug only: the Dev menu's Map Tuner (MainWindow.MapTuner.cs)
			InitDevTools(); // Debug only: the Dev menu's Dev Tools (MainWindow.DevTools.cs)
			InitLaunchTiming();

			// Start maximized.
			(AppWindow.Presenter as OverlappedPresenter)?.Maximize();

			// After Maximize, so the caption key starts from the maximized state (MainWindow.Caption.cs).
			FollowPresenterState();

			StartBackgroundRefresh();

			Closed += OnMainWindowClosed;

			LaunchTiming.Mark("main window");
		}

		// App-wide windows: every panel that isn't the radar console or a temporal pane lives in its own native OS
		// window (multi-monitor). The manager watches the coordinator VM's open flags and opens/closes a window
		// to match; content is a fresh section instance bound to this same VM, rendered headerless (the
		// window caption is the chrome). Each flag is INDEPENDENT - any combination may be open at once.
		// The time strip is deliberately NOT here.
		// Important: The panels' usable band ends at the WINDOW BOTTOM: nothing opaque sits across the window's foot.
		private void RegisterPanelWindows()
		{
			_windows.Initialize(this, ViewModel,
				availableBottom: () => ((FrameworkElement)Content).ActualHeight,
				monitorMode: () => ViewModel.MonitorMode);
			ViewModel.WindowPositionsReset += (_, _) => _windows.PlaceAllAtDefault();
			_windows.WindowShown += (_, id) => LaunchTiming.LogMoment(_logger, $"window {id} drawn");
			// DragDock: parts floated out of their pane (the warning cards) get owned windows with no taskbar entry; a part
			// left floating last session opens again once this window shows.
			// DOCK TRACE (bolt-on, 2026-12-21): each docking step on disk before the next runs, for the crash in Window.Close.
			// dock-trace.txt beside the logs. KEPT across launches: the crash comes and goes, and a relaunch must not wipe it.
			var dockTracePath = System.IO.Path.Combine(StorageService.LogsDirectory, "dock-trace.txt");
			DragDock.WinUI.DockTrace.Sink = line =>
			{
				try { System.IO.File.AppendAllText(dockTracePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}"); }
				catch (System.IO.IOException) { } // a lost trace line is not worth a crash
			};
			DragDock.WinUI.DockTrace.Sink($"Anvil started, debugger attached={System.Diagnostics.Debugger.IsAttached}");
			_dockWindows.Attach(this, ViewModel.DockLayout);
			// ONE settings window with a tab strip (every settings page; the dev tools have their own window, Dev menu).
			// Important: Every panel's DEFAULT size and spot come from its anchor (WindowManager's PLACEMENT block); once
			// the user moves it, it reopens where they left it. Nothing sizes to its content.
			_windows.Register(
				id: "settings",
				isOpen: () => ViewModel.IsSettingsWindowOpen,
				close: () => ViewModel.IsSettingsWindowOpen = false,
				buildContent: () => new Controls.Windows.SettingsWindow { ViewModel = ViewModel },
				title: "Settings", anchor: WindowAnchor.Center,
				customChrome: true);
			_windows.Register(
				id: "sites",
				isOpen: () => ViewModel.IsAtlasOpen,
				close: () => ViewModel.IsAtlasOpen = false,
				buildContent: () => new Controls.Windows.AtlasWindow { ViewModel = ViewModel },
				title: "Anvil Atlas", anchor: WindowAnchor.Center,
				customChrome: true);
			// SPC's forecast discussion, opened from either outlook section's "Discussion." button (one window:
			// Past excludes Fore, so it reads whichever outlook mode runs). Center, like Settings and the Atlas.
			_windows.Register(
				id: "outlookDiscussion",
				isOpen: () => ViewModel.IsOutlookDiscussionOpen,
				close: () => ViewModel.IsOutlookDiscussionOpen = false,
				buildContent: () => new Controls.Windows.OutlookDiscussionWindow { ViewModel = ViewModel },
				title: "Outlook Discussion", anchor: WindowAnchor.Center,
				customChrome: true);
			// SPC MDs + WPC MPDs to read, opened from the Now/Past "Mesoscale discussions" section or a click on a
			// discussion's area on the map (Discussions.ReaderRequested). Center, like the Outlook Discussion.
			_windows.Register(
				id: "mesoDiscussion",
				isOpen: () => ViewModel.IsMesoDiscussionOpen,
				close: () => ViewModel.IsMesoDiscussionOpen = false,
				buildContent: () => new Controls.Windows.MesoDiscussionWindow { ViewModel = ViewModel },
				title: "Mesoscale Discussions", anchor: WindowAnchor.Center,
				customChrome: true);
		}

		// LAUNCH TIMING: each temporal pane's first draw, and the home radar's first frame, once (later frames are
		// ordinary use). The three temporal panes are overlays declared in MainWindow.xaml's TEMPORAL PANES block,
		// shown by their pane flags, not windows.
		private void InitLaunchTiming()
		{
			EventHandler? onFirstFrame = null;
			onFirstFrame = (_, _) =>
			{
				ViewModel.Radar.FirstFrameShown -= onFirstFrame;
				LaunchTiming.LogMoment(_logger, "home radar first frame");
			};
			ViewModel.Radar.FirstFrameShown += onFirstFrame;
			TemporalPanePastCast.Shown += OnTemporalPaneShown;
			TemporalPaneNowCast.Shown += OnTemporalPaneShown;
			TemporalPaneForeCast.Shown += OnTemporalPaneShown;
		}

		// Start the SPC outlook + watch background refresh loops (each owned by its own subsystem VM):
		// the app stays usable offline from the existing cache while fresh data downloads, then
		// keeps refreshing on a timer so a long-running session doesn't sit on stale data.
		// The live-update source FIRST, so the feeds' first cycles can already find it connected (Settings -> Live Data).
		private void StartBackgroundRefresh()
		{
			ViewModel.LiveFeed.Start();
			ViewModel.Outlook.StartBackgroundRefresh();
			ViewModel.Watches.StartBackgroundRefresh();
			ViewModel.Warnings.StartBackgroundRefresh();
			ViewModel.StormReports.StartBackgroundRefresh();
			ViewModel.StormCells.StartBackgroundRefresh();
			ViewModel.Discussions.StartBackgroundRefresh();
			ViewModel.Tropical.StartBackgroundRefresh();
			ViewModel.ShortRange.StartBackgroundRefresh();
		}

		// Write a final flush + report on close so the run's last events aren't lost between
		// the ~2 s background flushes. Also latch _isClosed and drop the layout hook FIRST - the
		// teardown still runs layout passes, and the notch-region work touches the native window
		// (see _isClosed).
		private void OnMainWindowClosed(object sender, WindowEventArgs args)
		{
			_isClosed = true;
			PaneNotchLayer.LayoutUpdated -= OnPaneNotchLayerLayoutUpdated;

			// Stop every app-lifetime background loop BEFORE the flush. They resume on this window's
			// DispatcherQueue and end in property notifications / map pushes, so one still ticking after
			// this point is notifying a XAML tree that is being destroyed. See MapViewModel.Shutdown.
			ViewModel.Shutdown();

			Services.RadarDiagnostics.FlushAll();
		}

		// The WinUI half of a theme change: the palette every system brush resolves against, pushed to this
		// window's tree and to any panel window already open. (The map's own colours come from the NativeMaps
		// theme the view model hands the native view.)
		private void ApplyAppTheme()
		{
			var theme = ViewModel.SelectedTheme;

			if (Content is FrameworkElement themeRoot)
			{
				themeRoot.RequestedTheme = theme.Base == ThemeBase.Dark ? ElementTheme.Dark : ElementTheme.Light;
			}

			// Important: A panel window is its own top-level XAML tree and takes its palette once, when it opens -
			// nothing propagates a later change, so open ones have to be told.
			_windows.ApplyOwnerTheme();
			_dockWindows.ApplyOwnerTheme();
			OnThemeTunerThemeChanged(); // Debug only: re-apply the other theme's tuner edits (MainWindow.ThemeTuner.cs)
		}
	}
}
