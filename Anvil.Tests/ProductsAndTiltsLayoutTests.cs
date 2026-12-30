using Anvil.Models;
using DragDock;
using Xunit;
using static Anvil.Models.ProductsAndTiltsForm;

namespace Anvil.Tests
{
	/// <summary>What Products and Tilts shows at each size (canvas row 24).</summary>
	public class ProductsAndTiltsLayoutTests
	{
		// A whole section of this size, and a whole strip.
		private static ProductsAndTiltsLayout Section(int panes, double height, double width = 380) =>
			ProductsAndTiltsLayout.For(DockViewSize.In(DockShape.Section, width, height), panes);

		private static ProductsAndTiltsLayout Strip(int panes, double width, double height = 40) =>
			ProductsAndTiltsLayout.For(DockViewSize.In(DockShape.Strip, width, height), panes);

		[Theory]
		[InlineData(4, 70, Key, 4)]
		[InlineData(4, 98, Line, 2)]
		[InlineData(4, 96, Key, 4)]
		[InlineData(4, 162, Line, 1)]
		[InlineData(4, 160, Line, 2)]
		[InlineData(4, 218, Card, 1)]
		[InlineData(4, 217.6, Card, 1)] // a share that comes out a hair small
		[InlineData(4, 216, Line, 1)]
		[InlineData(2, 70, Line, 2)]
		[InlineData(2, 100, Line, 1)]
		[InlineData(2, 126, Card, 1)]
		[InlineData(1, 70, Line, 1)]
		[InlineData(1, 80, Card, 1)]
		public void In_a_side_the_rows_get_more_with_height(int panes, double height, ProductsAndTiltsForm form, int across)
		{
			var layout = Section(panes, height);
			Assert.Equal((form, across), (layout.Form, layout.Across));
		}

		[Fact]
		public void A_line_of_its_own_says_its_panes_name_and_two_by_two_only_the_mark()
		{
			Assert.True(Section(4, 164).IsNamed);
			Assert.False(Section(4, 100).IsNamed);
			Assert.False(Section(4, 164).HasScale);
		}

		[Fact]
		public void Wide_the_cards_go_side_by_side()
		{
			Assert.Equal((Card, 4), (Section(4, 80, 1136).Form, Section(4, 80, 1136).Across));
			Assert.Equal((Card, 2), (Section(2, 80, 640).Form, Section(2, 80, 640).Across));
			Assert.Equal((Card, 2), (Section(4, 126, 640).Form, Section(4, 126, 640).Across));
			Assert.Equal((Card, 4), (Section(4, 600, 1136).Form, Section(4, 600, 1136).Across));
		}

		[Fact]
		public void Wide_but_too_narrow_for_cards_in_a_row_it_never_loses_its_scales_with_height()
		{
			foreach (var height in new[] { 70, 80, 100, 124 })
				Assert.Equal(new ProductsAndTiltsLayout(Line, 4, IsNamed: true, HasScale: true), Section(4, height, 970));
			Assert.Equal((Card, 2), (Section(4, 126, 970).Form, Section(4, 126, 970).Across));
		}

		[Fact]
		public void A_strip_is_one_line_with_scales_from_960_wide()
		{
			var wide = Strip(4, 960);
			Assert.Equal(new ProductsAndTiltsLayout(Line, 4, IsNamed: true, HasScale: true), wide);
			Assert.Equal(wide, Strip(4, 1136, 69));
			Assert.False(Strip(4, 950).HasScale);
			Assert.Equal((Line, false), (Strip(4, 760).Form, Strip(4, 760).IsNamed));
			Assert.Equal(Key, Strip(4, 640).Form);
			Assert.Equal((Line, 1), (Strip(1, 200).Form, Strip(1, 200).Across));
			Assert.True(Strip(2, 1136).HasScale);
		}

		[Fact]
		public void In_a_side_a_strip_has_both_lists_for_two_panes_and_a_key_each_for_four()
		{
			Assert.Equal((Line, 2), (Strip(2, 380).Form, Strip(2, 380).Across));
			Assert.Equal((Key, true), (Strip(4, 380).Form, Strip(4, 380).HasTilt));
			Assert.Equal((Key, false), (Strip(4, 300).Form, Strip(4, 300).HasTilt)); // too narrow for "19.5°" too
			Assert.Equal(Key, Strip(2, 300).Form);
		}

		[Fact]
		public void Too_low_for_its_rows_it_still_shows_every_pane_in_one_line()
		{
			Assert.Equal((Key, 4), (Section(4, 40).Form, Section(4, 40).Across));
			Assert.Equal((Line, 1), (Section(1, 40).Form, Section(1, 40).Across));
			Assert.Equal((Line, 1), (Section(0, 70).Form, Section(0, 70).Across)); // before the panes are known
		}
	}
}
