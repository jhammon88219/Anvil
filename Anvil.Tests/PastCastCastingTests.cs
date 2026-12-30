using System;
using Anvil.Models;
using DragDock;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>PastCast's Casting section: which form a size takes, and its words in the low forms.</summary>
	public class PastCastCastingTests
	{
		private static PastCastCastingShape Section(double width, double height, PastCastCastingFace face = PastCastCastingFace.Event) =>
			PastCastCastingShapes.For(DockViewSize.In(DockShape.Section, width, height), face);

		private static PastCastCastingShape Strip(double width, double height = 40) =>
			PastCastCastingShapes.For(DockViewSize.In(DockShape.Strip, width, height), PastCastCastingFace.Event);

		[Theory]
		[InlineData(70, PastCastCastingShape.OneLine)]
		[InlineData(94, PastCastCastingShape.OneLine)]
		[InlineData(96, PastCastCastingShape.TwoLines)]
		[InlineData(124, PastCastCastingShape.TwoLines)]
		[InlineData(126, PastCastCastingShape.Named)]
		[InlineData(158, PastCastCastingShape.Named)]
		[InlineData(160, PastCastCastingShape.Card)]
		[InlineData(900, PastCastCastingShape.Card)]
		public void It_shows_more_with_height(double height, PastCastCastingShape shape)
		{
			Assert.Equal(shape, Section(380, height));
			Assert.Equal(shape, Section(380, height, PastCastCastingFace.Failed));
		}

		[Theory]
		[InlineData(70, PastCastCastingShape.OneLine)]
		[InlineData(158, PastCastCastingShape.OneLine)]
		[InlineData(160, PastCastCastingShape.Card)]
		public void With_nothing_loaded_one_line_is_enough_until_the_card(double height, PastCastCastingShape shape) =>
			Assert.Equal(shape, Section(380, height, PastCastCastingFace.Nothing));

		[Fact]
		public void A_wide_one_says_it_all_on_one_line()
		{
			Assert.Equal(PastCastCastingShape.Strip, Strip(380));
			Assert.Equal(PastCastCastingShape.Strip, Strip(798));
			Assert.Equal(PastCastCastingShape.StripWide, Strip(800));
			Assert.Equal(PastCastCastingShape.OneLine, Section(775, 70));
			Assert.Equal(PastCastCastingShape.Wide, Section(777, 70)); // its view is as wide as that strip's
			Assert.Equal(PastCastCastingShape.Wide, Section(900, 70));
			Assert.Equal(PastCastCastingShape.Wide, Section(900, 126));
			Assert.Equal(PastCastCastingShape.Card, Section(900, 160));
		}

		[Theory]
		[InlineData(PastCastCastingShape.Strip, 380 - 25, PastCastCastingFace.Nothing, true)]
		[InlineData(PastCastCastingShape.OneLine, 380 - 2, PastCastCastingFace.Nothing, true)]
		[InlineData(PastCastCastingShape.OneLine, 350, PastCastCastingFace.Nothing, false)]
		[InlineData(PastCastCastingShape.Strip, 340, PastCastCastingFace.Nothing, false)]
		[InlineData(PastCastCastingShape.Strip, 380 - 25, PastCastCastingFace.Event, false)]
		[InlineData(PastCastCastingShape.TwoLines, 380 - 2, PastCastCastingFace.Event, false)]
		[InlineData(PastCastCastingShape.Named, 280, PastCastCastingFace.Event, true)]
		[InlineData(PastCastCastingShape.StripWide, 775, PastCastCastingFace.Failed, true)]
		public void The_choices_are_named_where_there_is_room(PastCastCastingShape shape, double width, PastCastCastingFace face, bool named) =>
			Assert.Equal(named, PastCastCastingShapes.HasChoiceNames(shape, width, face));

		// ===== The words =====

		private static readonly PastCastCastingFacts ElReno = new(HasWindow: true, EventName: "El Reno, OK", Day: "May 31, 2013",
			Times: "5:30 to 7:30 PM", Length: "2 hours", Count: "27", Caption: "frames loaded", Site: "KTLX");

		[Fact]
		public void An_event_has_its_day_beside_it_and_its_times_under_it()
		{
			var w = PastCastCastingWords.For(ElReno);
			Assert.Equal(PastCastCastingFace.Event, w.Face);
			Assert.Equal("El Reno, OK", w.Title);
			Assert.Equal("May 31, 2013", w.Detail);
			Assert.Equal("May 31, 2013 · 5:30 to 7:30 PM · 2 hours", w.AllDetail);
			Assert.Equal("27 frames loaded · KTLX", w.Count + w.Caption + w.Site);
			Assert.Equal("5:30 to 7:30 PM · 27 frames · KTLX", w.Second + w.Site);
			Assert.Equal("27 frames · KTLX", w.ShortSecond + w.Site);
		}

		[Fact]
		public void Your_own_timeframe_is_its_day_and_says_its_times_once()
		{
			var w = PastCastCastingWords.For(ElReno with { EventName = "" });
			Assert.Equal(PastCastCastingFace.Own, w.Face);
			Assert.Equal("May 31, 2013", w.Title);
			Assert.Equal("5:30 to 7:30 PM", w.Detail);
			Assert.Equal("5:30 to 7:30 PM · 2 hours", w.AllDetail);
			Assert.Equal("2 hours · 27 frames · KTLX", w.Second + w.Site);
		}

		[Fact]
		public void Without_frames_the_loads_own_words_stand_there()
		{
			var w = PastCastCastingWords.For(ElReno with { Count = "", Caption = "Select a site", Site = "" });
			Assert.Equal("5:30 to 7:30 PM · Select a site", w.Second);
			Assert.Equal("Select a site", w.Count + w.Caption);
			Assert.Equal("27 frames · ", PastCastCastingWords.For(ElReno with { Caption = "frames, span shortened" }).ShortSecond);
		}

		[Fact]
		public void A_failed_load_wins_and_has_a_short_form()
		{
			var w = PastCastCastingWords.For(ElReno with { Error = "No KTLX data for timeframe" });
			Assert.Equal(PastCastCastingFace.Failed, w.Face);
			Assert.Equal("No KTLX data for timeframe", w.Title);
			Assert.Equal("No KTLX data", w.ShortTitle);
			Assert.Equal(string.Empty, w.Site);
			Assert.Equal("Load failed", PastCastCastingWords.For(new(Error: "Couldn't reach the radar archive")).ShortTitle);
		}

		[Fact]
		public void Reports_only_and_nothing()
		{
			var reports = PastCastCastingWords.For(new(IsReportsOnly: true, Days: "May 27 to 31, 2013"));
			Assert.Equal(PastCastCastingFace.Reports, reports.Face);
			Assert.Equal("May 27 to 31, 2013", reports.Title);
			Assert.Equal("Reports only", reports.Detail);
			Assert.Equal("No radar loaded", reports.Second);

			var nothing = PastCastCastingWords.For(new());
			Assert.Equal(PastCastCastingFace.Nothing, nothing.Face);
			Assert.Equal("Nothing yet", nothing.ShortTitle);
		}

		// ===== Over the real view models =====

		private static readonly DateOnly May30 = new(2013, 5, 30);

		[Fact]
		public void It_follows_the_timeframe_from_load_to_clear()
		{
			var map = PastCastTimeframeLoadTests.NewMap();
			Assert.Equal(PastCastCastingFace.Nothing, map.Casting.Words.Face);
			Assert.Equal("Own timeframe", map.Casting.TimeframeChoice);
			Assert.False(map.Casting.CanClear);

			map.Radar.PastEventDate = new DateTimeOffset(2013, 5, 31, 0, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2013, 5, 31)));
			map.Radar.PastEventTime = new TimeSpan(17, 30, 0);
			map.Radar.PastEventDurationIndex = 3; // 2 hours
			map.Radar.MarkReplayWindowLoaded();
			map.Radar.SetReplayReadout(count: "27", caption: "frames loaded", site: "KTLX");
			Assert.Equal("May 31, 2013", map.Casting.Words.Title);
			Assert.Equal("5:30 to 7:30 PM · 2 hours", map.Casting.Words.AllDetail);
			Assert.Equal("KTLX", map.Casting.Words.Site);
			Assert.Equal("New timeframe", map.Casting.TimeframeChoice);
			Assert.True(map.Casting.CanClear);
			Assert.False(map.Casting.CanLoadAgain);

			map.Radar.MarkReplayIncomplete(); // Cancel load kept part of it
			Assert.True(map.Casting.CanLoadAgain);

			map.ClearPastCastTimeframe();
			Assert.Equal(PastCastCastingFace.Nothing, map.Casting.Words.Face);
			Assert.False(map.Casting.CanLoadAgain);
		}

		[Fact]
		public void A_range_of_days_takes_the_place_of_a_failed_load()
		{
			var map = PastCastTimeframeLoadTests.NewMap();
			map.Radar.SetReplayReadout(error: "No KTLX data for timeframe");
			Assert.Equal(PastCastCastingFace.Failed, map.Casting.Words.Face);
			Assert.True(map.Casting.CanLoadAgain);

			map.LoadReportsOnly(May30, May30.AddDays(3));
			Assert.Equal("May 30 to Jun 2, 2013", map.Casting.Words.Title);
			Assert.False(map.Casting.CanLoadAgain);
			Assert.True(map.Casting.CanClear);
			map.LoadReportsOnly(May30.AddDays(-3), May30.AddDays(1));
			Assert.Equal("May 27 to 31, 2013", map.Casting.Words.Title);
			map.LoadReportsOnly(May30, May30);
			Assert.Equal("May 30, 2013", map.Casting.Words.Title);
		}

		[Fact]
		public void The_section_can_get_as_low_as_a_strip_but_is_never_a_column()
		{
			var compact = PastCastTimeframeLoadTests.NewMap().PastCastCastingDock.Compact!;
			Assert.Equal((40, 70, 0), (compact.Thickness, compact.TitleFromHeight, compact.TitleFromWidth));
		}
	}
}
