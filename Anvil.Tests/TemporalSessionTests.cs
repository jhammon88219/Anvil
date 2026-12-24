using System.IO;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The temporal SESSION + PANES on <see cref="MapViewModel"/>: which modes were on come back
	/// (MapViewModel.OnMapsReadyAsync calls RestoreTemporalSession; these tests call it directly, since a full map-ready
	/// needs real services), a mode's pane shows WHILE THE MODE RUNS - held back only by the launch order and the loop
	/// holding gate - and nothing the app does while closing is saved as a choice.
	/// </summary>
	/// <remarks>The real MapViewModel over do-nothing services (<see cref="TemporalPanePersistenceTests.Null{T}"/>).</remarks>
	public class TemporalSessionTests
	{
		private static T N<T>() where T : class => TemporalPanePersistenceTests.Null<T>.Create();

		internal static MapViewModel New(AppSettings settings, IStormReportService? stormReports = null)
		{
			var settingsService = TemporalPanePersistenceTests.Null<ISettingsService>.Create(
				new() { ["get_Settings"] = _ => settings });
			var usageDir = Path.Combine(Path.GetTempPath(), "AnvilSessionTests", System.Guid.NewGuid().ToString("N"));
			return new MapViewModel(N<IMapService>(), N<IStyleProvider>(), N<IThemeService>(), N<IRegionProvider>(),
				N<ISpcOutlookService>(), N<ISpcWatchService>(), N<IWarningService>(), stormReports ?? N<IStormReportService>(),
				N<IDamageSurveyService>(), N<IStormCellService>(), N<IPastAlertService>(), N<IMesoDiscussionService>(), N<ITropicalService>(), N<IRadarSiteProvider>(), N<ILevel2RadarService>(), N<ILocationService>(),
				N<IPlaceSearchService>(), N<ISavedEventLibrary>(), N<IDispatcher>(),
				settingsService, NullLoggerFactory.Instance, new SiteUsageStore(NullLogger<SiteUsageStore>.Instance, usageDir),
				N<IRadarNwsStatusService>(), N<IRadarUptimeService>(), N<IRadarMessageHistoryService>(),
				N<IRadarScanPatternService>(), new NonStandardVcpLog(NullLogger<NonStandardVcpLog>.Instance, usageDir), null);
		}

		[Fact]
		public async Task MapReady_does_not_wait_on_the_storm_report_fetch()
		{
			// 2026-10-10: map-ready AWAITED the launch storm-report fetch (SPC + IEM), so a slow server held the temporal
			// panes and the home radar for up to 22.8 s. A fetch that never answers must not hold the launch.
			var never = new TaskCompletionSource<StormReportResult>();
			var reports = TemporalPanePersistenceTests.Null<IStormReportService>.Create(
				new() { ["EnsureReportsAsync"] = _ => never.Task });
			var vm = New(new AppSettings { NowCastOn = true }, reports);
			vm.LaunchLoopStarting = () => false;

			var ready = vm.OnMapsReadyAsync();
			Assert.Same(ready, await Task.WhenAny(ready, Task.Delay(5000)));
			await ready;
			Assert.True(vm.IsNowCast);           // the session came back...
			Assert.True(vm.IsNowPaneShown);      // ...with its pane, while the reports are still loading
		}

		// -- MINIMIZED PANES (2026-11-21) --

		[Fact]
		public void Minimizing_a_pane_is_per_pane_persisted_and_leaves_it_shown()
		{
			var settings = new AppSettings { ForeCastPaneMinimized = true }; // the last session left ForeCast minimized
			var vm = New(settings);
			vm.RestoreTemporalSession();
			Assert.True(vm.IsForePaneMinimized);
			Assert.False(vm.IsNowPaneMinimized || vm.IsPastPaneMinimized);

			vm.ToggleTemporalMode(TemporalMode.Now);
			var raised = new System.Collections.Generic.List<string?>();
			vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

			vm.SetPaneMinimized(TemporalMode.Now, true);
			Assert.True(vm.IsNowPaneMinimized && settings.NowCastPaneMinimized);
			Assert.True(vm.IsNowPaneShown);                       // minimized is NOT hidden: the keys still show
			Assert.Contains(nameof(MapViewModel.IsNowPaneMinimized), raised);
			Assert.False(vm.IsPastPaneMinimized);                 // per pane (Past shares Now's edge, not its state)

			raised.Clear();
			vm.SetPaneMinimized(TemporalMode.Now, true);          // no change, no notification
			Assert.Empty(raised);

			vm.SetPaneMinimized(TemporalMode.Now, false);
			Assert.False(vm.IsNowPaneMinimized || settings.NowCastPaneMinimized);
			Assert.True(vm.IsForePaneMinimized);
		}

		// -- A PANE FOLLOWS ITS MODE --

		[Fact]
		public void A_pane_shows_while_its_mode_runs_and_only_then()
		{
			var vm = New(new AppSettings());
			vm.RestoreTemporalSession();
			Assert.False(vm.IsNowPaneShown);

			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.True(vm.IsNowPaneShown);
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.IsNowPaneShown && vm.IsForePaneShown);     // Now and Fore coexist

			vm.ToggleTemporalMode(TemporalMode.Past);                  // Past excludes both
			Assert.True(vm.IsPastPaneShown);
			Assert.False(vm.IsNowPaneShown || vm.IsForePaneShown);

			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.False(vm.IsPastPaneShown);
			Assert.True(vm.IsPaneShown(TemporalMode.Past) == vm.IsPastPaneShown);
		}

		// -- HIDDEN: a running mode's pane hidden from the View menu (MapViewModel.TogglePane) --

		[Fact]
		public void View_hides_a_running_pane_and_keeps_the_mode()
		{
			var s = new AppSettings();
			var vm = New(s);
			vm.RestoreTemporalSession();
			vm.ToggleTemporalMode(TemporalMode.Now);
			vm.ToggleTemporalMode(TemporalMode.Fore);

			vm.TogglePane(TemporalMode.Now);
			Assert.True(vm.IsNowCast);                       // the mode runs on
			Assert.False(vm.IsNowPaneShown);
			Assert.True(vm.IsNowPaneHidden);                 // the key's dot
			Assert.True(vm.IsForePaneShown);                 // each pane hides on its own
			Assert.True(s.NowCastPaneHidden);

			vm.TogglePane(TemporalMode.Now);
			Assert.True(vm.IsNowPaneShown);
			Assert.False(vm.IsNowPaneHidden);
		}

		// ONLY Temporal Mode turns modes on (2026-11-03): with nothing running, View's pane items do nothing (and are disabled).
		[Fact]
		public void View_never_turns_a_mode_on_from_nothing()
		{
			var vm = New(new AppSettings());
			vm.RestoreTemporalSession();
			Assert.False(vm.CanPickPastPane || vm.CanPickNowPane || vm.CanPickForePane);

			vm.TogglePane(TemporalMode.Fore);
			vm.TogglePane(TemporalMode.Now);
			vm.TogglePane(TemporalMode.Past);
			Assert.False(vm.IsForeCast || vm.IsNowCast || vm.IsPastCast);
		}

		// The one looser case: while NowCast or ForeCast runs, View on the other's pane turns that mode on with its pane.
		[Fact]
		public void View_on_the_other_live_pane_turns_that_mode_on()
		{
			var vm = New(new AppSettings());
			vm.RestoreTemporalSession();
			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.True(vm.CanPickForePane);

			vm.TogglePane(TemporalMode.Fore);
			Assert.True(vm.IsForeCast && vm.IsForePaneShown);
			Assert.True(vm.IsNowCast);                       // they coexist
		}

		// PastCast's pane item needs PastCast on - View never switches Now/Fore over to Past.
		[Fact]
		public void View_never_turns_PastCast_on()
		{
			var vm = New(new AppSettings());
			vm.RestoreTemporalSession();
			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.False(vm.CanPickPastPane);

			vm.TogglePane(TemporalMode.Past);
			Assert.False(vm.IsPastCast);
			Assert.True(vm.IsNowCast && vm.IsNowPaneShown);

			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.True(vm.CanPickPastPane);
			Assert.False(vm.CanPickNowPane || vm.CanPickForePane); // Past runs alone: View can't start Now/Fore
		}

		// 2026-12-24, the user's call: the remembered layout wins. (Turning a mode on used to open its pane.)
		[Fact]
		public void A_hidden_pane_stays_hidden_when_its_mode_goes_off_and_on()
		{
			var vm = New(new AppSettings());
			vm.RestoreTemporalSession();
			vm.ToggleTemporalMode(TemporalMode.Now);
			vm.TogglePane(TemporalMode.Now);
			Assert.False(vm.IsNowPaneShown);

			vm.ToggleTemporalMode(TemporalMode.Now);         // off: no dot
			Assert.False(vm.IsNowPaneShown || vm.IsNowPaneHidden);
			vm.ToggleTemporalMode(TemporalMode.Now);         // on: still hidden, and the key says so
			Assert.True(vm.IsNowPaneHidden);
			Assert.False(vm.IsNowPaneShown);
			vm.TogglePane(TemporalMode.Now);                 // View brings it back
			Assert.True(vm.IsNowPaneShown);
		}

		[Fact]
		public void A_hidden_pane_comes_back_hidden_with_its_session()
		{
			var vm = New(new AppSettings { NowCastOn = true, ForeCastOn = true, ForeCastPaneHidden = true });
			vm.RestoreTemporalSession();

			Assert.True(vm.IsForeCast);
			Assert.False(vm.IsForePaneShown);
			Assert.True(vm.IsForePaneHidden);
			Assert.True(vm.IsNowPaneShown);
		}

		// -- LAUNCH WINDOWS: the first pane at once, the rest after the home radar's first frame, one at a time
		//    (MapViewModel.ShowLaunchPanesAsync) --

		private static AppSettings NowAndFore() => new() { StartupResume = false, StartupMode = "nowfore" };

		[Fact]
		public async Task First_launch_pane_shows_at_once_the_second_waits_for_the_home_radars_first_frame()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => true;
			vm.PaneShownTimeoutMs = 10;
			vm.RestoreTemporalSession(deferPanes: true);
			Assert.True(vm.IsNowCast);                    // the MODES come back at once
			Assert.False(vm.IsNowPaneShown);              // the panes are held

			var showing = vm.ShowLaunchPanesAsync();
			Assert.True(vm.IsNowPaneShown);               // the first doesn't wait on the radar
			await Task.Delay(50);
			Assert.False(vm.IsForePaneShown);             // the second does
			vm.Radar.RaiseFirstFrameShown();
			await showing;
			Assert.True(vm.IsForePaneShown);
		}

		[Fact]
		public async Task Launch_panes_show_anyway_when_no_first_frame_comes()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => true;
			vm.LaunchPaneFallbackMs = 30;
			vm.PaneShownTimeoutMs = 10;
			vm.RestoreTemporalSession(deferPanes: true);
			await vm.ShowLaunchPanesAsync();
			Assert.True(vm.IsNowPaneShown);
			Assert.True(vm.IsForePaneShown);
		}

		[Fact]
		public async Task Launch_panes_show_one_at_a_time()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => false;           // nothing to wait for: the first shows at once
			vm.PaneShownTimeoutMs = 10_000;
			vm.RestoreTemporalSession(deferPanes: true);

			var showing = vm.ShowLaunchPanesAsync();
			Assert.True(vm.IsNowPaneShown);
			Assert.False(vm.IsForePaneShown);             // not until Now has drawn
			vm.OnTemporalPaneShown();
			await showing;
			Assert.True(vm.IsForePaneShown);
		}

		[Fact]
		public async Task A_launch_pane_whose_mode_went_off_meanwhile_stays_hidden()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => true;
			vm.PaneShownTimeoutMs = 10;
			vm.RestoreTemporalSession(deferPanes: true);
			var showing = vm.ShowLaunchPanesAsync();
			vm.IsForeCast = false;                        // switched off before the radar came up
			vm.Radar.RaiseFirstFrameShown();
			await showing;
			Assert.True(vm.IsNowPaneShown);
			Assert.False(vm.IsForePaneShown);
		}

		[Fact]
		public void A_mode_the_user_turns_on_during_the_launch_shows_its_pane_at_once()
		{
			var vm = New(new AppSettings { PastCastOn = true });
			vm.RestoreTemporalSession(deferPanes: true);
			Assert.False(vm.IsPastPaneShown);             // held for its launch turn

			vm.ToggleTemporalMode(TemporalMode.Now);      // the user leaves Past for Now before the launch shows it
			Assert.True(vm.IsNowPaneShown);
		}

		[Fact]
		public void FirstRun_EverythingOff_AndNothingSaved()
		{
			var s = new AppSettings();
			var vm = New(s);
			vm.RestoreTemporalSession();

			Assert.False(vm.IsPastCast || vm.IsNowCast || vm.IsForeCast);
			Assert.False(s.PastCastOn || s.NowCastOn || s.ForeCastOn);
			Assert.False(vm.IsPastPaneShown || vm.IsNowPaneShown || vm.IsForePaneShown);
		}

		[Fact]
		public void Restores_NowAndFore_WithTheirPanes()
		{
			var s = new AppSettings { NowCastOn = true, ForeCastOn = true };
			var vm = New(s);

			Assert.False(vm.IsNowCast);                     // not at construction: a mode drives the map (map-ready restores)
			vm.RestoreTemporalSession();

			Assert.True(vm.IsNowCast);
			Assert.True(vm.IsForeCast);
			Assert.False(vm.IsPastCast);
			Assert.True(vm.IsNowPaneShown && vm.IsForePaneShown);
		}

		[Fact]
		public void Restores_PastCast()
		{
			var s = new AppSettings { PastCastOn = true };
			var vm = New(s);
			vm.RestoreTemporalSession();

			Assert.True(vm.IsPastCast);
			Assert.False(vm.IsNowCast);
			Assert.True(vm.IsPastPaneShown);
		}

		// -- Settings -> Startup: a FIXED start instead of the last session --

		[Fact]
		public void FixedStart_NowCast_IgnoresTheLastSession_AndNeverOverwritesIt()
		{
			var s = new AppSettings
			{
				StartupResume = false, StartupMode = StartupModes.Now,
				PastCastOn = true,                           // the last session: PastCast
			};
			var vm = New(s);
			vm.RestoreTemporalSession();

			Assert.True(vm.IsNowCast);
			Assert.False(vm.IsPastCast);
			Assert.False(vm.IsForeCast);
			Assert.True(vm.IsNowPaneShown);
			Assert.True(s.PastCastOn);                       // switching back to resume still finds PastCast
			Assert.False(s.NowCastOn);
		}

		[Fact]
		public void FixedStart_PastCast_AndMapOnly()
		{
			var past = New(new AppSettings { StartupResume = false, StartupMode = StartupModes.Past });
			past.RestoreTemporalSession();
			Assert.True(past.IsPastCast);
			Assert.True(past.IsPastPaneShown);

			var map = New(new AppSettings { StartupResume = false, StartupMode = StartupModes.MapOnly, NowCastOn = true });
			map.RestoreTemporalSession();
			Assert.False(map.IsPastCast || map.IsNowCast || map.IsForeCast);
		}

		[Fact]
		public void FixedStart_AnUnknownToken_StartsInNowCast()
		{
			var vm = New(new AppSettings { StartupResume = false, StartupMode = "bogus" });
			vm.RestoreTemporalSession();
			Assert.True(vm.IsNowCast);
		}

		[Fact]
		public void UserChanges_AreSaved_ButNotWhileShuttingDown()
		{
			var s = new AppSettings();
			var vm = New(s);
			vm.RestoreTemporalSession();

			vm.ToggleTemporalMode(TemporalMode.Now);
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(s.NowCastOn);
			Assert.True(s.ForeCastOn);

			vm.Shutdown();
			vm.ToggleTemporalMode(TemporalMode.Now);        // e.g. the app tearing down
			Assert.True(s.NowCastOn);
		}

		// -- The loop holding gate: every pane steps aside while it's up --

		[Fact]
		public void LoadingScreen_PutsThePanesAway_AndBringsThemBack()
		{
			var s = new AppSettings { PastCastOn = true };
			var vm = New(s);
			vm.RestoreTemporalSession();

			vm.OnLoadingScreenChanged(true);
			Assert.False(vm.IsPastPaneShown);
			Assert.True(s.PastCastOn);                      // the mode is untouched

			vm.OnLoadingScreenChanged(false);
			Assert.True(vm.IsPastPaneShown);
		}

		[Fact]
		public void LoadingScreen_DoesNotBringBackAPaneWhoseModeStopped()
		{
			var vm = New(new AppSettings { PastCastOn = true });
			vm.RestoreTemporalSession();

			vm.OnLoadingScreenChanged(true);
			vm.ToggleTemporalMode(TemporalMode.Past);       // PastCast off while the screen is up
			vm.OnLoadingScreenChanged(false);
			Assert.False(vm.IsPastPaneShown);
		}
	}
}
