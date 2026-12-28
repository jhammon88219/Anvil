using System.Linq;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>A section that gets as thin as a toolbar. "t" is the compact one: 40 thin, a title from 70 high and 165 wide. Least 200 by 96
	/// for the others, a title row of 32, tabs of 26, gaps of 6, in a window of 1000 by 800.</summary>
	public class DockCompactTests
	{
		private static readonly DockCompact Thin = new(40, 70, 165, 440, 46);
		private static readonly DockMetrics Metrics = new(200, 96, 32, 6, 100, 100) { TabsHeight = 26 };

		private static DockLayout NewLayout(DockNodeState arrangement)
		{
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "t" }) layout.Add(id, id, null);
			layout.Find("t")!.Compact = Thin;
			layout.Tree.SetDefault(arrangement);
			return layout;
		}

		// a and b on the left, the background, t under it.
		private static DockLayout Under(double share = 1) =>
			NewLayout(Row(Column(1, Tabs(1, "a"), Tabs(1, "b")), Column(3, Background(3), Tabs(share, "t"))));

		private static DockCell CellOf(DockLayout layout, string id = "t", double width = 1000, double height = 800) =>
			layout.Tree.Arrange(width, height, Metrics).Cells.Single(c => c.ItemIds.Contains(id));

		// Drags the line right before the part with this item.
		private static void DragLineBefore(DockLayout layout, double distance, bool upright = false)
		{
			var arranged = layout.Tree.Arrange(1000, 800, Metrics);
			var at = CellOf(layout).Rect;
			var line = arranged.Lines.Single(l => l.IsUpright == upright
				&& (upright ? l.Rect.X + l.Rect.Width == at.X : l.Rect.Y + l.Rect.Height == at.Y && l.Rect.X == at.X));
			layout.Tree.BeginDrag(line).MoveTo(distance, snaps: false);
		}

		[Theory]
		[InlineData(1000, 40, 0, DockShape.Strip)]
		[InlineData(1000, 69, 0, DockShape.Strip)]
		[InlineData(1000, 69.9, 0, DockShape.Section)] // rounding does not take the title away at exactly 70
		[InlineData(1000, 70, 0, DockShape.Section)]
		[InlineData(40, 800, 0, DockShape.Column)]
		[InlineData(164, 800, 0, DockShape.Column)]
		[InlineData(165, 800, 0, DockShape.Section)]
		[InlineData(100, 60, 0, DockShape.Strip)]      // low and narrow: the way it is longer
		[InlineData(60, 100, 0, DockShape.Column)]
		[InlineData(1000, 95, 26, DockShape.Strip)]    // with tabs, their room comes off
		[InlineData(1000, 96, 26, DockShape.Section)]
		[InlineData(1000, 66, 26, DockShape.Strip)]
		[InlineData(1000, 65, 26, DockShape.Section)]  // no room for the view and the tabs: the title row is all that is left
		public void The_size_picks_the_shape(double width, double height, double tabs, DockShape shape) =>
			Assert.Equal(shape, Thin.ShapeAt(width, height, tabs));

		[Theory]
		[InlineData(DockSide.Top)]
		[InlineData(DockSide.Bottom)]
		public void Dropped_above_or_below_the_background_it_is_a_strip_as_low_as_it_gets(DockSide side)
		{
			foreach (var target in new[] { DockTarget.Background(side), DockTarget.Window(side) })
			{
				var layout = Under();
				var preview = layout.Tree.Preview("t", target, 1000, 800, Metrics)!.Value;
				Assert.True(layout.Tree.Dock("t", target));
				var cell = CellOf(layout);
				Assert.Equal((40, DockShape.Strip), (cell.Rect.Height, cell.Shape));
				Assert.Equal(40, preview.Height, 3);
				Assert.Equal(40, CellOf(layout, height: 1600).Rect.Height, 3); // and stays so in a bigger window
			}
		}

		[Theory]
		[InlineData(DockSide.Left)]
		[InlineData(DockSide.Right)]
		public void Dropped_left_or_right_of_it_it_is_a_column_as_narrow_as_it_gets(DockSide side)
		{
			foreach (var target in new[] { DockTarget.Background(side), DockTarget.Window(side) })
			{
				var layout = Under();
				Assert.True(layout.Tree.Dock("t", target));
				var cell = CellOf(layout);
				Assert.Equal((40, DockShape.Column), (cell.Rect.Width, cell.Shape));
				Assert.Equal(40, CellOf(layout, width: 2500).Rect.Width, 3);
			}
		}

		[Fact]
		public void The_others_still_get_a_fifth()
		{
			var layout = Under();
			layout.Tree.Dock("a", DockTarget.Window(DockSide.Bottom));
			Assert.InRange(CellOf(layout, "a").Rect.Height, 150, 170);
		}

		[Fact]
		public void Beside_an_item_it_takes_the_part_it_is_given()
		{
			var layout = Under();
			layout.Tree.Dock("t", DockTarget.Item("a", DockSide.Bottom) with { Part = 0.25 });
			var (a, t) = (CellOf(layout, "a").Rect.Height, CellOf(layout).Rect.Height);
			Assert.Equal(0.25, t / (a + t), 3);
		}

		[Fact]
		public void A_line_takes_it_down_to_a_strip_and_back_and_never_shuts_it()
		{
			var layout = Under();
			Assert.Equal(DockShape.Section, CellOf(layout).Shape);
			DragLineBefore(layout, 700);
			var cell = CellOf(layout);
			Assert.False(cell.IsShut);
			Assert.Equal((40, DockShape.Strip), (cell.Rect.Height, cell.Shape));
			Assert.Equal(40, CellOf(layout, height: 1600).Rect.Height, 3);

			DragLineBefore(layout, -60);
			Assert.Equal(100, CellOf(layout).Rect.Height, 3);
			Assert.Equal(DockShape.Section, CellOf(layout).Shape);
		}

		[Fact]
		public void The_line_under_it_stops_there_too()
		{
			var layout = NewLayout(Row(Column(1, Tabs(1, "t"), Tabs(1, "a")), Background(3)));
			layout.Tree.BeginDrag(layout.Tree.Arrange(1000, 800, Metrics).Lines.First(l => !l.IsUpright)).MoveTo(-790);
			Assert.False(CellOf(layout).IsShut);
			Assert.Equal(40, CellOf(layout).Rect.Height, 3);
			Assert.Equal(754, CellOf(layout, "a").Rect.Height, 3);
		}

		[Fact]
		public void One_saved_shut_before_it_was_compact_opens()
		{
			var layout = NewLayout(Row(Column(1, Tabs(1, "t") with { IsShut = true }, Tabs(1, "a")), Background(3)));
			Assert.False(CellOf(layout).IsShut);
			Assert.True(layout.Tree.IsOpen("t"));
		}

		[Fact]
		public void With_tabs_it_has_the_least_height_of_the_others_and_can_be_dragged_low()
		{
			var layout = Under(share: 0.001);
			Assert.Equal(40, CellOf(layout).Rect.Height, 3);
			layout.Tree.Dock("b", DockTarget.Item("t", DockSide.Center));
			layout.Tree.Activate("t");
			Assert.Equal(96, CellOf(layout).Rect.Height, 3);
			Assert.Equal(DockShape.Section, CellOf(layout).Shape);
			DragLineBefore(layout, 30);
			Assert.Equal((66, DockShape.Strip), (System.Math.Round(CellOf(layout).Rect.Height, 3), CellOf(layout).Shape));
			layout.Tree.Activate("b");
			Assert.Equal(DockShape.Section, CellOf(layout, "b").Shape);
		}

		[Fact]
		public void In_a_floating_window_with_others_it_is_the_same()
		{
			var layout = Under();
			layout.Find("a")!.Float();
			var window = layout.Floats.Of("a")!;
			layout.DockIn(window, DockGroup.Only(layout.Find("t")!), DockTarget.Window(DockSide.Top));
			var cell = window.Tree.Arrange(600, 500, Metrics).Cells.Single(c => c.ActiveId == "t");
			Assert.Equal((40, DockShape.Strip), (cell.Rect.Height, cell.Shape));
		}

		// -- NEVER A COLUMN (TitleFromWidth 0) --

		private static DockLayout UnderWithoutColumn()
		{
			var layout = Under();
			layout.Find("t")!.Compact = Thin with { TitleFromWidth = 0 };
			return layout;
		}

		[Theory]
		[InlineData(120, 800, DockShape.Section)]
		[InlineData(60, 100, DockShape.Section)]
		[InlineData(120, 60, DockShape.Strip)]
		public void Without_a_column_only_the_height_picks_the_shape(double width, double height, DockShape shape) =>
			Assert.Equal(shape, (Thin with { TitleFromWidth = 0 }).ShapeAt(width, height));

		[Theory]
		[InlineData(DockSide.Left)]
		[InlineData(DockSide.Right)]
		public void Without_a_column_it_starts_beside_the_background_like_any_other(DockSide side)
		{
			foreach (var target in new[] { DockTarget.Background(side), DockTarget.Window(side) })
			{
				var (thin, other) = (UnderWithoutColumn(), Under());
				other.Find("t")!.Compact = null;
				foreach (var layout in new[] { thin, other }) Assert.True(layout.Tree.Dock("t", target));
				Assert.Equal(CellOf(other, width: 2000).Rect.Width, CellOf(thin, width: 2000).Rect.Width, 3);
				Assert.Equal(DockShape.Section, CellOf(thin).Shape);
			}
		}

		[Fact]
		public void Without_a_column_a_line_stops_at_the_least_width_of_the_others_and_it_still_grows_with_the_window()
		{
			var layout = UnderWithoutColumn();
			layout.Tree.Dock("t", DockTarget.Window(DockSide.Right));
			DragLineBefore(layout, 700, upright: true);
			Assert.Equal(200, CellOf(layout).Rect.Width, 3);
			Assert.True(CellOf(layout, width: 2500).Rect.Width > 400);
		}

		[Fact]
		public void Without_a_column_it_is_still_a_strip_above_or_below_the_background()
		{
			var layout = UnderWithoutColumn();
			layout.Tree.Dock("t", DockTarget.Background(DockSide.Top));
			Assert.Equal((40, DockShape.Strip), (CellOf(layout).Rect.Height, CellOf(layout).Shape));
		}
	}
}
