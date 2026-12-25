using System;
using System.Linq;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>The sizes a dragged line is held at. Least 100 each way, a title row of 20, no gaps, in a window of 1000 by 800.</summary>
	public class DockSnapsTests
	{
		private static readonly DockMetrics Metrics = new(100, 100, 20, 0, 50, 50);

		// a over b over c on the left (400, 200 and 200 high, 500 wide), the background on the right.
		private static DockLayout Stack(DockSnaps snaps)
		{
			var layout = new DockLayout { Snaps = snaps };
			foreach (var id in new[] { "a", "b", "c" }) layout.Add(id, id, null);
			layout.Tree.SetDefault(Row(Column(1, Tabs(2, "a"), Tabs(1, "b"), Tabs(1, "c")), Background(1)));
			return layout;
		}

		private static DockRect After(DockLayout layout, bool upright, double distance, string id = "a", bool snaps = true, double width = 1000)
		{
			var drag = layout.Tree.BeginDrag(layout.Tree.Arrange(width, 800, Metrics).Lines.First(l => l.IsUpright == upright));
			drag.MoveTo(distance, snaps);
			var rect = layout.Tree.Arrange(width, 800, Metrics).Cells.Single(c => c.ActiveId == id).Rect;
			drag.Cancel();
			return rect;
		}

		[Theory]
		[InlineData(-91, 309)]   // not near enough yet
		[InlineData(-92, 300)]
		[InlineData(-100, 300)]
		[InlineData(-108, 300)]
		[InlineData(-109, 291)]
		[InlineData(-30, 370)]
		public void A_height_holds_near_a_snap_and_is_free_everywhere_else(double distance, double height)
		{
			var layout = Stack(new DockSnaps { Heights = [DockSize.Px(300)], Distance = 8 });
			Assert.Equal(height, After(layout, false, distance).Height, 3);
		}

		[Fact]
		public void The_part_after_the_line_snaps_too_and_the_nearest_wins()
		{
			var layout = Stack(new DockSnaps { Heights = [DockSize.Px(300)] });
			Assert.Equal(300, After(layout, false, -96, "b").Height, 3);    // both at once: a 300, b 300

			layout.Snaps = new DockSnaps { Heights = [DockSize.Px(250), DockSize.Px(355)] };
			Assert.Equal(250, After(layout, false, -48, "b").Height, 3);    // b's 250 is 2 away, a's 355 is 3
			Assert.Equal(355, After(layout, false, -47).Height, 3);
		}

		[Fact]
		public void A_part_of_the_window_follows_the_windows_size()
		{
			var layout = Stack(new DockSnaps { Widths = [DockSize.Part(0.25)] });
			Assert.Equal(250, After(layout, true, -245).Width, 3);
			Assert.Equal(500, After(layout, true, -495, width: 2000).Width, 3);
		}

		[Fact]
		public void An_items_own_snaps_take_the_place_of_the_layouts()
		{
			var layout = Stack(new DockSnaps { Heights = [DockSize.Px(300)] });
			layout.Find("a")!.Snaps = new DockSnaps { Heights = [DockSize.Px(350)] };
			layout.Find("b")!.Snaps = DockSnaps.None;
			Assert.Equal(350, After(layout, false, -52).Height, 3);
			Assert.Equal(303, After(layout, false, -97).Height, 3);
		}

		[Fact]
		public void Snapping_can_be_left_out_of_a_move()
		{
			var layout = Stack(new DockSnaps { Heights = [DockSize.Px(300)] });
			Assert.Equal(303, After(layout, false, -97, snaps: false).Height, 3);
		}

		[Fact]
		public void A_snap_beside_the_title_row_does_not_keep_a_part_from_shutting()
		{
			var layout = Stack(new DockSnaps { Heights = [DockSize.Px(25), DockSize.Px(5)] });
			Assert.Equal(25, After(layout, false, -373).Height, 3);
			Assert.Equal(20, After(layout, false, -380).Height, 3);
		}

		[Fact]
		public void A_snap_under_the_least_width_reaches_the_least_and_nonsense_is_ignored()
		{
			var layout = Stack(new DockSnaps { Widths = [DockSize.Px(95), DockSize.Px(double.NaN), DockSize.Px(-5), DockSize.Part(0)] });
			Assert.Equal(100, After(layout, true, -402).Width, 3);
			Assert.Equal(300, After(layout, true, -200).Width, 3);
		}

		[Fact]
		public void Random_drags_only_ever_move_the_line_as_far_as_the_snap_distance()
		{
			var random = new Random(1225);
			var layout = Stack(new DockSnaps { Heights = [DockSize.Px(150), DockSize.Part(0.25), DockSize.Part(0.5)], Widths = [DockSize.Part(0.2)], Distance = 12 });
			for (int i = 0; i < 2000; i++)
			{
				var upright = random.Next(2) == 0;
				var distance = random.Next(-600, 600);
				var free = After(layout, upright, distance, snaps: false);
				var held = After(layout, upright, distance);
				Assert.InRange(upright ? held.Width - free.Width : held.Height - free.Height, -12.01, 12.01);
			}
		}
	}
}
