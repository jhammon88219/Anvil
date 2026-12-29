using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>The arrangement of docked items: docking, tabs, places, saving. Lines are in DockLineDragTests.</summary>
	public class DockTreeTests
	{
		// No gap between parts, so the sums are easy to read.
		private static readonly DockMetrics Free = new(0, 0, 0, 0);

		// a over b on the left, the background, c on the right: 20, 60 and 20 percent.
		private static DockNodeState Usual() => Row(
			Column(2, Tabs(1, "a"), Tabs(1, "b")), Background(6), Tabs(2, "c"));

		private static DockLayout NewLayout(DockNodeState? arrangement = null, string ids = "a b c d")
		{
			var layout = new DockLayout();
			foreach (var id in ids.Split(' ')) layout.Add(id, id.ToUpperInvariant(), null);
			layout.Tree.SetDefault(arrangement ?? Usual());
			return layout;
		}

		private static DockRect RectOf(DockLayout layout, string id, DockMetrics? metrics = null) =>
			layout.Tree.Arrange(1000, 800, metrics ?? Free).Cells.Single(c => c.ItemIds.Contains(id)).Rect;

		/// <summary>The tree on one line: row(..), col(..), tabs as a+b, background as *.</summary>
		private static string Shape(DockLayout layout) => Shape(layout.Tree.Root);

		private static string Shape(DockNode? node) => node switch
		{
			null => "",
			DockSplitNode s => (s.IsRow ? "row(" : "col(") + string.Join(" ", s.Children.Select(Shape)) + ")",
			DockBackground b => "*" + string.Join("+", b.ItemIds),
			DockTabs t => string.Join("+", t.ItemIds),
			_ => "?",
		};

		private static void AssertRect(DockRect expected, DockRect actual)
		{
			Assert.Equal(expected.X, actual.X, 3);
			Assert.Equal(expected.Y, actual.Y, 3);
			Assert.Equal(expected.Width, actual.Width, 3);
			Assert.Equal(expected.Height, actual.Height, 3);
		}

		// -- WHAT IT STARTS AS --

		[Fact]
		public void An_app_that_never_uses_the_tree_has_none_and_saves_none()
		{
			var layout = new DockLayout();
			layout.Add("a", "A", null);
			Assert.Null(layout.Tree.Root);
			Assert.Null(layout.Save().Tree);
			Assert.Empty(layout.Tree.Arrange(1000, 800, Free).Cells);
			Assert.False(layout.Tree.CanDock("a", DockTarget.Window(DockSide.Left)));
		}

		[Fact]
		public void The_default_arrangement_becomes_places_in_the_window()
		{
			var layout = NewLayout(ids: "a b c");
			AssertRect(new DockRect(0, 0, 200, 400), RectOf(layout, "a"));
			AssertRect(new DockRect(0, 400, 200, 400), RectOf(layout, "b"));
			AssertRect(new DockRect(800, 0, 200, 800), RectOf(layout, "c"));
			AssertRect(new DockRect(200, 0, 600, 800), layout.Tree.Arrange(1000, 800, Free).Background!.Value);
		}

		// -- DOCKING --

		[Theory]
		[InlineData(DockSide.Left, "row(col(a b) * d c)")]
		[InlineData(DockSide.Right, "row(col(a b) * c d)")]
		[InlineData(DockSide.Top, "row(col(a b) * col(d c))")]
		[InlineData(DockSide.Bottom, "row(col(a b) * col(c d))")]
		[InlineData(DockSide.Center, "row(col(a b) * c+d)")]
		public void The_five_places_on_an_item(DockSide side, string shape)
		{
			var layout = NewLayout();
			Assert.True(layout.Dock(layout.Find("d")!, DockTarget.Item("c", side)));
			Assert.Equal(shape, Shape(layout));
		}

		[Fact]
		public void Docking_on_an_items_side_takes_half_its_room_and_no_one_elses()
		{
			var layout = NewLayout();
			layout.Dock(layout.Find("d")!, DockTarget.Item("a", DockSide.Bottom));
			AssertRect(new DockRect(0, 0, 200, 200), RectOf(layout, "a"));
			AssertRect(new DockRect(0, 200, 200, 200), RectOf(layout, "d"));
			AssertRect(new DockRect(0, 400, 200, 400), RectOf(layout, "b"));
		}

		[Theory]
		[InlineData(DockSide.Left, "row(d col(a b) * c)", 0, 0, 200, 800)]
		[InlineData(DockSide.Right, "row(col(a b) * c d)", 800, 0, 200, 800)]
		[InlineData(DockSide.Top, "col(d row(col(a b) * c))", 0, 0, 1000, 160)]
		[InlineData(DockSide.Bottom, "col(row(col(a b) * c) d)", 0, 640, 1000, 160)]
		public void The_windows_edges_give_a_fifth_of_the_window(DockSide side, string shape, double x, double y, double w, double h)
		{
			var layout = NewLayout();
			Assert.True(layout.Dock(layout.Find("d")!, DockTarget.Window(side)));
			Assert.Equal(shape, Shape(layout));
			AssertRect(new DockRect(x, y, w, h), RectOf(layout, "d"));
		}

		[Theory]
		[InlineData(DockSide.Left, "row(col(a b) d * c)", 200, 0, 200, 800)]
		[InlineData(DockSide.Right, "row(col(a b) * d c)", 600, 0, 200, 800)]
		[InlineData(DockSide.Top, "row(col(a b) col(d *) c)", 200, 0, 600, 160)]
		[InlineData(DockSide.Bottom, "row(col(a b) col(* d) c)", 200, 640, 600, 160)]
		public void Beside_the_background_an_item_takes_a_fifth_of_the_window_from_it(DockSide side, string shape, double x, double y, double w, double h)
		{
			var layout = NewLayout();
			Assert.True(layout.Dock(layout.Find("d")!, DockTarget.Background(side)));
			Assert.Equal(shape, Shape(layout));
			AssertRect(new DockRect(x, y, w, h), RectOf(layout, "d"));
			Assert.Equal(200, RectOf(layout, "a").Width, 3);
			Assert.Equal(200, RectOf(layout, "c").Width, 3);
		}

		[Fact]
		public void Under_the_background_is_between_the_sides_also_with_one_along_the_whole_bottom()
		{
			var layout = NewLayout();
			layout.Dock(layout.Find("c")!, DockTarget.Window(DockSide.Right));
			layout.Dock(layout.Find("b")!, DockTarget.Window(DockSide.Bottom));
			Assert.Equal(1000, RectOf(layout, "b").Width, 3);
			layout.Dock(layout.Find("d")!, DockTarget.Background(DockSide.Bottom));
			var (left, under, right) = (RectOf(layout, "a"), RectOf(layout, "d"), RectOf(layout, "c"));
			Assert.Equal((left.X + left.Width, right.X), (under.X, under.X + under.Width));
			Assert.Equal(RectOf(layout, "b").Y, under.Y + under.Height, 3);
		}

		[Fact]
		public void A_background_with_little_room_gives_half_of_it_at_most()
		{
			var layout = NewLayout(Row(Tabs(9, "a"), Background(1)), "a b");
			layout.Dock(layout.Find("b")!, DockTarget.Background(DockSide.Right));
			Assert.Equal(50, RectOf(layout, "b").Width, 3);
		}

		[Fact]
		public void Moving_the_last_item_out_of_a_stack_closes_the_stack()
		{
			var layout = NewLayout();
			layout.Dock(layout.Find("a")!, DockTarget.Item("c", DockSide.Top));
			Assert.Equal("row(b * col(a c))", Shape(layout));
			Assert.Equal(200, RectOf(layout, "b").Width, 3);
		}

		[Fact]
		public void Places_that_mean_nothing_are_refused_and_change_nothing()
		{
			var layout = NewLayout(ids: "a b c");
			var tree = layout.Tree;
			var changed = 0;
			tree.Changed += (_, _) => changed++;
			Assert.False(tree.Dock("a", DockTarget.Item("a", DockSide.Center)));
			Assert.False(tree.Dock("a", DockTarget.Item("a", DockSide.Left)));      // alone: nothing to leave
			Assert.False(tree.Dock("a", DockTarget.Item("nope", DockSide.Left)));
			Assert.False(tree.Dock("a", DockTarget.Background(DockSide.Center)));
			Assert.False(tree.Dock("a", DockTarget.Window(DockSide.Center)));
			Assert.False(tree.Dock(" ", DockTarget.Window(DockSide.Left)));
			Assert.Equal("row(col(a b) * c)", Shape(layout));
			Assert.Equal(0, changed);
		}

		[Fact]
		public void The_only_item_of_a_tree_with_no_background_has_nowhere_else_to_go()
		{
			var layout = NewLayout(Tabs(1, "a"), "a");
			Assert.False(layout.Tree.CanDock("a", DockTarget.Window(DockSide.Left)));
			Assert.False(layout.Tree.CanDock("a", DockTarget.Background(DockSide.Left)));
			AssertRect(new DockRect(0, 0, 1000, 800), RectOf(layout, "a"));
		}

		[Fact]
		public void Docking_a_floating_item_docks_it_and_a_refused_place_leaves_it_floating()
		{
			var layout = NewLayout();
			var d = layout.Find("d")!;
			d.Float();
			Assert.False(layout.Dock(d, DockTarget.Item("nope", DockSide.Left)));
			Assert.True(d.IsFloating);
			Assert.True(layout.Dock(d, DockTarget.Item("a", DockSide.Center)));
			Assert.True(d.IsDocked);
		}

		// -- TABS --

		[Fact]
		public void A_new_tab_comes_to_the_front_and_the_front_falls_back_when_it_leaves()
		{
			var layout = NewLayout(Row(Tabs(1, "a", "b", "c"), Background()));
			var tabs = layout.Tree.TabsOf("a")!;
			layout.Tree.Dock("d", DockTarget.Item("b", DockSide.Center));
			Assert.Equal("d", layout.Tree.ActiveIn(tabs));
			layout.Tree.Activate("b");
			Assert.Equal("b", layout.Tree.ActiveIn(tabs));

			layout.Find("b")!.Hide();                                 // hidden: another stands in, and it is in front again after
			Assert.Equal("a", layout.Tree.ActiveIn(tabs));
			Assert.Equal(new[] { "a", "c", "d" }, layout.Tree.ShownIn(tabs));
			layout.Find("b")!.Show();
			Assert.Equal("b", layout.Tree.ActiveIn(tabs));

			layout.Tree.Dock("b", DockTarget.Window(DockSide.Right)); // moved away: its neighbor takes the front
			Assert.Equal("c", layout.Tree.ActiveIn(tabs));
		}

		[Fact]
		public void A_tab_can_be_pulled_out_beside_its_own_tabs()
		{
			var layout = NewLayout(Row(Tabs(1, "a", "b"), Background(3)), "a b");
			Assert.True(layout.Tree.Dock("b", DockTarget.Item("b", DockSide.Bottom)));
			Assert.Equal("row(col(a b) *)", Shape(layout));
		}

		[Fact]
		public void A_floating_tab_can_go_back_to_the_tabs_it_left()
		{
			var layout = NewLayout(Row(Tabs(1, "a", "b"), Background(3)), "a b");
			var a = layout.Find("a")!;
			var home = DockTarget.Item("b", DockSide.Center);
			Assert.False(layout.Tree.CanDock("a", home));             // it is there already
			a.Float();
			Assert.NotNull(layout.Tree.Preview("a", home, 1000, 800, Free));
			Assert.True(layout.Dock(a, home));
			Assert.Equal("a", layout.Tree.ActiveIn(layout.Tree.TabsOf("b")!));
		}

		[Fact]
		public void Docking_a_tab_on_a_shut_item_opens_it()
		{
			var layout = NewLayout();
			layout.Tree.SetShut("a", true);
			layout.Tree.Dock("d", DockTarget.Item("a", DockSide.Center));
			Assert.False(layout.Tree.TabsOf("a")!.IsShut);
		}

		// -- ITEMS THAT DO NOT SHOW KEEP THEIR PLACE --

		[Fact]
		public void Floating_hidden_and_unavailable_items_take_no_room_and_come_back_to_their_place()
		{
			var layout = NewLayout(ids: "a b c");
			DockItem a = layout.Find("a")!, b = layout.Find("b")!;
			var before = RectOf(layout, "a");

			a.Float();
			AssertRect(new DockRect(0, 0, 200, 800), RectOf(layout, "b"));
			b.Hide();                                                 // the whole side goes away
			var alone = layout.Tree.Arrange(1000, 800, Free);
			Assert.Single(alone.Cells);
			AssertRect(new DockRect(0, 0, 800, 800), alone.Background!.Value); // the other side is as wide as it was

			a.Dock();
			b.Show();
			AssertRect(before, RectOf(layout, "a"));
			a.IsAvailable = false;
			Assert.Equal(800, RectOf(layout, "b").Height, 3);
			a.IsAvailable = true;
			AssertRect(before, RectOf(layout, "a"));
		}

		[Fact]
		public void With_nothing_showing_there_is_only_background()
		{
			var layout = NewLayout(ids: "a b c");
			foreach (var item in layout.Items) item.Hide();
			var empty = layout.Tree.Arrange(1000, 800, Free);
			Assert.Empty(empty.Cells);
			Assert.Empty(empty.Lines);
			AssertRect(new DockRect(0, 0, 1000, 800), empty.Background!.Value);
		}

		[Fact]
		public void Taking_a_side_away_for_good_leaves_the_other_side_as_it_was_too()
		{
			var layout = NewLayout(ids: "a b c");
			layout.Dock(layout.Find("c")!, DockTarget.Item("a", DockSide.Center));
			Assert.Equal(200, RectOf(layout, "b").Width, 3);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void Docking_at_an_edge_takes_its_fifth_from_the_background_alone(bool window)
		{
			var layout = NewLayout();
			layout.Find("c")!.Hide();
			layout.Dock(layout.Find("d")!, window ? DockTarget.Window(DockSide.Right) : DockTarget.Background(DockSide.Right));
			Assert.Equal(200, RectOf(layout, "a").Width, 3);
			Assert.Equal(200, RectOf(layout, "d").Width, 3);
		}

		// -- SIZES --

		[Fact]
		public void A_side_keeps_its_part_of_any_window_but_never_less_than_the_least()
		{
			var layout = NewLayout(ids: "a b c");
			var metrics = new DockMetrics(388, 100, 24, 10);
			DockRect SideAt(double width) => layout.Tree.Arrange(width, 800, metrics).Cells.Single(c => c.ItemIds.Contains("c")).Rect;
			Assert.Equal(508, SideAt(2560).Width, 3);                 // a fifth of what the two gaps leave
			Assert.Equal(388, SideAt(1600).Width, 3);
			Assert.Equal(1600, SideAt(1600).X + SideAt(1600).Width, 3);
		}

		[Fact]
		public void A_window_too_small_for_the_least_sizes_squeezes_everything_and_pushes_nothing_out()
		{
			var layout = NewLayout(ids: "a b c");
			var small = layout.Tree.Arrange(400, 120, new DockMetrics(388, 100, 24, 10));
			Assert.All(small.Cells, c => Assert.InRange(c.Rect.X + c.Rect.Width, 0, 400.001));
			Assert.All(small.Cells, c => Assert.InRange(c.Rect.Y + c.Rect.Height, 0, 120.001));
			var none = layout.Tree.Arrange(0, 0, new DockMetrics(388, 100, 24, 10));
			Assert.All(none.Cells, c => Assert.True(c.Rect.Width >= 0 && c.Rect.Height >= 0));
		}

		[Fact]
		public void A_shut_item_takes_its_title_row_and_opens_at_the_size_it_had()
		{
			var layout = NewLayout(ids: "a b c");
			var metrics = new DockMetrics(0, 100, 24, 0);
			layout.Tree.SetShut("a", true);
			Assert.Equal(24, RectOf(layout, "a", metrics).Height, 3);
			Assert.Equal(776, RectOf(layout, "b", metrics).Height, 3);
			layout.Tree.SetShut("b", true);                           // both shut: the rest of the side is empty
			Assert.Equal(24, RectOf(layout, "b", metrics).Height, 3);
			layout.Tree.SetShut("a", false);
			layout.Tree.SetShut("b", false);
			Assert.Equal(400, RectOf(layout, "a", metrics).Height, 3);
		}

		[Fact]
		public void A_shut_item_left_alone_in_its_stack_shows_whole()
		{
			var layout = NewLayout(ids: "a b c");
			layout.Tree.SetShut("a", true);
			layout.Find("b")!.Hide();
			var cell = layout.Tree.Arrange(1000, 800, new DockMetrics(0, 100, 24, 0)).Cells.Single(c => c.ActiveId == "a");
			Assert.False(cell.IsShut);
			Assert.Equal(800, cell.Rect.Height, 3);
		}

		// -- THE PREVIEW --

		[Fact]
		public void The_preview_is_where_the_item_then_lands_and_changes_nothing()
		{
			var targets = new[] { DockTarget.Window(DockSide.Top), DockTarget.Background(DockSide.Left), DockTarget.Item("b", DockSide.Right), DockTarget.Item("c", DockSide.Center) };
			foreach (var target in targets)
			{
				var layout = NewLayout();
				layout.Find("d")!.Float();
				var before = JsonSerializer.Serialize(layout.Save());
				var preview = layout.Tree.Preview("d", target, 1000, 800, Free);
				Assert.Equal(before, JsonSerializer.Serialize(layout.Save()));
				layout.Dock(layout.Find("d")!, target);
				AssertRect(RectOf(layout, "d"), preview!.Value);
			}
			Assert.Null(NewLayout().Tree.Preview("a", DockTarget.Item("a", DockSide.Center), 1000, 800, Free));
		}

		// -- SAVING --

		[Fact]
		public void An_arrangement_comes_back_from_json_before_or_after_the_items_are_added()
		{
			var layout = NewLayout();
			layout.Dock(layout.Find("d")!, DockTarget.Item("a", DockSide.Center));
			layout.Tree.SetShut("b", true);
			var json = JsonSerializer.Serialize(layout.Save());

			var early = new DockLayout();
			early.Load(JsonSerializer.Deserialize<DockLayoutState>(json));
			foreach (var id in new[] { "a", "b", "c", "d" }) early.Add(id, id, null);
			early.Tree.SetDefault(Usual());

			var late = NewLayout();
			late.Load(JsonSerializer.Deserialize<DockLayoutState>(json));

			Assert.Equal(json, JsonSerializer.Serialize(early.Save()));
			Assert.Equal(json, JsonSerializer.Serialize(late.Save()));
			Assert.Equal("d", early.Tree.ActiveIn(early.Tree.TabsOf("a")!));
		}

		[Fact]
		public void An_older_save_with_no_tree_leaves_the_arrangement_alone()
		{
			var layout = NewLayout();
			layout.Load(new DockLayoutState(DockLayoutState.CurrentVersion, new()));
			Assert.Equal("row(col(a b) * c)", Shape(layout));
		}

		[Fact]
		public void An_item_new_to_an_old_save_goes_where_the_default_has_it()
		{
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "c", "d" }) layout.Add(id, id, null);
			layout.Tree.Load(Row(Tabs(1, "c"), Background(3), Tabs(1, "a")));     // the user swapped the sides
			layout.Tree.SetDefault(Row(Column(1, Tabs(1, "a"), Tabs(3, "b")), Background(3), Tabs(1, "c", "d")));
			Assert.Equal("row(c+d * col(a b))", Shape(layout));
			AssertRect(new DockRect(800, 200, 200, 600), RectOf(layout, "b"));
		}

		[Fact]
		public void Damaged_data_is_cleaned_not_thrown()
		{
			var layout = NewLayout();
			layout.Tree.Load(new DockNodeState { Kind = (DockNodeKind)77 });
			layout.Tree.Load(Row());
			layout.Tree.Load(Tabs(1));
			Assert.Equal("row(col(a b) * c)", Shape(layout));         // nothing usable in any of them

			layout.Tree.Load(new DockNodeState
			{
				Kind = DockNodeKind.Row,
				Share = double.NaN,
				Children = new() { null!, Tabs(-1, "a", "a", " "), Background(0), Background(), Tabs(1, "a"), Column(1), Row(Tabs(1, "b"), Tabs(1, "c")) },
			});
			Assert.Equal("row(a * b c)", Shape(layout));
			Assert.All(layout.Tree.Arrange(1000, 800, Free).Cells, c => Assert.True(c.Rect.Width > 0));
		}

		[Fact]
		public void An_id_no_item_has_is_kept_for_when_one_does()
		{
			var layout = new DockLayout();
			layout.Add("a", "A", null);
			layout.Tree.SetDefault(Row(Tabs(1, "a"), Tabs(1, "later"), Background(2)));
			Assert.Single(layout.Tree.Arrange(1000, 800, Free).Cells);
			layout.Add("later", "Later", null);
			Assert.Equal(2, layout.Tree.Arrange(1000, 800, Free).Cells.Count);
		}

		// -- A LAYOUT PER KEY --

		private static DockLayoutSet Keys(DockLayout layout) => new(layout, key => key.Select(c => c.ToString()));

		[Fact]
		public void Each_key_keeps_its_own_arrangement()
		{
			var layout = NewLayout(ids: "a b c");
			var set = Keys(layout);
			set.Switch("ab");
			layout.Dock(layout.Find("a")!, DockTarget.Window(DockSide.Right));
			var first = Shape(layout);
			set.Switch("abc");
			Assert.Equal(first, Shape(layout));                       // a first visit starts from what is on screen
			layout.Dock(layout.Find("a")!, DockTarget.Item("b", DockSide.Center));
			set.Switch("ab");
			foreach (var id in new[] { "a", "b", "c" }) Assert.True(layout.Tree.Contains(id));
			Assert.True(RectOf(layout, "a").X > RectOf(layout, "b").X);
			set.Switch("abc");
			Assert.Same(layout.Tree.TabsOf("a"), layout.Tree.TabsOf("b"));
		}

		[Fact]
		public void Bringing_a_layout_back_keeps_the_items_it_does_not_cover_near_their_neighbors()
		{
			var layout = NewLayout();
			var set = Keys(layout);
			set.Switch("ab");
			set.Switch("cd");
			layout.Dock(layout.Find("d")!, DockTarget.Item("c", DockSide.Bottom));
			set.Switch("ab");
			Assert.Equal("row(col(a b) * col(c d))", Shape(layout));
			Assert.Equal(400, RectOf(layout, "d").Height, 3);
		}

		[Fact]
		public void Reset_puts_the_keys_items_back_where_the_default_had_them_and_leaves_the_rest()
		{
			var layout = NewLayout(ids: "a b c");
			var set = Keys(layout);
			set.Switch("ab");
			layout.Dock(layout.Find("a")!, DockTarget.Item("c", DockSide.Center));
			layout.Dock(layout.Find("c")!, DockTarget.Window(DockSide.Bottom));
			layout.Find("b")!.Float();
			set.Reset();
			Assert.True(layout.Find("b")!.IsDocked);
			Assert.Equal("col(row(col(a b) *) c)", Shape(layout));
		}

		// -- ANYTHING THE USER MIGHT DO --

		[Fact]
		public void Thousands_of_random_moves_never_lose_an_item_overlap_or_leave_the_window()
		{
			var ids = "a b c d e f g".Split(' ');
			var random = new Random(20261224);
			var metrics = new DockMetrics(60, 40, 10, 4);
			for (int round = 0; round < 40; round++)
			{
				var layout = NewLayout(Row(Column(1, Tabs(1, "a"), Tabs(1, "b", "c")), Background(3), Column(1, Tabs(1, "d"), Tabs(1, "e", "f", "g"))), string.Join(" ", ids));
				for (int move = 0; move < 100; move++)
				{
					var item = layout.Find(ids[random.Next(ids.Length)])!;
					var side = (DockSide)random.Next(5);
					switch (random.Next(8))
					{
						case 0: item.IsVisible = !item.IsVisible; break;
						case 1: item.Float(); break;
						case 2: layout.Dock(item, DockTarget.Window(side)); break;
						case 3: layout.Dock(item, DockTarget.Background(side)); break;
						case 4: layout.Tree.SetShut(item.Id, random.Next(2) == 0); break;
						case 5:
							var lines = layout.Tree.Arrange(1600, 1000, metrics).Lines;
							if (lines.Count > 0) layout.Tree.BeginDrag(lines[random.Next(lines.Count)]).MoveTo(random.Next(-900, 900));
							break;
						default: layout.Dock(item, DockTarget.Item(ids[random.Next(ids.Length)], side)); break;
					}
					Check(layout, ids, metrics);
				}
				var json = JsonSerializer.Serialize(layout.Tree.Save());
				layout.Tree.Load(JsonSerializer.Deserialize<DockNodeState>(json));
				Assert.Equal(json, JsonSerializer.Serialize(layout.Tree.Save()));
			}
		}

		[Fact]
		public void Random_switching_between_keys_keeps_every_item_and_each_keys_own_items_as_they_were()
		{
			var ids = "a b c d e f g".Split(' ');
			var keys = new[] { "ab", "cde", "abcde", "fg" };
			var random = new Random(1224);
			var metrics = new DockMetrics(60, 40, 10, 4);
			var layout = NewLayout(Row(Column(1, Tabs(1, "a"), Tabs(1, "b", "f")), Background(3), Column(1, Tabs(1, "c"), Tabs(1, "d", "e", "g"))), string.Join(" ", ids));
			var set = Keys(layout);
			var left = new Dictionary<string, string>();
			for (int i = 0; i < 1500; i++)
			{
				if (set.CurrentKey != "")
				{
					for (int move = random.Next(4); move > 0; move--)
					{
						var item = layout.Find(set.CurrentKey[random.Next(set.CurrentKey.Length)].ToString())!;
						var side = (DockSide)random.Next(5);
						layout.Dock(item, random.Next(3) == 0 ? DockTarget.Window(side) : DockTarget.Item(ids[random.Next(ids.Length)], side));
					}
					left[set.CurrentKey] = JsonSerializer.Serialize(layout.Tree.Save()!.Only(id => set.CurrentKey.Contains(id)));
				}
				var key = keys[random.Next(keys.Length)];
				if (key == set.CurrentKey) set.Reset();
				else
				{
					set.Switch(key);
					if (left.TryGetValue(key, out var was)) Assert.Equal(was, JsonSerializer.Serialize(set.Remembered[key].Tree));
				}
				Check(layout, ids, metrics);
			}
		}

		private static void Check(DockLayout layout, string[] ids, DockMetrics metrics)
		{
			var held = new List<string>();
			var backgrounds = 0;
			Walk(layout.Tree.Root!, null);
			Assert.Equal(ids, held.OrderBy(i => i));
			Assert.Equal(1, backgrounds);

			var at = layout.Tree.Arrange(1600, 1000, metrics);
			Assert.Equal(layout.Items.Where(i => i.IsDocked).Select(i => i.Id).OrderBy(i => i), at.Cells.SelectMany(c => c.ItemIds).OrderBy(i => i));
			var rects = at.Cells.Select(c => c.Rect).Append(at.Background!.Value).ToList();
			foreach (var r in rects)
			{
				Assert.True(r.X >= -0.01 && r.Y >= -0.01 && r.Width >= 0 && r.Height >= 0 && r.X + r.Width <= 1600.01 && r.Y + r.Height <= 1000.01, r.ToString());
			}
			for (int i = 0; i < rects.Count; i++)
			{
				for (int j = i + 1; j < rects.Count; j++)
				{
					var (p, q) = (rects[i], rects[j]);
					bool apart = p.X + p.Width <= q.X + 0.01 || q.X + q.Width <= p.X + 0.01 || p.Y + p.Height <= q.Y + 0.01 || q.Y + q.Height <= p.Y + 0.01;
					Assert.True(apart, $"{p} overlaps {q} in {Shape(layout)}");
				}
			}

			void Walk(DockNode node, DockSplitNode? parent)
			{
				Assert.Same(parent, node.Parent);
				Assert.True(double.IsFinite(node.Share) && node.Share > 0);
				if (node is DockBackground center)
				{
					backgrounds++;
					held.AddRange(center.ItemIds);
				}
				else if (node is DockTabs tabs)
				{
					Assert.NotEmpty(tabs.ItemIds);
					Assert.Contains(tabs.ActiveId, tabs.ItemIds);
					held.AddRange(tabs.ItemIds);
				}
				else if (node is DockSplitNode split)
				{
					Assert.True(split.Children.Count > 1);
					foreach (var child in split.Children)
					{
						Assert.False(child is DockSplitNode inner && inner.IsRow == split.IsRow);
						Walk(child, split);
					}
				}
				else Assert.Fail("What is this?");
			}
		}
	}
}
