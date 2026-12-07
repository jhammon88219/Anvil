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
				Null<ILevel2RadarService>.Create(), svc, null);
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

		[Fact]
		public void Draft_ASecondClickPastSevenDays_StartsANewRange()
		{
			var draft = Draft(May3);
			draft.IsReportsOnly = true;
			draft.PickDay(1);
			draft.PickDay(8); // 8 days: too long
			Assert.Equal(new DateOnly(2024, 5, 8), draft.RangeFirst);
			Assert.Equal(new DateOnly(2024, 5, 8), draft.RangeLast);

			draft.PickDay(14); // 7 days: fine
			Assert.Equal(7, draft.RangeDays);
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
	}
}
