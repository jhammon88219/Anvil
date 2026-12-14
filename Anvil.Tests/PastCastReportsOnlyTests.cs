using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;
using static Anvil.Tests.TemporalPanePersistenceTests;

namespace Anvil.Tests
{
	/// <summary>
	/// PastCast's Reports only mode (the user's design, 2026-12-07): <see cref="PastCastSpan"/> (what is loaded, the radar
	/// always winning), the Timeframe draft's Show switch and day range, and a range file's per-report day in the popup.
	/// </summary>
	public class PastCastReportsOnlyTests
	{
		private static RadarViewModel NewRadar(bool pastCast = true)
		{
			var settings = new AppSettings();
			var svc = Null<ISettingsService>.Create(new() { ["get_Settings"] = _ => settings });
			var radar = new RadarViewModel(Null<IMapService>.Create(), Null<IRadarSiteProvider>.Create(),
				Null<ILevel2RadarService>.Create(), svc, Null<IRadarNwsStatusService>.Create(), null);
			radar.IsPastEventMode = pastCast;
			return radar;
		}

		private static readonly DateOnly May3 = new(2024, 5, 3);

		// ===== PastCastSpan =====

		[Fact]
		public void ReportsOnly_RunsFrom12ZOnTheFirstDay_To12ZAfterTheLast()
		{
			var span = new PastCastSpan(NewRadar());
			span.LoadReportsOnly(May3, May3.AddDays(6));

			Assert.True(span.IsReportsOnly);
			Assert.Equal(new DateTimeOffset(2024, 5, 3, 12, 0, 0, TimeSpan.Zero), span.StartUtc);
			Assert.Equal(new DateTimeOffset(2024, 5, 10, 12, 0, 0, TimeSpan.Zero), span.EndUtc);
			Assert.True(span.HasWindow);
			Assert.Equal(May3, span.FirstDay);
			Assert.Equal(May3.AddDays(6), span.LastDay);
		}

		[Fact]
		public void ReportsOnly_IsCutToSevenDays_AndPutInOrder()
		{
			var span = new PastCastSpan(NewRadar());
			span.LoadReportsOnly(May3.AddDays(20), May3);

			Assert.Equal(May3, span.FirstDay);
			Assert.Equal(May3.AddDays(PastCastSpan.MaxDays - 1), span.LastDay);
		}

		[Fact]
		public void ReportsOnly_RaisesWindowChanged_OncePerChange()
		{
			var span = new PastCastSpan(NewRadar());
			var raised = 0;
			span.WindowChanged += (_, _) => raised++;
			span.LoadReportsOnly(May3, May3.AddDays(2));
			span.LoadReportsOnly(May3, May3.AddDays(2)); // the same range: nothing new
			Assert.Equal(1, raised);
			span.Clear();
			Assert.Equal(2, raised);
			Assert.False(span.IsReportsOnly);
			Assert.Null(span.StartUtc);
		}

		[Fact]
		public void OutsidePastCast_NothingIsLoaded()
		{
			var span = new PastCastSpan(NewRadar(pastCast: false));
			span.LoadReportsOnly(May3, May3);
			Assert.False(span.IsReportsOnly);
			Assert.Null(span.StartUtc);
			Assert.Equal(string.Empty, span.RangeText);
		}

		[Fact]
		public void LeavingPastCast_ForgetsTheRange()
		{
			var radar = NewRadar();
			var span = new PastCastSpan(radar);
			span.LoadReportsOnly(May3, May3.AddDays(1));
			radar.IsPastEventMode = false;
			radar.IsPastEventMode = true;
			Assert.False(span.IsReportsOnly);
			Assert.Null(span.FirstDay);
		}

		// The radar always wins: a radar load replaces the range, and the span reads the radar's window.
		[Fact]
		public async Task ARadarLoad_ReplacesTheRange()
		{
			var radar = NewRadar();
			var span = new PastCastSpan(radar);
			span.LoadReportsOnly(May3, May3.AddDays(3));

			radar.PastEventDate = new DateTimeOffset(2011, 5, 24, 0, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2011, 5, 24)));
			radar.PastEventTime = new TimeSpan(17, 0, 0);
			radar.PastEventDurationIndex = 3;
			Assert.True(await radar.LoadSelectedPastEventAsync()); // no site: arms the window

			Assert.False(span.IsReportsOnly);
			Assert.Null(span.FirstDay);
			Assert.Equal(radar.LoadedReplayStartUtc, span.StartUtc);
			Assert.Equal(radar.LoadedReplayEndUtc, span.EndUtc);
		}

		[Fact]
		public void TheGreyedRowsHints_ShowOnlyInReportsOnly()
		{
			var span = new PastCastSpan(NewRadar());
			Assert.Equal(string.Empty, span.RadarHint);
			Assert.Equal(string.Empty, span.StormCellsHint);
			Assert.Equal(string.Empty, span.OutlookHint);
			Assert.Equal("Radar + reports", span.ModeText);

			span.LoadReportsOnly(May3, May3.AddDays(1));
			Assert.NotEqual(string.Empty, span.RadarHint);
			Assert.NotEqual(string.Empty, span.StormCellsHint);
			Assert.NotEqual(string.Empty, span.OutlookHint);
			Assert.Equal("Reports only", span.ModeText);
		}

		[Fact]
		public void RangeText_OneMonth_TwoMonths_OneDay()
		{
			Assert.Equal(May3.ToString("MMM d") + " – 9", PastCastSpan.Range(May3, May3.AddDays(6)));
			var may30 = new DateOnly(2024, 5, 30);
			Assert.Equal($"{may30:MMM d} – {new DateOnly(2024, 6, 2):MMM d}", PastCastSpan.Range(may30, may30.AddDays(3)));
			Assert.Equal(May3.ToString("MMM d"), PastCastSpan.Range(May3, May3));
		}

		// ===== The Timeframe draft's Reports only =====

		private static readonly int[] Minutes = RadarViewModel.PastEventMinutesByIndex;

		private static PastCastTimeframeDraft Draft(DateOnly date) =>
			new(new DateOnly(1991, 6, 1), new DateOnly(2026, 12, 7), date, 17 * 60, 3, Minutes,
				Minutes.Select(m => m + "m").ToArray(), UnitSet.Default);

		[Fact]
		public void Draft_StartsInRadarMode_AndReportsOnlyStartsTheRangeOnThePickedDay()
		{
			var draft = Draft(May3);
			Assert.False(draft.IsReportsOnly);
			Assert.True(draft.IsRadar);
			Assert.Equal(0, draft.ShowIndex);

			draft.ShowIndex = 1;
			Assert.True(draft.IsReportsOnly);
			Assert.Equal(May3, draft.RangeFirst);
			Assert.Equal(May3, draft.RangeLast);
			Assert.Equal(1, draft.RangeDays);
		}

		[Fact]
		public void Draft_ShowIndexMinusOne_IsIgnored()
		{
			var draft = Draft(May3);
			draft.ShowIndex = 1;
			draft.ShowIndex = -1;
			Assert.True(draft.IsReportsOnly);
		}

		[Fact]
		public void Draft_FirstClickStarts_SecondClickOnALaterDayEnds()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(5);
			Assert.Equal(new DateOnly(2024, 5, 5), draft.RangeFirst);
			draft.PickDay(9);
			Assert.Equal(new DateOnly(2024, 5, 5), draft.RangeFirst);
			Assert.Equal(new DateOnly(2024, 5, 9), draft.RangeLast);
			Assert.Equal(5, draft.RangeDays);

			// Every day of the range is marked in the calendar, nothing else.
			var marked = draft.Days.Where(d => d.IsSelected).Select(d => d.Day).ToArray();
			Assert.Equal(new[] { 5, 6, 7, 8, 9 }, marked);

			// The next click starts a new range.
			draft.PickDay(20);
			Assert.Equal(new DateOnly(2024, 5, 20), draft.RangeFirst);
			Assert.Equal(new DateOnly(2024, 5, 20), draft.RangeLast);
		}

		// Option B (the user's pick, 2026-12-08): a day out of reach is greyed and its click does nothing, where it used to
		// start a new range without a word.
		[Fact]
		public void Draft_ASecondClickPastSevenDays_IsIgnored_AndTheHintSaysWhy()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(1);
			draft.PickDay(8); // 8 days: too long
			Assert.Equal(new DateOnly(2024, 5, 1), draft.RangeFirst);
			Assert.Equal(new DateOnly(2024, 5, 1), draft.RangeLast);
			Assert.True(draft.CanStartOver); // still choosing the last day

			draft.PointDay(8);
			Assert.Contains("out of reach", draft.RangeHint);

			draft.PickDay(7); // 7 days: fine
			Assert.Equal(7, draft.RangeDays);
			Assert.False(draft.CanStartOver);
		}

		private static PastCastDayLook LookOf(PastCastTimeframeDraft draft, int day) => draft.Days.First(d => d.Day == day).Look;

		[Fact]
		public void Draft_WhileChoosingTheLastDay_OnlyReachableDaysAreOpen()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(5);

			Assert.Equal(PastCastDayLook.Out, LookOf(draft, 4));     // before the first day
			Assert.Equal(PastCastDayLook.Solid, LookOf(draft, 5));   // the first day
			Assert.Equal(PastCastDayLook.Plain, LookOf(draft, 11));  // the 7th day: the last reachable one
			Assert.Equal(PastCastDayLook.Out, LookOf(draft, 12));    // the 8th day
			Assert.Equal("Choosing the last day", draft.RangeStatus);

			draft.PointDay(12);
			Assert.Equal(PastCastDayLook.OutPointed, LookOf(draft, 12));
			draft.PointDay(4);
			Assert.Contains("before the first day", draft.RangeHint);
		}

		[Fact]
		public void Draft_PointingAtAReachableDay_PreviewsTheRange()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(5);
			draft.PointDay(8);

			Assert.Equal("Preview", draft.RangeStatus);
			Assert.Equal(PastCastDayLook.Solid, LookOf(draft, 5));
			Assert.All(new[] { 6, 7, 8 }, d => Assert.Equal(PastCastDayLook.Preview, LookOf(draft, d)));
			Assert.Equal(PastCastDayLook.Plain, LookOf(draft, 9));
			var preview = draft.RangeText;

			// The preview is exactly what the click makes.
			draft.PickDay(8);
			Assert.Equal(preview, draft.RangeText);
			Assert.Equal(4, draft.RangeDays);
			Assert.All(new[] { 5, 6, 7, 8 }, d => Assert.Equal(PastCastDayLook.Solid, LookOf(draft, d)));
			Assert.Equal(string.Empty, draft.RangeStatus); // the pointer is forgotten after a click
		}

		[Fact]
		public void Draft_PointingAfterARangeIsSet_ShowsANewStart_AndFadesTheRange()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(5);
			draft.PickDay(9);

			draft.PointDay(20);
			Assert.Equal(PastCastDayLook.NewStart, LookOf(draft, 20));
			Assert.All(new[] { 5, 6, 7, 8, 9 }, d => Assert.Equal(PastCastDayLook.Fading, LookOf(draft, d)));
			Assert.Equal("New range", draft.RangeStatus);
			Assert.Contains("will be cleared", draft.RangeHint);

			// Moving to the next day keeps the range faded the whole way (no clear in between).
			draft.PointDay(21);
			Assert.Equal(PastCastDayLook.NewStart, LookOf(draft, 21));
			Assert.All(new[] { 5, 6, 7, 8, 9 }, d => Assert.Equal(PastCastDayLook.Fading, LookOf(draft, d)));

			// Leaving the calendar clears it.
			draft.ClearPoint();
			Assert.All(new[] { 5, 6, 7, 8, 9 }, d => Assert.Equal(PastCastDayLook.Solid, LookOf(draft, d)));
			Assert.Equal(string.Empty, draft.RangeStatus);
		}

		[Fact]
		public void Draft_ClickingTheFirstDayAgain_KeepsOneDay()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(5);
			draft.PickDay(5);
			Assert.Equal(1, draft.RangeDays);
			Assert.False(draft.CanStartOver);
		}

		[Fact]
		public void Draft_StartOver_LetsAnEarlierDayBeTheFirst()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(5);
			draft.PickDay(2); // before the first day: ignored
			Assert.Equal(new DateOnly(2024, 5, 5), draft.RangeFirst);

			draft.StartOver();
			Assert.False(draft.CanStartOver);
			draft.PickDay(2);
			draft.PickDay(4);
			Assert.Equal(new DateOnly(2024, 5, 2), draft.RangeFirst);
			Assert.Equal(new DateOnly(2024, 5, 4), draft.RangeLast);
		}

		// The cells are restyled in place: rebuilding them under the pointer would fire leave and enter again (flicker).
		[Fact]
		public void Draft_PointingAndClicking_KeepTheSameCells()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			var before = draft.Days;
			var cell = before.First(d => d.Day == 10);
			draft.PointDay(10);
			draft.PickDay(10);
			draft.PointDay(12);
			draft.PickDay(12);
			Assert.Same(before, draft.Days);
			Assert.Same(cell, draft.Days.First(d => d.Day == 10));

			draft.MonthIndex = 5; // a new month does make new cells
			Assert.NotSame(before, draft.Days);
		}

		[Fact]
		public void Draft_AWeekEndingYesterday_CanBePicked()
		{
			// The user, 2026-12-08: Dec 1 then Dec 7 lit only two days. Today is the archive's last day.
			var draft = new PastCastTimeframeDraft(new DateOnly(1991, 6, 1), new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 8),
				17 * 60, 3, Minutes, Minutes.Select(m => m + "m").ToArray(), UnitSet.Default);
			draft.ShowIndex = 1;
			draft.PickDay(1);
			draft.PickDay(7);

			Assert.Equal(new DateOnly(2026, 12, 1), draft.RangeFirst);
			Assert.Equal(new DateOnly(2026, 12, 7), draft.RangeLast);
			Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, draft.Days.Where(d => d.IsSelected).Select(d => d.Day).ToArray());
		}

		[Fact]
		public void Draft_ARangeCanCrossAMonth()
		{
			var draft = Draft(new DateOnly(2024, 5, 30));
			draft.IsReportsOnly = true;
			draft.PickDay(30);
			draft.MonthIndex = 5; // June
			draft.PickDay(2);
			Assert.Equal(new DateOnly(2024, 5, 30), draft.RangeFirst);
			Assert.Equal(new DateOnly(2024, 6, 2), draft.RangeLast);
		}

		[Fact]
		public void Draft_PresetRange_OpensOnTheLoadedRange()
		{
			var draft = Draft(new DateOnly(2020, 1, 1));
			draft.PresetRange(May3, May3.AddDays(10));
			draft.PresetShow(true);
			Assert.Equal(May3, draft.RangeFirst);
			Assert.Equal(May3.AddDays(6), draft.RangeLast);
			Assert.Equal(4, draft.MonthIndex); // May shows
			Assert.Contains("reports only", draft.Summary);
		}

		// ===== A range file's own day per report =====

		[Fact]
		public void Popup_ReadsTheReportsOwnDay_OverTheFilesDay()
		{
			var withDay = new Dictionary<string, object> { ["kind"] = "torn", ["time"] = "2014", ["loc"] = "Moore", ["day"] = "2024-05-06" };
			var without = new Dictionary<string, object> { ["kind"] = "torn", ["time"] = "2014", ["loc"] = "Moore" };

			var fromRange = StormReportPopup.For(withDay, May3);
			var fromDay = StormReportPopup.For(without, new DateOnly(2024, 5, 6));
			Assert.Equal(fromDay.Facts.Select(f => f.Text), fromRange.Facts.Select(f => f.Text));
		}

		[Fact]
		public void RangeFile_IsNamedForItsDays()
		{
			Assert.Equal("reports-v2-range-20240503-20240509.geojson", StormReportService.RangeCacheName(May3, May3.AddDays(6)));
		}

		// The SPC-only file drawn before IEM's remarks land is never the day's cache: a run cut short refetches the day.
		[Fact]
		public void APartialDayFile_IsNotTheDaysCache()
		{
			Assert.NotEqual(StormReportService.CacheName(May3), StormReportService.PartialName(May3));
			Assert.EndsWith(".geojson", StormReportService.PartialName(May3));
		}

		// ===== Step 2: "Load radar here" on a report's card =====

		private static void SetPickers(RadarViewModel radar, int hour)
		{
			radar.PastEventDate = new DateTimeOffset(2024, 5, 6, 0, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2024, 5, 6)));
			radar.PastEventTime = new TimeSpan(hour, 0, 0);
			radar.PastEventDurationIndex = 3;
		}

		[Fact]
		public async Task AKeptLoad_KeepsTheRange_UnderTheRadar()
		{
			var radar = NewRadar();
			var span = new PastCastSpan(radar);
			span.LoadReportsOnly(May3, May3.AddDays(6));
			SetPickers(radar, 17);

			span.KeepRangeThroughNextRadarLoad();
			Assert.True(await radar.LoadSelectedPastEventAsync());

			Assert.False(span.IsReportsOnly); // the radar is loaded: the rows and the alerts follow it
			Assert.True(span.HasRange);
			Assert.True(span.IsRangeUnderRadar);
			Assert.Equal(May3, span.RangeFirstDay);
			Assert.Equal(May3.AddDays(6), span.RangeLastDay);
			Assert.Null(span.FirstDay);
			Assert.Equal(radar.LoadedReplayStartUtc, span.StartUtc);
			Assert.Equal("Radar + reports", span.ModeText);
			Assert.StartsWith("Reports ", span.KeptRangeText);
			Assert.Equal(string.Empty, span.RadarHint);
		}

		[Fact]
		public async Task AKeptRange_SurvivesTheSameWindowAgain_AndGoesWithAnotherWindow()
		{
			var radar = NewRadar();
			var span = new PastCastSpan(radar);
			span.LoadReportsOnly(May3, May3.AddDays(6));
			SetPickers(radar, 17);
			span.KeepRangeThroughNextRadarLoad();
			Assert.True(await radar.LoadSelectedPastEventAsync());

			// The same window loads again (another site clicked on the map): kept.
			Assert.True(await radar.LoadSelectedPastEventAsync());
			Assert.True(span.HasRange);

			// A different window (Change timeframe): the radar wins, the range goes.
			SetPickers(radar, 20);
			Assert.True(await radar.LoadSelectedPastEventAsync());
			Assert.False(span.HasRange);
			Assert.Equal(string.Empty, span.KeptRangeText);
		}

		[Fact]
		public async Task ACancelledKeep_LetsTheNextLoadReplaceTheRange()
		{
			var radar = NewRadar();
			var span = new PastCastSpan(radar);
			span.LoadReportsOnly(May3, May3.AddDays(2));
			span.KeepRangeThroughNextRadarLoad();
			span.CancelKeepRange();
			SetPickers(radar, 17);
			Assert.True(await radar.LoadSelectedPastEventAsync());
			Assert.False(span.HasRange);
		}

		[Fact]
		public void TheRadarHint_PointsAtTheReportCard()
		{
			var span = new PastCastSpan(NewRadar());
			span.LoadReportsOnly(May3, May3);
			Assert.Contains("Load radar here", span.RadarHint);
		}

		[Theory]
		[InlineData(14, 14, 13, 0)]  // 13:14 rounds to 13:00
		[InlineData(14, 50, 14, 0)]  // 13:50 rounds to 14:00
		[InlineData(0, 20, 23, 30)]  // crosses back over midnight UTC
		public void ReportRadarWindow_IsTwoHours_CentredOnTheReport_OnTheHalfHour(int h, int m, int startH, int startM)
		{
			var report = new DateTimeOffset(2024, 5, 6, h, m, 0, TimeSpan.Zero);
			var (start, index) = MapViewModel.ReportRadarWindow(report);
			Assert.Equal(startH, start.UtcDateTime.Hour);
			Assert.Equal(startM, start.UtcDateTime.Minute);
			Assert.Equal(120, Minutes[index]);
			Assert.InRange(report, start, start.AddMinutes(120));
		}

		[Fact]
		public void NearestRadar_PicksTheClosestWorkingWsr88d()
		{
			var when = new DateTimeOffset(2024, 5, 6, 20, 0, 0, TimeSpan.Zero);
			var options = new[]
			{
				new RadarOption("None", null),
				new RadarOption("KTLX", new RadarSite("KTLX", "Oklahoma City", 35.333, -97.278)),
				new RadarOption("KINX", new RadarSite("KINX", "Tulsa", 36.175, -95.564)),
				new RadarOption("TOKC", new RadarSite("TOKC", "TDWR OKC", 35.276, -97.510, RadarSiteClass.Tdwr)),
				new RadarOption("KOLD", new RadarSite("KOLD", "Retired", 35.30, -97.40, RetiredOn: new DateOnly(2010, 1, 1))),
			};
			// Moore, OK: the TDWR and the retired site are closer, but only a working WSR-88D is picked.
			Assert.Equal("KTLX", MapViewModel.NearestRadar(options, 35.34, -97.49, when)?.Site?.Id);
		}

		[Fact]
		public void Draft_PresetRadarWindow_OpensOnRadarAtThatDayAndTime()
		{
			var draft = Draft(new DateOnly(2020, 1, 1));
			draft.PresetRange(May3, May3.AddDays(6));
			draft.PresetShow(true);
			draft.PresetRadarWindow(new DateOnly(2024, 5, 6), 13 * 60 + 30, 3);

			Assert.True(draft.IsRadar);
			Assert.Equal(new DateOnly(2024, 5, 6), draft.Date);
			Assert.Equal(13 * 60 + 30, draft.StartMinutes);
			Assert.Equal(120, draft.DurationMinutes);
			Assert.Equal(May3, draft.RangeFirst); // the range is still there for the switch
		}

		[Fact]
		public void MomentOf_ReadsTheReportsOwnDay()
		{
			var withDay = new Dictionary<string, object> { ["kind"] = "torn", ["time"] = "2014", ["day"] = "2024-05-06" };
			Assert.Equal(new DateTimeOffset(2024, 5, 6, 20, 14, 0, TimeSpan.Zero), StormReportPopup.MomentOf(withDay, May3));
			var early = new Dictionary<string, object> { ["kind"] = "torn", ["time"] = "0130" };
			Assert.Equal(new DateTimeOffset(2024, 5, 4, 1, 30, 0, TimeSpan.Zero), StormReportPopup.MomentOf(early, May3));
			Assert.Null(StormReportPopup.MomentOf(early, null));
		}
	}
}
