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
	/// The temporal SESSION + SECTIONS on <see cref="MapViewModel"/>: which modes were on come back
	/// (MapViewModel.OnMapsReadyAsync calls RestoreTemporalSession; these tests call it directly, since a full map-ready
	/// needs real services), a mode's sections show WHILE THE MODE RUNS - held back only by the launch order and the loop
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
			// 2026-10-10: map-ready AWAITED the launch storm-report fetch (SPC + IEM), so a slow server held the
			// sections and the home radar for up to 22.8 s. A fetch that never answers must not hold the launch.
			var never = new TaskCompletionSource<StormReportResult>();
			var reports = TemporalPanePersistenceTests.Null<IStormReportService>.Create(
				new() { ["EnsureReportsAsync"] = _ => never.Task });
			var vm = New(new AppSettings { NowCastOn = true }, reports);
			vm.LaunchLoopStarting = () => false;

			var ready = vm.OnMapsReadyAsync();
			Assert.Same(ready, await Task.WhenAny(ready, Task.Delay(5000)));
			await ready;
			Assert.True(vm.IsNowCast);           // the session came back...
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));      // ...with its sections, while the reports are still loading
		}

		// -- SECTIONS FOLLOW THEIR MODE --

		[Fact]
		public void Sections_show_while_their_mode_runs_and_only_then()
		{
			var vm = New(new AppSettings());
			vm.RestoreTemporalSession();
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Now));

			vm.ToggleTemporalMode(TemporalMode.Now);
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));
			vm.ToggleTemporalMode(TemporalMode.Fore);
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now) && vm.HasSectionsOnScreen(TemporalMode.Fore));     // Now and Fore coexist

			vm.ToggleTemporalMode(TemporalMode.Past);                  // Past excludes both
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Past));
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Now) || vm.HasSectionsOnScreen(TemporalMode.Fore));

			vm.ToggleTemporalMode(TemporalMode.Past);
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Past));
		}

		// -- LAUNCH WINDOWS: the first pane at once, the rest after the home radar's first frame, one at a time
		//    (MapViewModel.ShowLaunchPanesAsync) --

		private static AppSettings NowAndFore() => new() { StartupResume = false, StartupMode = "nowfore" };

		[Fact]
		public async Task First_launch_mode_shows_at_once_the_second_waits_for_the_home_radars_first_frame()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => true;
			vm.PaneShownTimeoutMs = 10;
			vm.RestoreTemporalSession(deferPanes: true);
			Assert.True(vm.IsNowCast);                    // the MODES come back at once
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Now));              // the sections are held

			var showing = vm.ShowLaunchPanesAsync();
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));               // the first doesn't wait on the radar
			await Task.Delay(50);
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Fore));             // the second does
			vm.Radar.RaiseFirstFrameShown();
			await showing;
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Fore));
		}

		[Fact]
		public async Task Launch_sections_show_anyway_when_no_first_frame_comes()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => true;
			vm.LaunchPaneFallbackMs = 30;
			vm.PaneShownTimeoutMs = 10;
			vm.RestoreTemporalSession(deferPanes: true);
			await vm.ShowLaunchPanesAsync();
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Fore));
		}

		[Fact]
		public async Task Launch_sections_show_one_at_a_time()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => false;           // nothing to wait for: the first shows at once
			vm.PaneShownTimeoutMs = 10_000;
			vm.RestoreTemporalSession(deferPanes: true);

			var showing = vm.ShowLaunchPanesAsync();
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Fore));             // not until Now has drawn
			vm.OnSectionsDrawn();
			await showing;
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Fore));
		}

		[Fact]
		public async Task Launch_sections_whose_mode_went_off_meanwhile_stay_away()
		{
			var vm = New(NowAndFore());
			vm.LaunchLoopStarting = () => true;
			vm.PaneShownTimeoutMs = 10;
			vm.RestoreTemporalSession(deferPanes: true);
			var showing = vm.ShowLaunchPanesAsync();
			vm.IsForeCast = false;                        // switched off before the radar came up
			vm.Radar.RaiseFirstFrameShown();
			await showing;
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Fore));
		}

		[Fact]
		public void A_mode_the_user_turns_on_during_the_launch_shows_its_sections_at_once()
		{
			var vm = New(new AppSettings { PastCastOn = true });
			vm.RestoreTemporalSession(deferPanes: true);
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Past));             // held for its launch turn

			vm.ToggleTemporalMode(TemporalMode.Now);      // the user leaves Past for Now before the launch shows it
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));
		}

		[Fact]
		public void FirstRun_EverythingOff_AndNothingSaved()
		{
			var s = new AppSettings();
			var vm = New(s);
			vm.RestoreTemporalSession();

			Assert.False(vm.IsPastCast || vm.IsNowCast || vm.IsForeCast);
			Assert.False(s.PastCastOn || s.NowCastOn || s.ForeCastOn);
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Past) || vm.HasSectionsOnScreen(TemporalMode.Now) || vm.HasSectionsOnScreen(TemporalMode.Fore));
		}

		[Fact]
		public void Restores_NowAndFore_WithTheirSections()
		{
			var s = new AppSettings { NowCastOn = true, ForeCastOn = true };
			var vm = New(s);

			Assert.False(vm.IsNowCast);                     // not at construction: a mode drives the map (map-ready restores)
			vm.RestoreTemporalSession();

			Assert.True(vm.IsNowCast);
			Assert.True(vm.IsForeCast);
			Assert.False(vm.IsPastCast);
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now) && vm.HasSectionsOnScreen(TemporalMode.Fore));
		}

		[Fact]
		public void Restores_PastCast()
		{
			var s = new AppSettings { PastCastOn = true };
			var vm = New(s);
			vm.RestoreTemporalSession();

			Assert.True(vm.IsPastCast);
			Assert.False(vm.IsNowCast);
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Past));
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
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Now));
			Assert.True(s.PastCastOn);                       // switching back to resume still finds PastCast
			Assert.False(s.NowCastOn);
		}

		[Fact]
		public void FixedStart_PastCast_AndMapOnly()
		{
			var past = New(new AppSettings { StartupResume = false, StartupMode = StartupModes.Past });
			past.RestoreTemporalSession();
			Assert.True(past.IsPastCast);
			Assert.True(past.HasSectionsOnScreen(TemporalMode.Past));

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

		// -- The loop holding gate: every docked section steps aside while it's up --

		[Fact]
		public void LoadingScreen_PutsTheSectionsAway_AndBringsThemBack()
		{
			var s = new AppSettings { PastCastOn = true };
			var vm = New(s);
			vm.RestoreTemporalSession();

			vm.OnLoadingScreenChanged(true);
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Past));
			Assert.True(s.PastCastOn);                      // the mode is untouched

			vm.OnLoadingScreenChanged(false);
			Assert.True(vm.HasSectionsOnScreen(TemporalMode.Past));
		}

		[Fact]
		public void LoadingScreen_DoesNotBringBackSectionsWhoseModeStopped()
		{
			var vm = New(new AppSettings { PastCastOn = true });
			vm.RestoreTemporalSession();

			vm.OnLoadingScreenChanged(true);
			vm.ToggleTemporalMode(TemporalMode.Past);       // PastCast off while the screen is up
			vm.OnLoadingScreenChanged(false);
			Assert.False(vm.HasSectionsOnScreen(TemporalMode.Past));
		}
	}
}
