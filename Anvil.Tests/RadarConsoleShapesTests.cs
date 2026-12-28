using Anvil.Models;
using Xunit;
using static Anvil.Models.RadarConsoleShape;

namespace Anvil.Tests
{
	public class RadarConsoleShapesTests
	{
		// What DragDock leaves for the view: a section has its frame's line at each side, a title row of 32 on top and a line at the foot.
		private static RadarConsoleShape Section(double width, double height) => RadarConsoleShapes.For(width - 2, height - 33, false);

		// A strip has its grip at the left end.
		private static RadarConsoleShape Strip(double width, double height = 40) => RadarConsoleShapes.For(width - 25, height - 2, true);

		[Theory]
		[InlineData(70, LineShort)]
		[InlineData(93, LineShort)]
		[InlineData(96, TwoRows)]
		[InlineData(117, TwoRows)]
		[InlineData(120, ThreeRows)]
		[InlineData(135, ThreeRows)]
		[InlineData(138, FourRows)]
		[InlineData(900, FourRows)]
		public void In_a_side_more_height_brings_more_rows(double height, RadarConsoleShape shape) => Assert.Equal(shape, Section(390, height));

		[Theory]
		[InlineData(70, LineLeast)]
		[InlineData(96, LineLeast)]
		[InlineData(120, NarrowThreeRows)]
		[InlineData(144, NarrowFourRows)]
		[InlineData(162, NarrowFiveRows)]
		public void A_narrow_one_gives_the_buttons_a_row_of_their_own(double height, RadarConsoleShape shape) => Assert.Equal(shape, Section(200, height));

		[Theory]
		[InlineData(319, NarrowFiveRows)]
		[InlineData(320, FourRows)]
		public void Narrow_is_under_320(double width, RadarConsoleShape shape) => Assert.Equal(shape, Section(width, 200));

		[Theory]
		[InlineData(240, LineLeast)]
		[InlineData(299, LineLeast)]
		[InlineData(300, LineShort)]
		[InlineData(599, LineShort)]
		[InlineData(600, Line)]
		[InlineData(1099, Line)]
		[InlineData(1100, LineWide)]
		[InlineData(1384, LineWide)]
		[InlineData(1385, LineWidest)]
		public void A_strip_shows_what_its_width_takes(double width, RadarConsoleShape shape) => Assert.Equal(shape, Strip(width));

		[Fact]
		public void A_strip_stays_one_line_up_to_the_title() => Assert.Equal(LineShort, Strip(390, 69));

		[Theory]
		[InlineData(96, Line)]       // everything two rows would show is on the line already
		[InlineData(120, ThreeRows)]
		public void A_wide_section_goes_from_one_line_to_three_rows(double height, RadarConsoleShape shape) => Assert.Equal(shape, Section(740, height));

		[Theory]
		[InlineData("12:36 PM \u2013 1:12 PM \u00B7 10 frames", "12:36 PM")]
		[InlineData("17:04Z \u2013 \u2014 \u00B7 10 frames", "17:04Z")]
		[InlineData("\u2014 \u2013 \u2014 \u00B7 10 frames", "")] // not known yet
		[InlineData("", "")]
		public void The_first_time_is_cut_from_the_loops_span(string span, string first) => Assert.Equal(first, RadarConsoleShapes.FirstTime(span));
	}
}
