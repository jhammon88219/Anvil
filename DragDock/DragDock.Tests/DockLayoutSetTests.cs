using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock.Tests
{
	public class DockLayoutSetTests
	{
		private readonly DockLayout _layout = new();
		private readonly DockItem _a, _b;
		private readonly DockLayoutSet _set;

		// "one" covers a, "two" covers b, anything else covers both.
		public DockLayoutSetTests()
		{
			_a = _layout.Add("a", "A", null);
			_b = _layout.Add("b", "B", null);
			_set = NewSet(_layout);
		}

		private static DockLayoutSet NewSet(DockLayout layout) => new(layout, key => key switch
		{
			"one" => new[] { "a" },
			"two" => new[] { "b" },
			_ => new[] { "a", "b" },
		});

		[Fact]
		public void Each_key_comes_back_as_it_was_left()
		{
			_set.Switch("both");
			_a.Float();
			_a.FloatingBounds = new DockItemBounds(1, 2, 300, 200);
			_set.Switch("other");
			Assert.True(_a.IsFloating);                               // first time: as it is on screen
			_a.Dock();
			_b.Hide();

			_set.Switch("both");
			Assert.True(_a.IsFloating && _b.IsDocked);
			Assert.Equal(new DockItemBounds(1, 2, 300, 200), _a.FloatingBounds);
			_set.Switch("other");
			Assert.True(_a.IsDocked);
			Assert.False(_b.IsVisible);
		}

		[Fact]
		public void A_layout_holds_only_the_items_its_key_covers()
		{
			_set.Switch("one");
			_set.Switch("two");
			Assert.Equal(new[] { "a" }, _set.Remembered["one"].Items.Keys);
			_b.Hide();
			_set.Switch("one");
			Assert.False(_b.IsVisible);
		}

		[Fact]
		public void Switching_to_the_current_key_does_nothing_and_an_empty_key_is_refused()
		{
			_set.Switch("both");
			var raised = 0;
			_set.Switched += (_, _) => raised++;
			_set.Applied += (_, _) => raised++;
			_set.Switch("both");
			Assert.Equal(0, raised);
			Assert.Empty(_set.Remembered);
			Assert.Throws<ArgumentException>(() => _set.Switch(""));
		}

		[Fact]
		public void The_events_come_in_order_with_the_old_layout_still_on_screen_first()
		{
			_set.Switch("both");
			_a.Float();
			_set.Switch("other");
			_a.Dock();

			var seen = new List<string>();
			_set.Switched += (_, e) => seen.Add($"switched {e.OldKey}>{e.NewKey} {_a.State} {_set.IsApplying}");
			_set.Applying += (_, e) => seen.Add($"applying {e.Key} {_a.State} {_set.IsApplying} {e.IsReset}");
			_set.Applied += (_, e) => seen.Add($"applied {e.Key} {_a.State} {_set.IsApplying} {e.IsReset}");
			_set.Switch("both");
			_set.Reset();

			Assert.Equal(new[]
			{
				"switched other>both Docked False",
				"applying both Floating True False",
				"applied both Floating False False",
				"applying both Docked True True",
				"applied both Docked False True",
			}, seen);
		}

		[Fact]
		public void A_first_visit_applies_nothing()
		{
			var applied = 0;
			_set.Applying += (_, _) => applied++;
			_set.Applied += (_, _) => applied++;
			_set.Switch("both");
			Assert.Equal(0, applied);
		}

		[Fact]
		public void Reset_docks_the_current_keys_items_and_leaves_the_rest()
		{
			_set.Reset();                                             // no key yet: nothing to reset
			_set.Switch("both");
			_a.Float();
			_set.Switch("one");
			_a.Hide();
			_b.Hide();
			_set.Reset();
			Assert.True(_a.IsDocked);
			Assert.False(_b.IsVisible);
			_set.Switch("both");
			Assert.True(_a.IsFloating);
		}

		[Fact]
		public void What_was_saved_comes_back_in_a_new_set_without_moving_anything()
		{
			_set.Switch("both");
			_a.Float();
			_set.Switch("other");
			_a.Hide();

			var layout = new DockLayout();
			layout.Load(_layout.Save());
			var a = layout.Add("a", "A", null);
			layout.Add("b", "B", null);
			var set = NewSet(layout);
			set.Load(_set.CurrentKey, _set.Remembered.ToList());

			Assert.Equal("other", set.CurrentKey);
			Assert.False(a.IsVisible);
			set.Switch("both");
			Assert.True(a.IsFloating);
		}

		[Fact]
		public void Load_ignores_missing_and_damaged_entries()
		{
			_set.Load(null, null);
			Assert.Equal("", _set.CurrentKey);
			_set.Load("both", new Dictionary<string, DockLayoutState> { ["other"] = null! });
			Assert.Empty(_set.Remembered);
		}

		[Fact]
		public void A_failed_handler_does_not_leave_it_applying()
		{
			_set.Switch("both");
			_set.Applying += (_, _) => throw new InvalidOperationException();
			Assert.Throws<InvalidOperationException>(() => _set.Reset());
			Assert.False(_set.IsApplying);
		}

		// -- THE SIZES, when an item another key covers has moved (bugs.md, the side that came back wider) --

		// a on the left and b on the right of the background, or whatever is given, with a set of "one" (a) and "both".
		private static (DockLayout Layout, DockLayoutSet Set) Sized(DockNodeState? start = null)
		{
			var layout = new DockLayout();
			layout.Add("a", "A", null);
			layout.Add("b", "B", null);
			layout.Tree.SetDefault(start ?? DockNodeState.Row(DockNodeState.Tabs(0.2, "a"), DockNodeState.Background(0.6), DockNodeState.Tabs(0.2, "b")));
			return (layout, NewSet(layout));
		}

		private static DockRect Background(DockLayout layout) =>
			layout.Tree.Arrange(2400, 1000, new DockMetrics(100, 96, 32, 0, 100, 100)).Background!.Value;

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void A_side_keeps_its_width_when_the_other_sides_item_has_followed_another(bool isStacked)
		{
			var side = DockNodeState.Tabs(0.2, "a");
			var middle = DockNodeState.Background(0.6);
			var (layout, set) = Sized(isStacked ? DockNodeState.Column(1, side, middle, DockNodeState.Tabs(0.2, "b")) : null);
			set.Switch("one");
			layout.Find("b")!.Hide();
			var alone = Background(layout);

			set.Switch("both");
			layout.Find("b")!.Dock();
			layout.Dock(layout.Find("a")!, DockTarget.Item("b", isStacked ? DockSide.Right : DockSide.Bottom)); // so b's only neighbor is a
			set.Switch("one");
			layout.Find("b")!.Hide();
			Assert.Equal(alone.X, Background(layout).X, 3);
			Assert.Equal(alone.Y, Background(layout).Y, 3);
			Assert.Equal(alone.Width, Background(layout).Width, 3);
			Assert.Equal(alone.Height, Background(layout).Height, 3);
		}

		[Fact]
		public void A_row_inside_another_keeps_its_widths_too()
		{
			// Without d the inner row is a part of the outer one, and b's room must come along.
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "d", "e" }) layout.Add(id, id, null);
			layout.Tree.SetDefault(DockNodeState.Row(
				DockNodeState.Column(0.8, DockNodeState.Tabs(0.2, "d"),
					DockNodeState.Row(0.8, DockNodeState.Tabs(0.2, "a"), DockNodeState.Background(0.6), DockNodeState.Tabs(0.2, "b"))),
				DockNodeState.Tabs(0.2, "e")));
			var set = new DockLayoutSet(layout, _ => ["a", "e"]);
			set.Switch("x");
			layout.Dock(layout.Find("a")!, DockTarget.Item("b", DockSide.Bottom));
			layout.Find("b")!.Hide();
			layout.Find("d")!.Hide();
			set.Reset();
			Assert.Equal(2400 * 0.16, Background(layout).X, 3);
			Assert.Equal(2400 * 0.64, Background(layout).Width, 3);
		}

		[Fact]
		public void Going_back_and_forth_changes_no_size()
		{
			var (layout, set) = Sized();
			set.Switch("both");
			var both = Background(layout);
			for (var i = 0; i < 5; i++)
			{
				set.Switch("one");
				Assert.Equal(both, Background(layout));
				set.Switch("both");
				Assert.Equal(both, Background(layout));
			}
		}

		[Fact]
		public void Reset_gives_back_the_width_an_item_of_another_key_left()
		{
			var (layout, set) = Sized();
			set.Switch("one");
			layout.Dock(layout.Find("a")!, DockTarget.Item("b", DockSide.Bottom));
			layout.Find("b")!.Hide();
			set.Reset();
			Assert.Equal(480, Background(layout).X, 3);
			Assert.Equal(1920, Background(layout).Width, 3);
		}

		[Fact]
		public void A_layout_saved_before_it_noted_the_room_left_out_comes_back_as_it_did()
		{
			var (layout, set) = Sized();
			set.Switch("both");
			var old = DockNodeState.Row(DockNodeState.Tabs(0.2, "a"), DockNodeState.Background(0.6));
			set.Load("both", new Dictionary<string, DockLayoutState>
			{
				["one"] = new(DockLayoutState.CurrentVersion, new() { ["a"] = new(DockItemState.Docked, DockItemState.Docked, null) }) { Tree = old },
			});
			set.Switch("one");
			Assert.Equal(480, Background(layout).X, 3);
			Assert.Equal(1440, Background(layout).Width, 3);
		}
	}
}
