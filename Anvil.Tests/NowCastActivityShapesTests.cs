using Anvil.Models;
using DragDock;
using Xunit;
using static Anvil.Models.NowCastActivityShape;

namespace Anvil.Tests
{
	/// <summary>Sizes are whole sections' and strips'.</summary>
	public class NowCastActivityShapesTests
	{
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
			Assert.Equal(shape, NowCastActivityShapes.For(DockViewSize.In(DockShape.Section, 390, height)));
			Assert.Equal(shape, NowCastActivityShapes.For(DockViewSize.In(DockShape.Section, 1136, height))); // at any width
		}

		[Theory]
		[InlineData(240, Strip)]
		[InlineData(639, Strip)]
		[InlineData(640, StripWide)]
		[InlineData(759, StripWide)]
		[InlineData(760, StripWidest)]
		public void A_strip_shows_more_with_width(double width, NowCastActivityShape shape)
		{
			Assert.Equal(shape, NowCastActivityShapes.For(DockViewSize.In(DockShape.Strip, width, 40)));
			Assert.Equal(shape, NowCastActivityShapes.For(DockViewSize.In(DockShape.Strip, width, 69))); // one line up to the title
		}

		[Theory]
		[InlineData(339, false)]
		[InlineData(340, true)]
		public void The_arrows_go_when_the_line_needs_the_room(double width, bool shown) =>
			Assert.Equal(shown, NowCastActivityShapes.HasArrows(DockViewSize.In(DockShape.Strip, width, 40).Width));
	}
}
