using System;
using System.Globalization;
using System.Linq;
using Anvil.Models;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>The PastCast Timeframe window's draft: every part is held apart, and nothing moves another part.</summary>
	public class PastCastTimeframeDraftTests
	{
		// The radar's table: every half hour, 30 min to 12 h. Index 3 = 2 hours.
		private static readonly int[] Minutes = RadarViewModel.PastEventMinutesByIndex;
		private static readonly string[] Labels = Minutes.Select(m => m + "m").ToArray();
		private static readonly DateOnly Min = new(1991, 6, 1);
		private static readonly DateOnly Max = new(2026, 12, 7);

		private static PastCastTimeframeDraft Draft(DateOnly date, int start = 22 * 60 + 30, int duration = 2, int frameCap = int.MaxValue) =>
			new(Min, Max, date, start, duration, Minutes, Labels, UnitSet.Default, frameCap);

		[Fact]
		public void TheLengthTableIsEveryHalfHour()
		{
			Assert.Equal(24, Minutes.Length);
			Assert.Equal(30, Minutes[0]);
			Assert.Equal(720, Minutes[^1]);
			Assert.All(Minutes.Zip(Minutes.Skip(1)), p => Assert.Equal(30, p.Second - p.First));
		}

		[Fact]
		public void DraggingTheStartHandleKeepsTheEnd()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 18 * 60, duration: 3); // 6 PM to 8 PM
			d.DragStartTo(16 * 60 + 40); // snaps to 4:30 PM
			Assert.Equal(16 * 60 + 30, d.StartMinutes);
			Assert.Equal(210, d.DurationMinutes);
			d.DragStartTo(20 * 60); // past the end: stops 30 min before it
			Assert.Equal(19 * 60 + 30, d.StartMinutes);
			Assert.Equal(30, d.DurationMinutes);
			d.DragStartTo(0); // more than 12 h back: stops at 12 h
			Assert.Equal(8 * 60, d.StartMinutes);
			Assert.Equal(720, d.DurationMinutes);
		}

		[Fact]
		public void DraggingTheEndHandleKeepsTheStartAndCanCrossMidnight()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 22 * 60, duration: 3);
			d.DragEndTo(25 * 60 + 10); // 1:10 AM next day, snaps to 1:00 AM
			Assert.Equal(22 * 60, d.StartMinutes);
			Assert.Equal(180, d.DurationMinutes);
			Assert.True(d.RunsPastMidnight);
			Assert.Equal(" (next day)", d.NextDayText);
			d.DragEndTo(PastCastTimeframeDraft.SpanMinutes); // past 12 h: stops at 12 h
			Assert.Equal(720, d.DurationMinutes);
			d.DragEndTo(0); // before the start: 30 min
			Assert.Equal(30, d.DurationMinutes);
		}

		[Fact]
		public void FreePositionsFollowThePointerWithinTheDragLimits()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 18 * 60, duration: 3); // 6 PM to 8 PM
			Assert.Equal(16 * 60 + 40, d.FreeStart(16 * 60 + 40)); // not snapped
			Assert.Equal(19 * 60 + 30, d.FreeStart(20 * 60));      // stops 30 min before the end
			Assert.Equal(8 * 60, d.FreeStart(0));                  // stops at 12 h
			Assert.Equal(21 * 60 + 10, d.FreeEnd(21 * 60 + 10));
			Assert.Equal(18 * 60 + 30, d.FreeEnd(0));              // 30 min after the start
			Assert.Equal(30 * 60, d.FreeEnd(PastCastTimeframeDraft.SpanMinutes)); // 12 h
			Assert.Equal(0, d.FreeWindowStart(-50));
			Assert.Equal(23 * 60 + 30, d.FreeWindowStart(30 * 60));
			Assert.Equal(18 * 60, d.StartMinutes);                 // none of them moves the value
			Assert.Equal(120, d.DurationMinutes);
		}

		[Fact]
		public void TheEndPickerAndTheStripAreOneValue()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 10 * 60, duration: 3);
			d.DurationIndex = 11; // 6 hours, from the End picker
			Assert.Equal((10 * 60 + 360) / (double)PastCastTimeframeDraft.SpanMinutes, d.EndFraction, 6);
			d.DragEndTo(13 * 60); // from the strip
			Assert.Equal(5, d.DurationIndex); // 3 hours: the picker follows
		}

		[Fact]
		public void TheLongNoteAndHatchStartPastThreeHours()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 12 * 60, duration: 5); // 3 h
			Assert.False(d.IsLong);
			Assert.Equal(d.EndFraction, d.LongFraction, 6);
			d.DurationIndex = 6; // 3 h 30 min
			Assert.True(d.IsLong);
			Assert.Equal((12 * 60 + 180) / (double)PastCastTimeframeDraft.SpanMinutes, d.LongFraction, 6);
		}

		[Fact]
		public void TheFrameEstimateIsCappedByTheMemoryBudget()
		{
			var d = Draft(new DateOnly(2024, 5, 6), start: 0, duration: 23, frameCap: 40); // 12 h
			Assert.Equal(40, d.FrameEstimate);
			Assert.StartsWith("About ", d.LoadEstimateText);
			Assert.Contains("Download", d.LoadSplitText);
		}

		[Fact]
		public void TheStripNamesBothDays()
		{
			var d = Draft(new DateOnly(2024, 5, 6)); // a Monday
			Assert.Equal(12, d.StripMarks.Count);
			Assert.Equal(new DateTime(2024, 5, 6).ToString("ddd MMM d", CultureInfo.CurrentCulture), d.StripDay);
			Assert.Equal(new DateTime(2024, 5, 7).ToString("ddd MMM d", CultureInfo.CurrentCulture), d.StripNextDay);
		}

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
		public void MovingTheWindowKeepsItsLengthAndStartsInTheDay()
		{
			var d = Draft(new DateOnly(2024, 5, 6), duration: 3);
			d.MoveWindowTo(12 * 60 + 2); // 12:02 PM
			Assert.Equal(12 * 60, d.StartMinutes);
			Assert.Equal(120, d.DurationMinutes);
			d.MoveWindowTo(-300);
			Assert.Equal(0, d.StartMinutes);
			d.MoveWindowTo(PastCastTimeframeDraft.SpanMinutes);
			Assert.Equal(PastCastTimeframeDraft.DayMinutes - PastCastTimeframeDraft.StepMinutes, d.StartMinutes);
			Assert.Equal(120, d.DurationMinutes);
		}

		[Fact]
		public void StartTimesComeInHalfHours()
		{
			var d = Draft(new DateOnly(2024, 5, 6));
			Assert.Equal(48, d.StartOptions.Count);
			d.MoveWindowTo(10 * 60 + 20); // 10:20 AM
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
