using System.Linq;
using Anvil.Models;
using DragDock;
using Xunit;
using static Anvil.Models.WarningCardsShape;

namespace Anvil.Tests
{
	public class WarningCardsLayoutTests
	{
		private static readonly int[] Usual = [2, 8, 1, 0, 0, 0, 0, 0, 0];
		private static readonly int[] Busy = [2, 8, 1, 0, 0, 0, 0, 0, 2]; // the last one too

		// A whole section of this size, and a whole strip, less the view's own margins.
		private static WarningCardsLayout Section(double width, double height, int[]? counts = null) =>
			For(DockViewSize.In(DockShape.Section, width, height), 2 * WarningCardsLayout.SectionSide, WarningCardsLayout.SectionFoot, counts);

		private static WarningCardsLayout Strip(double width, int[]? counts = null, double height = 40) =>
			For(DockViewSize.In(DockShape.Strip, width, height), WarningCardsLayout.StripLeft + WarningCardsLayout.StripRight, 0, counts);

		private static WarningCardsLayout For(DockViewSize view, double sides, double foot, int[]? counts) =>
			WarningCardsLayout.For(view.Width - sides, view.Height - foot, view.IsStrip, counts ?? Usual);

		private static int[] Shown(WarningCardsLayout layout) =>
			Enumerable.Range(0, layout.Slots.Count).Where(i => layout.Slots[i].IsShown).ToArray();

		private static int RowsInView(WarningCardsLayout layout, double sectionHeight) =>
			layout.Slots.Where(s => s.Y + s.Height <= sectionHeight - 38 + 0.01).Select(s => s.Y).Distinct().Count();

		[Theory]
		[InlineData(70, Counts)]
		[InlineData(120, Counts)]
		[InlineData(122, Lines)]
		[InlineData(217, Lines)]
		[InlineData(219, Cards)]
		public void The_height_picks_the_shape(double height, WarningCardsShape shape)
		{
			Assert.Equal(shape, Section(390, height).Shape);
			Assert.Equal(shape, Section(1136, height).Shape);
		}

		[Fact]
		public void A_strip_is_one_row_of_counts_whatever_its_height()
		{
			Assert.Equal([0, 1, 2], Shown(Strip(380)));
			Assert.Equal([0, 1, 2], Shown(Strip(380, height: 69)));
			Assert.All(Strip(380).Slots.Where(s => s.IsShown), s => Assert.Equal((6, 26), (s.Y, s.Height)));
			Assert.Equal(8, Shown(Strip(982)).Length);
			Assert.Equal(9, Shown(Strip(983)).Length);
		}

		[Fact]
		public void Counts_with_no_room_for_all_show_those_in_effect_first()
		{
			int[] last = [0, 0, 0, 0, 0, 0, 0, 0, 4];
			Assert.Equal([0, 1, 8], Shown(Strip(380, last)));
			Assert.Equal(0, Strip(380, last).Slots[8].X);
			Assert.Empty(Strip(380, last).Missing);

			// All nine at once keep their places.
			Assert.True(Strip(1136, last).Slots[8].X > Strip(1136, last).Slots[0].X);
		}

		[Fact]
		public void More_in_effect_than_fit_are_counted_and_nothing_overlaps()
		{
			var strip = Strip(380, Busy);
			Assert.Equal([0, 1, 2], Shown(strip));
			Assert.Equal([8], strip.Missing);
			Assert.True(strip.Slots.Where(s => s.IsShown).Max(s => s.X + s.Width) < strip.More.X);
			Assert.True(strip.Slots.Where(s => s.IsShown).Min(s => s.Width) >= 100);

			// Narrower, the "+2" takes a count's place.
			var narrow = Strip(360, Busy);
			Assert.Equal([0, 1], Shown(narrow));
			Assert.Equal([2, 8], narrow.Missing);
			Assert.False(Strip(380).More.IsShown);
		}

		[Fact]
		public void A_second_row_of_counts_comes_in_at_102()
		{
			Assert.Equal(3, Shown(Section(390, 100, Busy)).Length);
			var two = Section(390, 102, Busy);
			Assert.Equal([0, 1, 2, 3, 4, 8], Shown(two));
			Assert.Equal((0, 35), (two.Slots[8].X, two.Slots[8].Y));
			Assert.Empty(two.Missing);
		}

		[Fact]
		public void Lines_that_scroll_put_those_in_effect_on_top()
		{
			var lines = Section(390, 122, Busy);
			Assert.Equal(3 * 28, lines.Slots[8].Y, 3); // fourth
			Assert.Equal(4 * 28, lines.Slots[3].Y, 3);
			Assert.All(lines.Slots, s => Assert.False(s.IsDivided));

			// Two columns still scroll: they read across.
			var two = Section(720, 122, Busy);
			Assert.Equal((28, true), (two.Slots[8].Y, two.Slots[8].IsDivided));
		}

		[Fact]
		public void Wide_lines_are_all_in_view_in_their_own_places()
		{
			var wide = Section(1136, 122, Busy);
			Assert.Equal(84, wide.Height);
			Assert.Equal((0, 56), (wide.Slots[2].X, wide.Slots[2].Y));
			Assert.Equal(0, wide.Slots[3].Y);
			Assert.True(wide.Slots[3].X > 0 && wide.Slots[3].IsDivided);
			Assert.Equal(56, wide.Slots[8].Y);
			Assert.Equal(28, Section(1136, 200).Slots[0].Height); // room to spare is left empty
		}

		[Theory]
		[InlineData(219, 1)]
		[InlineData(303, 1)]
		[InlineData(304, 2)]
		[InlineData(440, 2)]
		[InlineData(441, 3)]
		[InlineData(900, 3)]
		public void Cards_get_another_row_as_soon_as_each_still_has_a_state_line(double height, int rows)
		{
			// 303 and 440 are within the px of slack, so a px less.
			var h = height is 303 or 440 ? height - 1 : height;
			var cards = Section(390, h);
			Assert.Equal(3, cards.Slots.Count(s => s.Y == 0));
			Assert.Equal(rows, RowsInView(cards, h));
			Assert.True(cards.Slots[0].Height >= WarningCardsLayout.CardHeight(1) - 1);
		}

		[Fact]
		public void Only_whole_rows_show_at_any_height()
		{
			foreach (var width in new[] { 240.0, 390, 720, 1136 })
			{
				for (var height = 122.0; height < 1000; height += 7)
				{
					var layout = Section(width, height);
					var view = height - 38;
					if (layout.Height <= view + 0.01) { continue; } // all of it shows
					Assert.DoesNotContain(layout.Slots, s => s.Y < view - 0.01 && s.Y + s.Height > view + 0.01);

					// Scrolled to its end, too: the last row's foot is the view's.
					var rows = (layout.Height - view) / layout.Pitch;
					Assert.Equal(System.Math.Round(rows), rows, 6);
				}
			}
		}

		[Theory]
		[InlineData(0, 0, 0)]
		[InlineData(20, 0, 1)]     // the smallest turn down moves a row
		[InlineData(100, 0, 1)]
		[InlineData(130, 0, 2)]
		[InlineData(180, 2, 1)]    // and up
		[InlineData(200.4, 2, 2)]  // on a row already
		[InlineData(199.6, 2, 2)]
		public void A_scroll_settles_on_the_next_row_the_way_it_went(double offset, int from, int row) =>
			Assert.Equal(row, WarningCardsLayout.SettledRow(offset, from, 100));

		[Fact]
		public void No_room_yet_is_no_error()
		{
			Assert.Equal(9, WarningCardsLayout.For(-40, -10, false, Usual).Slots.Count);
			Assert.Empty(WarningCardsLayout.For(300, 300, false, []).Slots);
			Assert.Empty(WarningCardsLayout.For(300, 100, false, []).Slots);
		}
	}
}
