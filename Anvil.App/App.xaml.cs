using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Serilog;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Anvil.Diagnostics;
using Anvil.Windowing;

namespace Anvil
{
	/// <summary>
	/// Provides application-specific behavior to supplement the default Application class. Owns the DI
	/// container (composition root) and app-wide logging: every service/provider/VM is registered here and
	/// the object graph is resolved at launch, replacing the hand-wired `new`s that used to live in
	/// MainWindow's constructor. Serilog + the three global exception hooks catch and log crashes.
	/// </summary>
	public partial class App : Application
	{
		private Window? _window;
		private readonly ILogger<App> _logger;

		/// <summary>The app-wide dependency-injection container. Built once at launch (see the ctor).</summary>
		public IServiceProvider Services { get; }

		/// <summary>
		/// Initializes the singleton application object.  This is the first line of authored code
		/// executed, and as such is the logical equivalent of main() or WinMain().
		/// </summary>
		public App()
		{
			LaunchTiming.Mark("app");
			InitializeComponent();

			// Logging BEFORE the container: AddSerilog(dispose:true) below bridges the static Log.Logger this
			// configures, so it must exist first.
			ConfigureLogging();
			// The crash log writes straight to disk, so a fail-fast can't lose its last entry (CrashLog says why).
			CrashLog.Start();
			Services = ConfigureServices();
			_logger = Services.GetRequiredService<ILogger<App>>();

			// Catch-all crash logging: the WinUI UI-thread handler (swallow so a stray UI exception doesn't
			// take the app down), the AppDomain handler (fatal - log only), and unobserved Task exceptions.
			UnhandledException += OnUnhandledException;
			AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
			TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
			// Flush the async file sink on a clean exit (best-effort; a hard kill may skip it).
			AppDomain.CurrentDomain.ProcessExit += (_, _) => Log.CloseAndFlush();

			Log.Information("Anvil started");
		}

		/// <summary>
		/// Invoked when the application is launched.
		/// </summary>
		protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
		{
			LaunchTiming.Mark("launched");

			// MAP SETUP first, on its own, while Anvil has no map (no offline file, no keyed online source) - every launch
			// until the user ticks "Stop showing this". Anvil opens when they ask (BasemapSetupHost); closing it quits.
			var setup = Services.GetRequiredService<BasemapSetupViewModel>();
			setup.DeletePendingFiles(); // map files the user deleted while Windows held them - before anything opens one
			if (setup.ShouldShowAtLaunch)
			{
				// Theme on System: Default, which is Windows' own light or dark. Else the fixed theme's base.
				var theme = Services.GetRequiredService<IThemeService>().SelectedChoice.Fixed;
				_logger.LogInformation("No usable map: showing map setup before launch");
				_window = BasemapSetupHost.Show(setup,
					theme is null ? ElementTheme.Default : theme.Base == ThemeBase.Dark ? ElementTheme.Dark : ElementTheme.Light, OpenMainWindow);
				return;
			}

			OpenMainWindow();
		}

		// Resolve the whole object graph HERE, on the UI thread: WinUiDispatcher (pulled in as part of
		// the MainWindow graph) captures the CURRENT thread's DispatcherQueue in its constructor, and
		// OnLaunched (and the map setup window's click) runs on the UI thread. Resolving MainWindow constructs everything synchronously.
		private void OpenMainWindow()
		{
			Services.GetRequiredService<BasemapSetupViewModel>().HandOverToAnvil();
			_window = Services.GetRequiredService<MainWindow>();
			_window.Activate();
		}

		// Serilog: async rolling file logs under %LocalAppData%\Anvil\Logs (10 MB/file) + the VS Output window. The
		// static Log.Logger is bridged into the container's ILogger<T> by AddSerilog. HOW LONG and HOW MUCH is kept is
		// Settings -> Storage -> Logs (AppSettings.LogsKeepDays / LogsMaxMb), applied by StorageService - not here.
		private static void ConfigureLogging()
		{
			var logDirectory = StorageService.LogsDirectory;
			Directory.CreateDirectory(logDirectory);
			var logPath = Path.Combine(logDirectory, "log-.txt");

			// {SourceContext} = the logging category (the ILogger<T>'s type, e.g. Anvil.ViewModels.
			// WatchesViewModel), so each line identifies its source without manual "[SPC]"/"[radar]" prefixes.
			const string template =
				"{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

			Log.Logger = new LoggerConfiguration()
				.MinimumLevel.Debug()
				.WriteTo.Debug(outputTemplate: template)
				.WriteTo.Async(a => a.File(
					path: logPath,
					outputTemplate: template,
					rollingInterval: RollingInterval.Day,
					// No file-count limit: Settings -> Storage's Keep for / Max size (StorageService) decide what goes -
					// a count would cut a longer Keep for short. 1000 is only a runaway backstop.
					// rollOnFileSizeLimit: past 10 MB a day continues in a new file instead of silently stopping.
					retainedFileCountLimit: 1000,
					fileSizeLimitBytes: 10 * 1024 * 1024,
					rollOnFileSizeLimit: true))
				.CreateLogger();
		}

		private IServiceProvider ConfigureServices()
		{
			var services = new ServiceCollection();

			// -- Logging (Serilog behind Microsoft.Extensions.Logging, so any service/VM can inject ILogger<T>). --
			services.AddLogging(builder => builder.AddSerilog(dispose: true));

			// -- Providers + data services (leaf singletons; each owns its own on-disk cache / config). --
			services.AddSingleton<IStyleProvider, StyleProvider>();
			// The app's visual identities. Beside the style provider because a theme OWNS one of its
			// styles - the pairing is the point, and the two lists have to be read together.
			services.AddSingleton<IThemeProvider, ThemeProvider>();
			// The app's look: the theme choice, the drawn theme, Windows' light or dark and the backdrop.
			services.AddSingleton<IThemeService, ThemeService>();
			services.AddSingleton<IRegionProvider, RegionProvider>();
			services.AddSingleton<ISpcOutlookService, SpcOutlookService>();
			services.AddSingleton<ISpcWatchService, SpcWatchService>();
			services.AddSingleton<IWarningService, WarningService>();
			services.AddSingleton<IStormReportService, StormReportService>();
			services.AddSingleton<IDamageSurveyService, DamageSurveyService>();
			services.AddSingleton<IStormCellService, StormCellService>();
			services.AddSingleton<IPastAlertService, PastAlertService>();
			services.AddSingleton<IMesoDiscussionService, MesoDiscussionService>();
			services.AddSingleton<ITropicalService, TropicalService>();
			// ForeCast's forecast models: the HRRR (AWS open data), cached under %LocalAppData%\Anvil\Forecast.
			services.AddSingleton<IHrrrService, HrrrService>();
			services.AddSingleton<ILevel2RadarService, Level2RadarService>();
			services.AddSingleton<IRadarSiteProvider, RadarSiteProvider>();
			// NWS radar status (RDA state + outage FTMs) for the Atlas's NWS STATUS section. No cache.
			services.AddSingleton<IRadarNwsStatusService, RadarNwsStatusService>();
			services.AddSingleton<ILocationService, LocationService>();
			// Place search: embedded gazetteer first, Nominatim on submit as the fallback.
			services.AddSingleton<IPlaceSearchService, PlaceSearchService>();
			// PastCast saved events: embedded curated built-ins + the user's %LocalAppData%\Anvil\SavedEvents.json.
			services.AddSingleton<ISavedEventLibrary, SavedEventLibrary>();
			// Per-site usage (the Atlas's "Your use" strip): %LocalAppData%\Anvil\Usage\site-usage.json.
			services.AddSingleton<SiteUsageStore>();
			services.AddSingleton<IStorageService, StorageService>(); // Settings -> Storage (sizes, clears, weather/log limits)
#if DEBUG
			// DEV-ONLY: the PastCast load-time log (designs the "ready in" estimate; not shipped). Without it MapViewModel
			// builds no LoopLoadRecorder, so a Release build writes nothing.
			services.AddSingleton<LoopLoadLog>();
#endif
			// The live-poll timing log, EVERY build: %LocalAppData%\Anvil\Usage\live-poll-timing.jsonl (tools/live_poll_report.py).
			services.AddSingleton<LivePollTimingLog>();
			// Scan patterns VcpCatalog doesn't list, per site: %LocalAppData%\Anvil\Network\nonstandard-vcps.json.
			services.AddSingleton<NonStandardVcpLog>();
			// Data uptime from archive gaps: listing only, final days cached in %LocalAppData%\Anvil\Network\Archive.
			services.AddSingleton<IArchiveVolumeLister, ArchiveVolumeLister>();
			services.AddSingleton<IRadarUptimeService, RadarUptimeService>();
			// FTM history from the IEM text archive, one request per calendar month; past months cached to disk.
			services.AddSingleton<IRadarMessageHistoryService, RadarMessageHistoryService>();
			// Hourly VCP sample (8 KB range reads) for the Atlas's scan-pattern bar; final days cached.
			services.AddSingleton<IRadarScanPatternService, RadarScanPatternService>();

			// Wind-profile provider chain for the storm motion (doc 01 section 5), in PRIORITY ORDER. The NWS's
			// own VAD (Level III NVW) first; our Level II VAD is the fallback and is NOT registered here - it
			// lives in the WebView and RadarViewModel falls through to it when the chain declines.
			// Add a model-sounding provider by inserting it into this array, nothing else.
			services.AddSingleton<Level3NvwProvider>();
			services.AddSingleton(sp => new StormMotionService(
				new IWindProfileProvider[] { sp.GetRequiredService<Level3NvwProvider>() }));
			services.AddSingleton<ISettingsService, SettingsService>();
			// The NOAA Weather Wire password -> Windows Credential Manager (Core interface, WinUI impl).
			services.AddSingleton<ICredentialStore, CredentialStore>();
			// Live updates (Settings -> Live Data): the ONE chosen source + every NowCast feed's schedule.
			services.AddSingleton<LiveFeedHub>();

			// -- UI-thread marshaller seam (Core interface, WinUI impl). Resolved on the UI thread. --
			services.AddSingleton<IDispatcher, WinUiDispatcher>();

			// -- Map command bus: the mirrors the native map draws from. Registered concretely + aliased to IMapService;
			//    the view models depend only on IMapService. --
			services.AddSingleton<MapService>();
			services.AddSingleton<IMapService>(sp => sp.GetRequiredService<MapService>());

			// -- App-wide windows: hosts every over-map panel in its own OS window (multi-monitor).
			//    Reactive host with no ctor deps; MainWindow initializes + registers each window with it. --
			services.AddSingleton<WindowManager>();

			// -- View models + the window (the composition root). --
			// Map setup (the window before launch + Settings -> Basemap) - one instance behind both; MapViewModel takes it.
			services.AddSingleton<IBasemapDownloadService, BasemapDownloadService>();
			services.AddSingleton<IMapKeyChecker, ProtomapsKeys>();
			services.AddSingleton<BasemapSetupViewModel>();
			services.AddSingleton<MapViewModel>();
			services.AddSingleton<RadarSiteMenu>(); // a map site key's WinUI menu (MainWindow shows it)
			services.AddSingleton<MainWindow>();

			return services.BuildServiceProvider();
		}

		// UI-thread unhandled exception: log it and SWALLOW (Handled = true) so one stray exception doesn't
		// tear the whole app down.
		private void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
		{
			CrashLog.Write("UI thread unhandled exception (handled, the app goes on): " + e.Message, e.Exception);
			_logger.LogCritical(e.Exception, "Unhandled exception: {Message}", e.Message);
			System.Diagnostics.Debug.WriteLine($"[CRASH] {e.Exception}");
			e.Handled = true;
		}

		// AppDomain-level unhandled exception (background threads): fatal, so log only - the process is going
		// down when IsTerminating is true.
		private void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
		{
			var ex = e.ExceptionObject as Exception;
			CrashLog.Write($"AppDomain unhandled exception (terminating: {e.IsTerminating})", ex);
			_logger.LogCritical(ex, "AppDomain unhandled exception. IsTerminating: {IsTerminating}", e.IsTerminating);
			System.Diagnostics.Debug.WriteLine($"[DOMAIN CRASH] {e.ExceptionObject}");
		}

		// A faulted Task whose exception was never observed - log it and mark observed so it doesn't escalate.
		private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
		{
			CrashLog.Write("Unobserved task exception", e.Exception);
			_logger.LogCritical(e.Exception, "Unobserved task exception.");
			System.Diagnostics.Debug.WriteLine($"[TASK CRASH] {e.Exception}");
			e.SetObserved();
		}
	}
}
