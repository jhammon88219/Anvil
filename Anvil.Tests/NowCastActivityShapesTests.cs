using Anvil.Models;
using Xunit;
using static Anvil.Models.NowCastActivityShape;

namespace Anvil.Tests
{
	public class NowCastActivityShapesTests
	{
		// What DragDock leaves for the view: a section has its frame's line at each side, a title row of 32 on top and a line at the foot.
		// A strip has its grip at the left end.
		[Theory]
		[InlineData(70, OneLine)]
		[InlineData(94, OneLine)]
		[InlineData(96, TwoLines)]
		[InlineData(120, TwoLines)]
		[InlineData(122, ThreeLines)]
		[InlineData(178, ThreeLines)]
		[InlineData(180, Table)]
		[InlineData(900, Table)]
		public void A_section_shows_more_with_height(double height, NowCastActivityShape shape)
		{
			Assert.Equal(shape, NowCastActivityShapes.For(390 - 2, height - 33, false));
			Assert.Equal(shape, NowCastActivityShapes.For(1136 - 2, height - 33, false)); // at any width
		}

		[Theory]
		[InlineData(240, Strip)]
		[InlineData(639, Strip)]
		[InlineData(640, StripWide)]
		[InlineData(759, StripWide)]
		[InlineData(760, StripWidest)]
		public void A_strip_shows_more_with_width(double width, NowCastActivityShape shape)
		{
			Assert.Equal(shape, NowCastActivityShapes.For(width - 25, 40 - 2, true));
			Assert.Equal(shape, NowCastActivityShapes.For(width - 25, 69 - 2, true)); // one line up to the title
		}

		[Theory]
		[InlineData(339, false)]
		[InlineData(340, true)]
		public void The_arrows_go_when_the_line_needs_the_room(double width, bool shown) =>
			Assert.Equal(shown, NowCastActivityShapes.HasArrows(width - 25));
	}
}
