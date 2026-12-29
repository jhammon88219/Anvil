using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>The app's background as a section, and the center: the place it leaves, which is always there.</summary>
	public class DockCenterTests
	{
		private static readonly DockMetrics Free = new(0, 0, 0, 0);

		// a on the left, the center with the background's own item, b on the right.
		private static DockNodeState Usual() => Row(Tabs(2, "a"), Background(6, "map"), Tabs(2, "b"));

		private static DockLayout NewLayout(bool isSection = true, DockLayoutState? saved = null)
		{
			var layout = new DockLayout();
			layout.Load(saved);
			layout.Add("a", "A", null);
			layout.Add("b", "B", null);
			layout.Add("c", "C", null).Hide();
			layout.AddBackground("map", "Map", null).Least = new DockLeast(240, 180);
			layout.Tree.SetDefault(Usual());
			if (isSection) Map(layout).Show();
			return layout;
		}

		private static DockItem Map(DockLayout layout) => layout.BackgroundItem!;

		private static DockArrangement Arranged(DockLayout layout, DockMetrics? metrics = null) => layout.Tree.Arrange(1000, 800, metrics ?? Free);

		private static DockCell? CellOf(DockLayout layout, string id) => Arranged(layout).Cells.SingleOrDefault(c => c.ItemIds.Contains(id));

		private static bool ToCenter(DockLayout layout, string id) => layout.PutInCenter(layout.Find(id)!);

		private static DockLayoutState? Again(DockLayoutState state) => JsonSerializer.Deserialize<DockLayoutState>(JsonSerializer.Serialize(state));

		// -- THE SWITCH --

		[Fact]
		public void It_starts_as_the_background_and_is_a_section_in_the_same_place_when_switched()
		{
			var layout = NewLayout(isSection: false);
			Assert.False(Map(layout).IsVisible);
			Assert.False(layout.Tree.IsCenterOpen);
			var room = Arranged(layout).Background!.Value;
			Assert.Null(CellOf(layout, "map"));

			Map(layout).IsVisible = true;
			var cell = CellOf(layout, "map")!;
			Assert.True(layout.Tree.IsCenterOpen && cell.IsCenter);
			Assert.Equal(room, cell.Rect);
			Assert.Null(Arranged(layout).Background);
			Assert.Null(Arranged(layout).EmptyCenter);
		}

		[Fact]
		public void Switched_there_and_back_it_has_the_place_and_size_it_had()
		{
			var layout = NewLayout();
			layout.Dock(Map(layout), DockTarget.Item("a", DockSide.Bottom));
			var place = CellOf(layout, "map")!.Rect;

			Map(layout).Hide();
			Assert.NotNull(Arranged(layout).Background);
			Assert.Null(CellOf(layout, "map"));
			Map(layout).Show();
			Assert.Equal(place, CellOf(layout, "map")!.Rect);
		}

		[Fact]
		public void Asked_for_as_a_section_it_comes_in_front_of_its_tabs()
		{
			var layout = NewLayout();
			ToCenter(layout, "a");
			Map(layout).Hide();
			Map(layout).Show();
			Assert.Equal("map", CellOf(layout, "map")!.ActiveId);
		}

		[Fact]
		public void It_never_floats()
		{
			var layout = NewLayout();
			Map(layout).Float();
			layout.Float(DockGroup.Only(Map(layout)));
			Assert.True(Map(layout).IsDocked);

			// Out of tabs with it, the others float and it stays; with it in front, nothing goes.
			ToCenter(layout, "a");
			layout.Float(layout.GroupOf(layout.Find("a")!));
			Assert.True(Map(layout).IsDocked && layout.Find("a")!.IsFloating);
			layout.Find("a")!.Dock();
			layout.BringToFront(Map(layout));
			layout.Float(layout.GroupOf(Map(layout)));
			Assert.True(Map(layout).IsDocked && layout.Find("a")!.IsDocked);

			layout.Find("b")!.Float();
			Assert.False(layout.DockIn(layout.Floats.Of("b")!, DockGroup.Only(Map(layout)), DockTarget.Item("b", DockSide.Center)));
			Assert.True(Map(layout).IsDocked);
		}

		[Fact]
		public void A_saved_file_that_says_it_floats_docks_it()
		{
			var saved = new DockLayoutState(DockLayoutState.CurrentVersion, new() { ["map"] = new(DockItemState.Floating, DockItemState.Floating, null) });
			Assert.True(Map(NewLayout(isSection: false, saved)).IsDocked);
		}

		[Fact]
		public void There_is_only_one() =>
			Assert.Throws<InvalidOperationException>(() => NewLayout().AddBackground("other", "Other", null));

		// -- THE CENTER --

		[Fact]
		public void The_center_stays_open_with_nothing_in_it_and_takes_any_section()
		{
			var layout = NewLayout();
			layout.Dock(Map(layout), DockTarget.Item("b", DockSide.Center));
			Assert.NotNull(Arranged(layout).EmptyCenter);
			Assert.False(CellOf(layout, "map")!.IsCenter);

			Assert.True(ToCenter(layout, "a"));
			Assert.True(CellOf(layout, "a")!.IsCenter);
			Assert.Null(Arranged(layout).EmptyCenter);

			layout.Find("a")!.Float();
			Assert.NotNull(Arranged(layout).EmptyCenter);

			Assert.True(ToCenter(layout, "map")); // "Bring it back"
			Assert.True(CellOf(layout, "map")!.IsCenter);
			Assert.False(ToCenter(layout, "map"));
		}

		[Fact]
		public void Nothing_docks_in_the_center_while_the_background_shows_there()
		{
			var layout = NewLayout(isSection: false);
			Assert.False(ToCenter(layout, "a"));
			Assert.False(layout.Dock(layout.Find("a")!, DockTarget.Item("map", DockSide.Center)));
			Assert.True(layout.Dock(layout.Find("a")!, DockTarget.Background(DockSide.Bottom)));
		}

		[Fact]
		public void The_center_and_the_backgrounds_section_never_shut()
		{
			var layout = NewLayout();
			layout.Dock(layout.Find("a")!, DockTarget.Background(DockSide.Bottom));
			layout.Tree.SetShut("map", true);
			Assert.False(CellOf(layout, "map")!.IsShut);

			layout.Dock(Map(layout), DockTarget.Item("b", DockSide.Bottom)); // in a stack of its own, with its least size
			layout.Tree.SetShut("map", true);
			Assert.False(CellOf(layout, "map")!.IsShut);
			layout.Tree.SetShut("b", true);
			Assert.True(CellOf(layout, "b")!.IsShut);
		}

		[Fact]
		public void It_keeps_its_own_least_size_wherever_it_is()
		{
			var layout = NewLayout();
			layout.Dock(Map(layout), DockTarget.Item("b", DockSide.Bottom));
			var metrics = new DockMetrics(100, 50, 32, 0);
			for (var side = 0; side < 2; side++)
			{
				foreach (var line in Arranged(layout, metrics).Lines.ToList())
				{
					// Every line all the way, one way and then the other.
					layout.Tree.BeginDrag(line).MoveTo(side == 0 ? 5000 : -5000);
					var least = Arranged(layout, metrics).Cells.Single(c => c.ItemIds.Contains("map")).Rect;
					Assert.True(least.Width >= 239.9 && least.Height >= 179.9, $"{least}");
				}
			}
		}

		// -- WAITING --

		[Fact]
		public void Sections_in_the_center_wait_while_the_background_shows_there_and_come_back_in_order()
		{
			var layout = NewLayout();
			ToCenter(layout, "a");
			ToCenter(layout, "b");
			layout.BringToFront(layout.Find("a")!);
			layout.Use(layout.Find("a"));
			var before = CellOf(layout, "map")!;
			var heard = new List<string?>();
			layout.Find("a")!.PropertyChanged += (_, e) => heard.Add(e.PropertyName);

			Map(layout).Hide();
			Assert.True(layout.Find("a")!.IsWaiting && layout.Find("a")!.IsDocked && !layout.Find("a")!.IsVisible);
			Assert.Contains(nameof(DockItem.IsVisible), heard);
			Assert.Empty(Arranged(layout).Cells);
			Assert.Null(layout.InUse);
			Assert.False(layout.IsOpen(layout.Find("a")!));

			layout.Find("a")!.IsVisible = false; // a menu's tick that says back what it heard
			Assert.True(layout.Find("a")!.IsDocked);

			Map(layout).Show();
			Assert.Equal(before.ItemIds, CellOf(layout, "map")!.ItemIds);
			Assert.True(layout.Find("a")!.IsVisible);
		}

		[Fact]
		public void One_that_waits_floats_when_it_is_asked_for_and_keeps_its_place()
		{
			var layout = NewLayout();
			ToCenter(layout, "a");
			ToCenter(layout, "b");
			Map(layout).Hide();
			layout.Find("a")!.IsVisible = true;
			layout.Open(layout.Find("b")!);
			Assert.True(layout.Find("a")!.IsFloating && layout.Find("b")!.IsFloating);

			// Docked again now, it goes beside the background: its old place cannot be seen.
			layout.DockBack(DockGroup.Only(layout.Find("a")!));
			Assert.True(layout.Find("a")!.IsVisible);
			Assert.False(CellOf(layout, "a")!.IsCenter);

			Map(layout).Show();
			layout.DockBack(DockGroup.Only(layout.Find("b")!));
			Assert.True(CellOf(layout, "b")!.IsCenter);
		}

		// -- THE LIST, SAVING --

		[Fact]
		public void The_list_has_the_background_once()
		{
			var layout = NewLayout();
			Assert.DoesNotContain(null, layout.LastUsed());
			Assert.Contains(Map(layout), layout.LastUsed());
			Map(layout).Hide();
			Assert.Contains(null, layout.LastUsed());
			Assert.DoesNotContain(Map(layout), layout.LastUsed());
		}

		[Fact]
		public void It_is_saved_with_what_is_in_the_center()
		{
			var layout = NewLayout();
			ToCenter(layout, "a");
			layout.Tree.MoveTab("a", "map");
			var again = NewLayout(isSection: false, Again(layout.Save()));
			Assert.True(Map(again).IsVisible);
			Assert.Equal(["a", "map"], CellOf(again, "map")!.ItemIds);
			Assert.Equal(CellOf(layout, "map")!.ActiveId, CellOf(again, "map")!.ActiveId);

			Map(layout).Hide();
			again = NewLayout(isSection: false, Again(layout.Save()));
			Assert.True(again.Find("a")!.IsWaiting);
			Map(again).Show();
			Assert.Equal(["a", "map"], CellOf(again, "map")!.ItemIds);
		}

		[Fact]
		public void A_layout_saved_before_there_was_a_section_for_it_keeps_the_background()
		{
			var old = new DockLayoutState(DockLayoutState.CurrentVersion, new()
			{
				["a"] = new(DockItemState.Docked, DockItemState.Docked, null),
				["b"] = new(DockItemState.Docked, DockItemState.Docked, null),
			}) { Tree = Row(Background(7), Column(3, Tabs(1, "a"), Tabs(1, "b"))) };
			var layout = NewLayout(isSection: false, Again(old));
			Assert.False(Map(layout).IsVisible);
			Assert.Equal(700, Arranged(layout).Background!.Value.Width, 3);
			Map(layout).Show();
			Assert.True(CellOf(layout, "map")!.IsCenter);
			Assert.Equal(700, CellOf(layout, "map")!.Rect.Width, 3);
		}

		[Fact]
		public void What_is_in_the_center_counts_as_a_change()
		{
			var layout = NewLayout();
			var before = Again(layout.Save())!;
			Assert.True(DockLayoutCompare.AreSame(before, layout.Save()));
			ToCenter(layout, "a");
			Assert.False(DockLayoutCompare.AreSame(before, layout.Save()));
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void Reset_puts_all_in_place_and_leaves_the_switch(bool isSection)
		{
			var layout = NewLayout();
			var set = new DockLayoutSet(layout, _ => ["a", "b", "map"]);
			set.Switch("one");
			layout.Dock(Map(layout), DockTarget.Item("b", DockSide.Center));
			ToCenter(layout, "a");
			Map(layout).IsVisible = isSection;
			set.Reset();
			Assert.Equal(isSection, Map(layout).IsVisible);
			Assert.True(layout.Tree.IsInCenter("map"));
			Assert.False(layout.Tree.IsInCenter("a"));
			Assert.True(layout.Find("a")!.IsVisible);
		}

		[Fact]
		public void Each_key_keeps_its_own_switch()
		{
			var layout = NewLayout(isSection: false);
			var set = new DockLayoutSet(layout, _ => ["a", "b", "map"]);
			set.Switch("one");
			set.Switch("two");
			Map(layout).Show();
			set.Switch("one");
			Assert.False(Map(layout).IsVisible);
			set.Switch("two");
			Assert.True(Map(layout).IsVisible);
		}
	}
}
