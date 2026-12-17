using System;
using System.IO;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Timeframe window's open and Load against the map (<see cref="PastCastTimeframeDraft.ForMap"/>,
	/// <see cref="PastCastTimeframeDraft.LoadInto"/>): moved out of the dialog's code-behind in housekeeping pass P01 so
	/// the rules are tested here.
	/// </summary>
	/// <remarks>The real MapViewModel over do-nothing services, as in <see cref="TemporalSessionTests"/>.</remarks>
	public class PastCastTimeframeLoadTests
	{
		private static readonly DateOnly May3 = new(2024, 5, 3);

		private static T N<T>() where T : class => TemporalPanePersistenceTests.Null<T>.Create();

		private static MapViewModel NewMap()
		{
			var settings = new AppSettings();
			var settingsService = TemporalPanePersistenceTests.Null<ISettingsService>.Create(
				new() { ["get_Settings"] = _ => settings });
			var usageDir = Path.Combine(Path.GetTempPath(), "AnvilTimeframeLoadTests", Guid.NewGuid().ToString("N"));
			var map = new MapViewModel(N<IMapService>(), N<IStyleProvider>(), N<IThemeService>(), N<IRegionProvider>(),
				N<ISpcOutlookService>(), N<ISpcWatchService>(), N<IWarningService>(), N<IStormReportService>(),
				N<IDamageSurveyService>(), N<IStormCellService>(), N<IPastAlertService>(), N<IMesoDiscussionService>(), N<ITropicalService>(), N<IRadarSiteProvider>(), N<ILevel2RadarService>(), N<ILocationService>(),
				N<IPlaceSearchService>(), N<ISavedEventLibrary>(), N<IDispatcher>(),
				settingsService, NullLoggerFactory.Instance, new SiteUsageStore(NullLogger<SiteUsageStore>.Instance, usageDir),
				N<IRadarNwsStatusService>(), N<IRadarUptimeService>(), N<IRadarMessageHistoryService>(),
				N<IRadarScanPatternService>(), new NonStandardVcpLog(NullLogger<NonStandardVcpLog>.Instance, usageDir), null);
			map.Radar.IsPastEventMode = true; // the Timeframe window only opens in PastCast
			return map;
		}

		private static PastCastTimeframeDraft ReportsOnlyDraft(MapViewModel map, DateOnly first, DateOnly last)
		{
			var draft = PastCastTimeframeDraft.ForMap(map);
			draft.PresetRange(first, last);
			draft.PresetShow(true);
			return draft;
		}

		[Fact]
		public void ReportsOnlyLoad_LoadsTheRange()
		{
			var map = NewMap();
			var draft = ReportsOnlyDraft(map, May3, May3.AddDays(2));

			Assert.Equal(PastCastTimeframeLoad.ReportsOnly, draft.LoadInto(map));
			Assert.Equal(May3, map.PastCast.FirstDay);
			Assert.Equal(May3.AddDays(2), map.PastCast.LastDay);
		}

		[Fact]
		public void ReportsOnlyLoad_OfTheRangeAlreadyLoaded_DoesNothing()
		{
			var map = NewMap();
			map.LoadReportsOnly(May3, May3.AddDays(2));

			Assert.Equal(PastCastTimeframeLoad.None, ReportsOnlyDraft(map, May3, May3.AddDays(2)).LoadInto(map));
		}

		[Fact]
		public void RadarLoad_WritesTheRadarPickers_ForTheCallerToLoad()
		{
			var map = NewMap();
			var draft = PastCastTimeframeDraft.ForMap(map, showReportsOnly: false);
			draft.PresetRadarWindow(May3, 17 * 60, 3);

			Assert.Equal(PastCastTimeframeLoad.Radar, draft.LoadInto(map));
			Assert.True(draft.Matches(map.Radar));
		}

		private static ClickedDetails Clicked() => new(new MapPopup("TOR", "#FF0000", false, []), -98, 47, 0);

		[Fact]
		public void Clear_ForgetsTheClickedWarning()
		{
			var map = NewMap();
			map.LoadReportsOnly(May3, May3);
			map.ShowDetails(Clicked());

			map.ClearPastCastTimeframe();

			Assert.Null(map.ClickedDetails);
			Assert.Null(map.PaneDetails);
		}

		[Fact]
		public void AnotherTimeframe_ForgetsTheClickedWarning()
		{
			var map = NewMap();
			map.LoadReportsOnly(May3, May3);
			map.ShowDetails(Clicked());

			map.LoadReportsOnly(May3.AddDays(1), May3.AddDays(1));

			Assert.Null(map.ClickedDetails);
		}

		[Fact]
		public void ARadarWindow_ForgetsADifferentWindowsWarning_AndKeepsItsOwn()
		{
			var map = NewMap();
			map.Radar.MarkReplayWindowLoaded();
			map.ShowDetails(Clicked());

			map.Radar.MarkReplayWindowLoaded(); // the same window again, as another site does
			Assert.NotNull(map.ClickedDetails);

			map.Radar.PastEventTime += TimeSpan.FromHours(map.Radar.PastEventTime.Hours < 12 ? 3 : -3);
			map.Radar.MarkReplayWindowLoaded();
			Assert.Null(map.ClickedDetails);
		}

		[Fact]
		public void LeavingPastCast_ForgetsTheClickedWarning()
		{
			var map = NewMap();
			map.ShowDetails(Clicked());

			map.Radar.IsPastEventMode = false;

			Assert.Null(map.ClickedDetails);
		}

		[Fact]
		public void ForMap_OpensOnAHeldReportsOnlyRange()
		{
			var map = NewMap();
			map.LoadReportsOnly(May3, May3.AddDays(4));

			var draft = PastCastTimeframeDraft.ForMap(map);
			Assert.True(draft.IsReportsOnly);
			Assert.Equal(May3, draft.RangeFirst);
			Assert.Equal(May3.AddDays(4), draft.RangeLast);
		}

		[Fact]
		public void ForMap_ShowSwitchPreset_WinsOverTheHeldRange()
		{
			var map = NewMap();
			map.LoadReportsOnly(May3, May3.AddDays(4));

			Assert.False(PastCastTimeframeDraft.ForMap(map, showReportsOnly: false).IsReportsOnly);
		}

		[Fact]
		public void ForMap_RadarWindow_OpensOnThatLocalDayAndStart()
		{
			var map = NewMap();
			var startLocal = new DateTimeOffset(2024, 5, 6, 18, 30, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 5, 6, 18, 30, 0)));

			var draft = PastCastTimeframeDraft.ForMap(map, radarWindow: (startLocal.ToUniversalTime(), 3));
			Assert.False(draft.IsReportsOnly);
			Assert.Equal(new DateOnly(2024, 5, 6), draft.Date);
			Assert.Equal(18 * 60 + 30, draft.StartMinutes);
			Assert.Equal(3, draft.DurationIndex);
		}
	}
}
