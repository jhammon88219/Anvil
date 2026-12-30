using System;
using System.Linq;
using System.Text.Json;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>A section made smaller from its corner, and the open room it leaves for others.</summary>
	public class DockRoomTests
	{
		private static readonly DockMetrics Real = new(100, 90, 32, 6);

		// Left a, right b, and in the middle the map over a strip s. The window is 1012 by 806, so the map is 600 by 700.
		private static DockLayout NewLayout()
		{
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "s", "c", "d" }) layout.Add(id, id, null);
			layout.Find("c")!.Hide();
			layout.Find("d")!.Hide();
			layout.AddBackground("map", "Map", null).Least = new DockLeast(120, 100);
			layout.Tree.SetDefault(Row(Tabs(200, "a"), Column(600, Background(700, "map"), Tabs(100, "s")), Tabs(200, "b")));
			layout.BackgroundItem!.Show();
			return layout;
		}

		private static DockArrangement Arranged(DockLayout layout) => layout.Tree.Arrange(1012, 806, Real);

		private static DockRect RectOf(DockLayout layout, string id) => Arranged(layout).Cells.Single(c => c.ItemIds.Contains(id)).Rect;

		private static void AssertRect(double x, double y, double width, double height, DockRect rect, double within = 0.01)
		{
			Assert.Equal(x, rect.X, within);
			Assert.Equal(y, rect.Y, within);
			Assert.Equal(width, rect.Width, within);
			Assert.Equal(height, rect.Height, within);
		}

		private static DockCornerDrag Grab(DockLayout layout, bool isRight = true, bool isBottom = true) =>
			layout.Tree.BeginCornerDrag("map", isRight, isBottom, 1012, 806, Real)!;

		private static void Drag(DockLayout layout, double right, double down, bool isRight = true, bool isBottom = true)
		{
			var drag = Grab(layout, isRight, isBottom);
			drag.MoveTo(right / 2, down / 2);
			drag.MoveTo(right, down);
			drag.End();
		}

		private static void DragLine(DockLayout layout, Func<DockLine, bool> which, double distance)
		{
			var drag = layout.Tree.BeginDrag(Arranged(layout).Lines.Single(which));
			drag.MoveTo(distance / 2);
			drag.MoveTo(distance);
			drag.End();
		}

		// The room beside the map, not the one under it.
		private static DockOpenRoom Beside(DockLayout layout) => Arranged(layout).OpenRooms.Single(r => r.Rect.Y == 0);

		private static string[] Others => ["a", "b", "s"];

		[Fact]
		public void A_corner_makes_it_smaller_and_opens_room_and_no_other_section_moves()
		{
			var layout = NewLayout();
			var before = Others.Select(id => RectOf(layout, id)).ToList();
			AssertRect(206, 0, 600, 700, RectOf(layout, "map"));

			Drag(layout, -300, -400);
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
			var rooms = Arranged(layout).OpenRooms;
			Assert.Equal(2, rooms.Count);
			AssertRect(512, 0, 294, 300, rooms[0].Rect);
			AssertRect(206, 306, 600, 394, rooms[1].Rect);
			foreach (var (id, was) in Others.Zip(before)) AssertRect(was.X, was.Y, was.Width, was.Height, RectOf(layout, id));
		}

		[Theory]
		[InlineData(true, true)]
		[InlineData(true, false)]
		[InlineData(false, true)]
		[InlineData(false, false)]
		public void The_corner_across_holds_still(bool isRight, bool isBottom)
		{
			var layout = NewLayout();
			Drag(layout, isRight ? -200 : 200, isBottom ? -200 : 200, isRight, isBottom);
			AssertRect(isRight ? 206 : 406, isBottom ? 0 : 200, 400, 500, RectOf(layout, "map"));
		}

		[Fact]
		public void It_stops_at_its_least_and_a_little_drag_opens_nothing()
		{
			var layout = NewLayout();
			Drag(layout, -5000, -5000);
			AssertRect(206, 0, 120, 100, RectOf(layout, "map"));

			layout = NewLayout();
			Drag(layout, -15, -15);
			AssertRect(206, 0, 600, 700, RectOf(layout, "map"));
			Assert.Empty(Arranged(layout).OpenRooms);
		}

		[Fact]
		public void Back_outward_it_takes_the_room_and_stops_where_that_ends()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			Drag(layout, 100, 100);
			AssertRect(206, 0, 400, 400, RectOf(layout, "map"));
			Drag(layout, 5000, 5000);
			AssertRect(206, 0, 600, 700, RectOf(layout, "map"));
			Assert.Empty(Arranged(layout).OpenRooms);
			AssertRect(812, 0, 200, 806, RectOf(layout, "b"));
		}

		[Fact]
		public void Going_back_in_one_drag_undoes_it()
		{
			var layout = NewLayout();
			var before = layout.Tree.Save();
			var drag = Grab(layout);
			drag.MoveTo(-300, -300);
			drag.Cancel();
			drag.End();
			Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(layout.Tree.Save()));
		}

		[Fact]
		public void An_item_dropped_in_a_room_fills_it_and_the_map_keeps_its_size()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			var room = Beside(layout);
			var target = DockTarget.Room(room.Index, DockSide.Center);
			Assert.Equal(room.Rect, layout.Tree.Preview("c", target, 1012, 806, Real));
			Assert.True(layout.Dock(layout.Find("c")!, target));
			Assert.Equal(room.Rect, RectOf(layout, "c"));
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
			Assert.Single(Arranged(layout).OpenRooms);
			Assert.False(layout.Tree.CanDock("d", target)); // it is not open now
		}

		[Fact]
		public void An_item_at_a_side_of_a_room_leaves_the_rest_open()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			Assert.True(layout.Dock(layout.Find("c")!, DockTarget.Room(Beside(layout).Index, DockSide.Top)));
			AssertRect(512, 0, 294, 147, RectOf(layout, "c"));
			Assert.Contains(Arranged(layout).OpenRooms, r => Math.Abs(r.Rect.Y - 153) < 0.01);
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
		}

		[Fact]
		public void The_place_is_open_again_when_its_item_goes_and_it_can_go_back()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			var c = layout.Find("c")!;
			var room = Beside(layout);
			layout.Dock(c, DockTarget.Room(room.Index, DockSide.Center));
			foreach (var leave in new Action[] { c.Hide, c.Float })
			{
				leave();
				Assert.Equal(room, Beside(layout));
				Assert.Equal(room.Rect, layout.Tree.Preview("c", DockTarget.Room(room.Index, DockSide.Center), 1012, 806, Real));
				Assert.True(layout.Dock(c, DockTarget.Room(room.Index, DockSide.Center)));
				Assert.Equal(room.Rect, RectOf(layout, "c"));
			}
			// Docked somewhere else, it leaves it open too.
			layout.Dock(c, DockTarget.Item("b", DockSide.Bottom));
			Assert.Equal(room, Beside(layout));
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
		}

		[Fact]
		public void A_neighbor_is_pulled_over_the_room_and_the_map_holds_still()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			DragLine(layout, l => l.IsUpright && l.Rect.X > 800, -100);
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
			AssertRect(712, 0, 300, 806, RectOf(layout, "b"));

			// And back: the room takes it, not the map.
			DragLine(layout, l => l.IsUpright && l.Rect.X > 700, 100);
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));

			// Too far: it stops at the map, whose room is used up. The gap of that goes to the map.
			DragLine(layout, l => l.IsUpright && l.Rect.X > 800, -5000);
			AssertRect(206, 0, 306, 300, RectOf(layout, "map"));
			AssertRect(518, 0, 494, 806, RectOf(layout, "b"));
			Assert.Single(Arranged(layout).OpenRooms);
		}

		[Fact]
		public void A_section_under_the_room_is_pulled_up_over_it()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			DragLine(layout, l => !l.IsUpright && l.Rect.Y > 600, -200);
			AssertRect(206, 506, 600, 300, RectOf(layout, "s"));
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
			DragLine(layout, l => !l.IsUpright && l.Rect.Y > 400, -5000);
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"), 7);
			Assert.Single(Arranged(layout).OpenRooms);
		}

		[Fact]
		public void An_edge_beside_open_room_changes_the_width_alone()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			DragLine(layout, l => l.IsUpright && l.Rect.X is > 500 and < 520, -100);
			AssertRect(206, 0, 200, 300, RectOf(layout, "map"));
			// Outward it ends with the room: b does not move.
			DragLine(layout, l => l.IsUpright && l.Rect.X is > 400 and < 420, 5000);
			AssertRect(206, 0, 600, 300, RectOf(layout, "map"));
			AssertRect(812, 0, 200, 806, RectOf(layout, "b"));
		}

		[Fact]
		public void It_takes_back_all_the_open_room_and_only_that()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			layout.Dock(layout.Find("c")!, DockTarget.Room(Beside(layout).Index, DockSide.Center));
			var c = RectOf(layout, "c");
			Assert.False(layout.Tree.TakeRoomBeside("map", 1012, 806, Real)); // what is left open lies along c too
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
			Assert.Equal(c, RectOf(layout, "c"));

			layout = NewLayout();
			Drag(layout, -200, -200);
			Drag(layout, 100, 100, isRight: false, isBottom: false);
			AssertRect(306, 100, 300, 400, RectOf(layout, "map"));
			Assert.True(layout.Tree.TakeRoomBeside("map", 1012, 806, Real));
			AssertRect(206, 0, 600, 700, RectOf(layout, "map"));
			Assert.False(layout.Tree.TakeRoomBeside("map", 1012, 806, Real));
		}

		[Fact]
		public void Beside_a_filled_room_the_map_gets_lower_and_the_other_does_not()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			layout.Dock(layout.Find("c")!, DockTarget.Room(Beside(layout).Index, DockSide.Center));
			var c = RectOf(layout, "c");
			Drag(layout, 0, -100);
			AssertRect(206, 0, 300, 200, RectOf(layout, "map"));
			Assert.Equal(c, RectOf(layout, "c"));
		}

		[Fact]
		public void As_the_background_it_has_the_open_room_and_gets_its_size_back_as_a_section()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			layout.BackgroundItem!.Hide();
			var arranged = Arranged(layout);
			Assert.Empty(arranged.OpenRooms);
			AssertRect(206, 0, 600, 700, arranged.Background!.Value, 1); // but for the gaps' px
			Assert.Null(layout.Tree.BeginCornerDrag("map", true, true, 1012, 806, Real));
			layout.BackgroundItem.Show();
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
			Assert.Equal(2, Arranged(layout).OpenRooms.Count);
		}

		[Fact]
		public void Docked_away_from_the_center_it_leaves_all_its_old_room_in_one()
		{
			var layout = NewLayout();
			Drag(layout, -300, -400);
			layout.Dock(layout.BackgroundItem!, DockTarget.Item("b", DockSide.Bottom));
			var arranged = Arranged(layout);
			Assert.Empty(arranged.OpenRooms);
			AssertRect(206, 0, 600, 700, arranged.EmptyCenter!.Value, 1);

			// There a corner works the same.
			var map = RectOf(layout, "map");
			Drag(layout, 50, 100, isRight: false, isBottom: false);
			AssertRect(map.X + 50, map.Y + 100, map.Width - 50, map.Height - 100, RectOf(layout, "map"));
		}

		[Fact]
		public void It_is_saved_and_kept_by_a_layout_set_and_counts_as_a_change()
		{
			var layout = NewLayout();
			var set = new DockLayoutSet(layout, key => key == "one" ? ["a", "b", "s", "map"] : ["a", "c", "s", "map"]);
			set.Switch("one");
			var plain = layout.Save();
			Drag(layout, -300, -400);
			Assert.False(DockLayoutCompare.AreSame(plain, layout.Save()));

			var again = JsonSerializer.Deserialize<DockLayoutState>(JsonSerializer.Serialize(layout.Save()));
			var other = NewLayout();
			other.Load(again);
			AssertRect(206, 0, 300, 300, RectOf(other, "map"));
			Assert.Equal(2, Arranged(other).OpenRooms.Count);

			set.Switch("two");
			layout.Tree.TakeRoomBeside("map", 1012, 806, Real);
			Assert.Empty(Arranged(layout).OpenRooms);
			set.Switch("one");
			AssertRect(206, 0, 300, 300, RectOf(layout, "map"));
			Assert.Equal(2, Arranged(layout).OpenRooms.Count);
			set.Reset();
			Assert.Empty(Arranged(layout).OpenRooms);
		}
	}
}
