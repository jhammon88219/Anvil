using System.Linq;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>Dragging the line between two docked parts.</summary>
	public class DockLineDragTests
	{
		// Least 100 across and 100 down, a title row of 20, no gaps. The window is 1000 by 800.
		private static readonly DockMetrics Metrics = new(100, 100, 20, 0, 50, 50);

		private static DockLayout NewLayout(DockNodeState arrangement)
		{
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "c" }) layout.Add(id, id, null);
			layout.Tree.SetDefault(arrangement);
			return layout;
		}

		private static DockLayout Stack() => NewLayout(Row(Column(1, Tabs(2, "a"), Tabs(1, "b"), Tabs(1, "c")), Background(1)));

		private static DockArrangement Arrange(DockLayout layout) => layout.Tree.Arrange(1000, 800, Metrics);

		private static DockLineDrag Drag(DockLayout layout, bool upright, int index) =>
			layout.Tree.BeginDrag(Arrange(layout).Lines.Where(l => l.IsUpright == upright).ElementAt(index));

		private static double[] Heights(DockLayout layout) =>
			new[] { "a", "b", "c" }.Select(id => System.Math.Round(Arrange(layout).Cells.Single(c => c.ItemIds.Contains(id)).Rect.Height, 3)).ToArray();

		[Fact]
		public void Lines_sit_between_the_parts()
		{
			var layout = Stack();
			var lines = layout.Tree.Arrange(1010, 820, Metrics with { LineThickness = 10 }).Lines;
			Assert.Equal(3, lines.Count);
			Assert.Equal(new DockRect(500, 0, 10, 820), lines.Single(l => l.IsUpright).Rect);
			Assert.Equal(new[] { new DockRect(0, 400, 500, 10), new DockRect(0, 610, 500, 10) }, lines.Where(l => !l.IsUpright).Select(l => l.Rect));
		}

		[Fact]
		public void The_line_beside_the_background_changes_a_sides_width_and_stops_at_the_least()
		{
			var layout = Stack();
			var drag = Drag(layout, true, 0);
			drag.MoveTo(-150);
			Assert.Equal(650, Arrange(layout).Background!.Value.Width, 3);
			drag.MoveTo(-900);
			Assert.Equal(900, Arrange(layout).Background!.Value.Width, 3);
			drag.MoveTo(900);
			Assert.Equal(50, Arrange(layout).Background!.Value.Width, 3);
		}

		[Fact]
		public void In_a_row_the_next_parts_give_way_once_the_nearest_is_at_its_least()
		{
			var layout = NewLayout(Row(Tabs(1, "a"), Tabs(1, "b"), Background(2)));
			Drag(layout, true, 1).MoveTo(-300);                        // the line after b: b gives 150, then a gives 150
			var cells = Arrange(layout).Cells;
			Assert.Equal(100, cells.Single(c => c.ActiveId == "a").Rect.Width, 3);
			Assert.Equal(100, cells.Single(c => c.ActiveId == "b").Rect.Width, 3);
			Assert.Equal(800, Arrange(layout).Background!.Value.Width, 3);
		}

		[Fact]
		public void Growing_takes_from_the_nearest_first_and_shuts_nothing()
		{
			var layout = Stack();
			Assert.Equal(new[] { 400d, 200, 200 }, Heights(layout));
			var drag = Drag(layout, false, 0);
			drag.MoveTo(50);
			Assert.Equal(new[] { 450d, 150, 200 }, Heights(layout));
			drag.MoveTo(170);
			Assert.Equal(new[] { 570d, 100, 130 }, Heights(layout));
			drag.MoveTo(5000);
			Assert.Equal(new[] { 600d, 100, 100 }, Heights(layout));
			Assert.False(layout.Tree.TabsOf("b")!.IsShut);
		}

		[Fact]
		public void Shrinking_stops_at_the_least_then_shuts_under_half_of_it_and_opens_again()
		{
			var layout = Stack();
			var drag = Drag(layout, false, 0);
			drag.MoveTo(-330);                                        // 70 asked for: over half, so the least
			Assert.Equal(new[] { 100d, 500, 200 }, Heights(layout));
			drag.MoveTo(-390);
			Assert.Equal(new[] { 20d, 580, 200 }, Heights(layout));
			Assert.True(layout.Tree.TabsOf("a")!.IsShut);

			var again = Drag(layout, false, 0);                       // a new drag of the shut one
			again.MoveTo(10);
			Assert.True(layout.Tree.TabsOf("a")!.IsShut);
			again.MoveTo(200);
			Assert.False(layout.Tree.TabsOf("a")!.IsShut);
			Assert.Equal(new[] { 220d, 380, 200 }, Heights(layout));
		}

		[Fact]
		public void A_shut_part_after_the_line_stays_shut_and_the_next_open_one_gives()
		{
			var layout = Stack();
			layout.Tree.SetShut("b", true);
			var before = Heights(layout);
			Drag(layout, false, 0).MoveTo(60);
			Assert.Equal(new[] { before[0] + 60, 20, before[2] - 60 }, Heights(layout));
			Assert.True(layout.Tree.TabsOf("b")!.IsShut);
		}

		[Fact]
		public void Going_back_or_canceling_undoes_the_drag_exactly()
		{
			var layout = Stack();
			var before = layout.Tree.Save()!;
			var drag = Drag(layout, false, 0);
			drag.MoveTo(-395);
			drag.MoveTo(700);
			drag.Cancel();
			Assert.Equal(new[] { 400d, 200, 200 }, Heights(layout));
			Assert.Equal(before.Children![0].Children!.Select(c => (c.Share, c.IsShut)), layout.Tree.Save()!.Children![0].Children!.Select(c => (c.Share, c.IsShut)));
		}

		[Fact]
		public void The_background_over_a_part_shrinks_to_its_least_and_never_shuts()
		{
			var layout = NewLayout(Column(1, Background(3), Tabs(1, "a")));
			var drag = layout.Tree.BeginDrag(Arrange(layout).Lines.Single());
			drag.MoveTo(-5000);
			Assert.Equal(50, Arrange(layout).Background!.Value.Height, 3);
			drag.MoveTo(5000);
			Assert.Equal(700, Arrange(layout).Background!.Value.Height, 3);
		}

		[Fact]
		public void Hidden_parts_keep_their_proportion_through_a_drag()
		{
			var layout = Stack();
			layout.Find("b")!.Hide();
			Drag(layout, false, 0).MoveTo(-100);
			layout.Find("b")!.Show();
			Assert.Equal(200, Heights(layout)[1], 3);
		}

		[Fact]
		public void A_side_can_be_dragged_over_the_room_of_one_that_is_hidden()
		{
			var layout = NewLayout(Row(Tabs(2, "a"), Background(4), Tabs(4, "b")));
			layout.Find("b")!.Hide();
			var drag = Drag(layout, true, 0);
			drag.MoveTo(650);
			Assert.Equal(150, Arrange(layout).Background!.Value.Width, 3);
			drag.MoveTo(0);
			layout.Find("b")!.Show();
			Assert.Equal(400, Arrange(layout).Background!.Value.Width, 3);
		}

		[Fact]
		public void A_size_holds_when_the_window_changes()
		{
			var layout = Stack();
			Drag(layout, true, 0).MoveTo(-300);
			Assert.Equal(1600, layout.Tree.Arrange(2000, 800, Metrics).Background!.Value.Width, 3);
		}
	}
}
