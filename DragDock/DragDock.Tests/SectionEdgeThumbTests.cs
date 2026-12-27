namespace DragDock.Tests
{
	/// <summary>A section edge scroller's thumb: where it is, how long, and what dragging it does. The track is 200 unless a test says so.</summary>
	public class SectionEdgeThumbTests
	{
		private static SectionEdgeThumb Thumb(double view, double content, double offset, double track = 200, double least = 32) =>
			SectionEdgeThumb.For(track, view, content, offset, least);

		[Fact]
		public void The_thumb_is_as_much_of_the_track_as_the_view_shows_of_its_content() => Assert.Equal(50, Thumb(100, 400, 0).Length, 2);

		[Fact]
		public void It_goes_from_one_end_of_the_track_to_the_other()
		{
			Assert.Equal(0, Thumb(100, 400, 0).Start, 2);
			Assert.Equal(75, Thumb(100, 400, 150).Start, 2);
			Assert.Equal(150, Thumb(100, 400, 300).Start, 2);
		}

		[Theory]
		[InlineData(100, 100)]
		[InlineData(100, 60)]
		[InlineData(100, 100.4)]
		public void There_is_none_when_everything_fits(double view, double content) => Assert.False(Thumb(view, content, 0).Shows);

		[Theory]
		[InlineData(0, 100, 400)]
		[InlineData(200, 0, 400)]
		[InlineData(200, 100, 0)]
		[InlineData(200, double.NaN, 400)]
		public void There_is_none_before_anything_is_laid_out(double track, double view, double content) =>
			Assert.False(Thumb(view, content, 0, track).Shows);

		[Fact]
		public void A_very_long_list_still_leaves_something_to_grab()
		{
			var thumb = Thumb(100, 100000, 99900);
			Assert.Equal(32, thumb.Length, 2);
			Assert.Equal(168, thumb.Start, 2);
		}

		[Fact]
		public void In_a_very_low_section_it_can_still_move()
		{
			var thumb = Thumb(20, 2000, 0, track: 20);
			Assert.Equal(10, thumb.Length, 2);
			Assert.Equal(10, thumb.Travel, 2);
		}

		[Theory]
		[InlineData(-40, 0)]
		[InlineData(900, 150)]
		public void A_view_pulled_past_its_end_keeps_the_thumb_on_the_track(double offset, double start) =>
			Assert.Equal(start, Thumb(100, 400, offset).Start, 2);

		[Fact]
		public void Dragging_the_thumb_its_whole_way_scrolls_the_whole_content()
		{
			var thumb = Thumb(100, 400, 0);
			Assert.Equal(300, thumb.OffsetAfter(0, thumb.Travel), 2);
			Assert.Equal(0, thumb.OffsetAfter(300, -thumb.Travel), 2);
		}

		[Fact]
		public void The_thumb_stays_under_the_pointer()
		{
			var thumb = Thumb(100, 400, 60);
			var after = Thumb(100, 400, thumb.OffsetAfter(60, 25));
			Assert.Equal(thumb.Start + 25, after.Start, 2);
		}

		[Fact]
		public void Dragging_past_the_end_stops_at_the_end()
		{
			var thumb = Thumb(100, 400, 0);
			Assert.Equal(300, thumb.OffsetAfter(0, 1000), 2);
			Assert.Equal(0, thumb.OffsetAfter(0, -1000), 2);
		}
	}
}
