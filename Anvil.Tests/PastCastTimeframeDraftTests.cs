using System;
using Anvil.Models;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>The PastCast Timeframe window's draft: every part is held apart, and nothing moves another part.</summary>
	public class PastCastTimeframeDraftTests
	{
		private static readonly int[] Minutes = { 30, 60, 120, 180, 360, 720 };
		private static readonly string[] Labels = { "30m", "1h", "2h", "3h", "6h", "12h" };
		private static readonly DateOnly Min = new(1991, 6, 1);
		private static readonly DateOnly Max = new(2026, 12, 7);

		private static PastCastTimeframeDraft Draft(DateOnly date, int start = 22 * 60 + 30, int duration = 2) =>
			new(Min, Max, date, start, duration, Minutes, Labels, UnitSet.Default);

		[Fact]
		public void ChangingTheYearKeepsMonthDayAndTimes()
		{
			var d = Draft(new DateOnly(2024, 5, 6));
			d.YearIndex = 2013 - Min.Year;
			Assert.Equal(new DateOnly(2013, 5, 6), d.Date);
			Assert.Equal(22 * 60 + 30, d.StartMinutes);
			Assert.Equal(2, d.DurationIndex);
		}

		[Fact]
		public void MinusOneFromAComboBoxIsIgnored()
		{
			var d = Draft(new DateOnly(2024, 5, 6));
			d.YearIndex = -1;
			d.MonthIndex = -1;
			d.StartIndex = -1;
			d.DurationIndex = -1;
			Assert.Equal(new DateOnly(2024, 5, 6), d.Date);
			Assert.Equal(22 * 60 + 30, d.StartMinutes);
			Assert.Equal(2, d.DurationIndex);
		}

		[Fact]
		public void AShortMonthShortensTheDayButRemembersIt()
		{
			var d = Draft(new DateOnly(2024, 5, 31));
			d.MonthIndex = 5; // June
			Assert.Equal(new DateOnly(2024, 6, 30), d.Date);
			Assert.NotEqual(string.Empty, d.DayNote);
			d.MonthIndex = 6; // July
			Assert.Equal(new DateOnly(2024, 7, 31), d.Date);
			Assert.Equal(string.Empty, d.DayNote);
		}

		[Fact]
		public void DatesStayInsideTheArchive()
		{
			var d = Draft(new DateOnly(2026, 12, 1));
			d.MonthIndex = 11;
			d.PickDay(31);
			Assert.Equal(Max, d.Date);
			Assert.NotEqual(string.Empty, d.DayNote);
		}

		[Fact]
		public void TheEndPickHoldsWhenTheStartMoves()
		{
			var d = Draft(new DateOnly(2024, 5, 6));
			var endChoice = d.EndChoices[2];
			d.StartMinutes = 18 * 60;
			Assert.Equal(2, d.DurationIndex);
			Assert.Same(endChoice, d.EndChoices[2]);
			Assert.DoesNotContain("next day", endChoice.Label);
			d.StartMinutes = 23 * 60;
			Assert.Contains("next day", endChoice.Label);
			Assert.True(d.RunsPastMidnight);
		}

		[Fact]
		public void TheStripPartsAddUpToTheDay()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 10 * 60, duration: 2);
			Assert.Equal(PastCastTimeframeDraft.DayMinutes, d.StripLead + d.StripBar + d.StripTail);
			d.StartMinutes = 23 * 60; // runs past midnight: the bar is cut at the edge
			Assert.Equal(PastCastTimeframeDraft.DayMinutes, d.StripLead + d.StripBar + d.StripTail);
			Assert.Equal(60, d.StripBar);
		}

		[Fact]
		public void MoveStartToSnapsAndStaysInTheDay()
		{
			var d = Draft(new DateOnly(2024, 5, 6));
			d.MoveStartTo(0.5 + 2.0 / PastCastTimeframeDraft.DayMinutes); // 12:02 PM
			Assert.Equal(12 * 60, d.StartMinutes);
			d.MoveStartTo(-0.3);
			Assert.Equal(0, d.StartMinutes);
			d.MoveStartTo(1.4);
			Assert.Equal(PastCastTimeframeDraft.DayMinutes - PastCastTimeframeDraft.StepMinutes, d.StartMinutes);
		}

		[Fact]
		public void StartTimesComeInHalfHours()
		{
			var d = Draft(new DateOnly(2024, 5, 6));
			Assert.Equal(48, d.StartOptions.Count);
			d.MoveStartTo(10.0 / 24 + 20.0 / PastCastTimeframeDraft.DayMinutes); // 10:20 AM
			Assert.Equal(10 * 60 + 30, d.StartMinutes);
		}

		[Fact]
		public void AmAndPmAreSplitForTheirOwnColours()
		{
			var am = new PastCastClockTime("11:30", "AM", false);
			var pm = new PastCastClockTime("12:00", "PM", true);
			Assert.Equal(" AM", am.AmText);
			Assert.Equal(string.Empty, am.PmText);
			Assert.Equal(string.Empty, pm.AmText);
			Assert.Equal(" PM", pm.PmText);
			Assert.Equal("12:00 PM", pm.ToString());
			Assert.Equal(string.Empty, new PastCastClockTime("13:00", string.Empty, false).AmText); // 24-hour clock
		}

		[Fact]
		public void AnOffGridStartIsKeptExactly()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 22 * 60 + 32);
			Assert.Equal(22 * 60 + 32, d.StartMinutes);
			Assert.Equal((22 * 60 + 30) / PastCastTimeframeDraft.StepMinutes, d.StartIndex);
		}

		[Fact]
		public void DaysStartOnTheRightWeekday()
		{
			var d = Draft(new DateOnly(2024, 5, 6)); // May 1, 2024 was a Wednesday
			var days = d.Days;
			Assert.Equal(3, days.TakeWhileBlank());
			Assert.Equal(3 + 31, days.Count);
			Assert.True(days[3 + 5].IsSelected);
		}
	}

	internal static class PastCastTimeframeDayListExtensions
	{
		public static int TakeWhileBlank(this System.Collections.Generic.IReadOnlyList<PastCastTimeframeDay> days)
		{
			var n = 0;
			while (n < days.Count && days[n].IsBlank) n++;
			return n;
		}
	}
}
