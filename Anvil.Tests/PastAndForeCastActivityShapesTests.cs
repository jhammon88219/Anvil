using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>What DragDock leaves for the view: a section's height less 33, a strip's width less 25.</summary>
	public class PastAndForeCastActivityShapesTests
	{
		[Theory]
		[InlineData(70, PastCastActivityShape.OneLine)]
		[InlineData(94, PastCastActivityShape.OneLine)]
		[InlineData(96, PastCastActivityShape.TwoLines)]
		[InlineData(151, PastCastActivityShape.TwoLines)]
		[InlineData(153, PastCastActivityShape.Table)]
		[InlineData(900, PastCastActivityShape.Table)]
		public void Pastcast_shows_more_with_height(double height, PastCastActivityShape shape)
		{
			Assert.Equal(shape, PastCastActivityShapes.For(height - 33, false));
			Assert.Equal(PastCastActivityShape.Strip, PastCastActivityShapes.For(height - 33, true));
		}

		[Fact]
		public void The_event_is_beside_the_line_unless_it_has_its_own_or_there_is_no_room()
		{
			Assert.True(PastCastActivityShapes.HasEventBeside(PastCastActivityShape.Strip, 380 - 25));
			Assert.True(PastCastActivityShapes.HasEventBeside(PastCastActivityShape.Table, 380 - 2));
			Assert.False(PastCastActivityShapes.HasEventBeside(PastCastActivityShape.TwoLines, 1000));
			Assert.False(PastCastActivityShapes.HasEventBeside(PastCastActivityShape.Strip, 299));
		}

		[Theory]
		[InlineData(70, ForeCastActivityShape.OneLine)]
		[InlineData(94, ForeCastActivityShape.OneLine)]
		[InlineData(96, ForeCastActivityShape.TwoLines)]
		[InlineData(900, ForeCastActivityShape.TwoLines)]
		public void Forecast_with_one_feed_has_no_table(double height, ForeCastActivityShape shape)
		{
			Assert.Equal(shape, ForeCastActivityShapes.For(388, height - 33, false, 1));
			Assert.Equal(ForeCastActivityShape.Wide, ForeCastActivityShapes.For(1134, height - 33, false, 1));
		}

		[Theory]
		[InlineData(2, 182, ForeCastActivityShape.TwoLines)]
		[InlineData(2, 184, ForeCastActivityShape.Table)]
		[InlineData(3, 208, ForeCastActivityShape.TwoLines)]
		[InlineData(3, 210, ForeCastActivityShape.Table)]
		public void Forecast_with_more_feeds_has_a_table_where_all_of_it_fits(int feeds, double height, ForeCastActivityShape shape) =>
			Assert.Equal(shape, ForeCastActivityShapes.For(388, height - 33, false, feeds));

		[Theory]
		[InlineData(380, ForeCastActivityShape.Strip)]
		[InlineData(639, ForeCastActivityShape.Strip)]
		[InlineData(640, ForeCastActivityShape.StripWide)]
		public void A_forecast_strip_shows_more_with_width(double width, ForeCastActivityShape shape)
		{
			Assert.Equal(shape, ForeCastActivityShapes.For(width - 25, 38, true, 1));
			Assert.Equal(shape, ForeCastActivityShapes.For(width - 25, 67, true, 2));
		}
	}
}
