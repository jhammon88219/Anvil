using System.Collections.Generic;
using System.Text.Json;

namespace DragDock.Tests
{
	/// <summary>Freezing the style of a section whose view has several.</summary>
	public class DockItemStyleTests
	{
		private enum Look { Lines, Cards }

		private readonly DockLayout _layout = new();
		private readonly DockItem _item;

		public DockItemStyleTests() => _item = _layout.Add("notes", "Notes", null);

		private static DockLayoutState Saved(DockLayoutItemState item) =>
			new(DockLayoutState.CurrentVersion, new Dictionary<string, DockLayoutItemState> { ["notes"] = item });

		[Fact]
		public void A_view_that_never_asks_has_no_styles_to_freeze()
		{
			_item.IsStyleFrozen = true;
			Assert.False(_item.HasStyles || _item.IsStyleFrozen);
			Assert.Null(_item.FrozenStyle);
		}

		[Fact]
		public void The_style_goes_by_size_until_it_is_frozen_and_again_after()
		{
			Assert.Equal(Look.Lines, _item.StyleFor(Look.Lines));
			Assert.True(_item.HasStyles);
			Assert.Equal(Look.Cards, _item.StyleFor(Look.Cards));
			_item.StyleFor(Look.Lines);

			_item.IsStyleFrozen = true;
			Assert.Equal(Look.Lines, _item.StyleFor(Look.Cards));
			Assert.True(_item.IsStyleFrozen);

			_item.IsStyleFrozen = false;
			Assert.Equal(Look.Cards, _item.StyleFor(Look.Cards));
		}

		[Fact]
		public void A_copy_of_the_view_that_is_not_on_screen_does_not_say_which_style_is_frozen()
		{
			_item.StyleFor(Look.Lines);
			Assert.Equal(Look.Cards, _item.StyleFor(Look.Cards, isOnScreen: false));
			_item.IsStyleFrozen = true;
			Assert.Equal(nameof(Look.Lines), _item.FrozenStyle);
			Assert.Equal(Look.Lines, _item.StyleFor(Look.Cards, isOnScreen: false));
		}

		[Fact]
		public void Freezing_is_something_to_save_and_a_style_by_size_is_not()
		{
			int saves = 0, changes = 0;
			_layout.SaveNeeded += (_, _) => saves++;
			_layout.Changed += (_, _) => changes++;
			_item.StyleFor(Look.Lines);
			_item.StyleFor(Look.Cards);
			Assert.Equal(0, saves);
			_item.IsStyleFrozen = true;
			_item.IsStyleFrozen = true;
			Assert.Equal(1, saves);
			_item.IsStyleFrozen = false;
			Assert.Equal(2, saves);
			Assert.Equal(0, changes); // it did not move
		}

		[Fact]
		public void The_switch_hears_of_both_what_it_shows_and_whether_it_shows()
		{
			var said = new List<string?>();
			_item.PropertyChanged += (_, e) => said.Add(e.PropertyName);
			_item.StyleFor(Look.Lines);
			Assert.Contains(nameof(DockItem.HasStyles), said);
			said.Clear();
			_item.IsStyleFrozen = true;
			Assert.Contains(nameof(DockItem.IsStyleFrozen), said);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void A_frozen_style_comes_back_after_a_restart(bool loadFirst)
		{
			_item.StyleFor(Look.Lines);
			_item.IsStyleFrozen = true;
			var saved = JsonSerializer.Deserialize<DockLayoutState>(JsonSerializer.Serialize(_layout.Save()));

			var next = new DockLayout();
			if (loadFirst) next.Load(saved);
			var item = next.Add("notes", "Notes", null);
			if (!loadFirst) next.Load(saved);
			Assert.Equal(Look.Lines, item.StyleFor(Look.Cards));
			Assert.True(item.IsStyleFrozen);
		}

		[Fact]
		public void A_layout_saved_before_there_were_frozen_styles_still_loads()
		{
			var saved = JsonSerializer.Deserialize<DockLayoutState>(
				"""{"Version":1,"Items":{"notes":{"State":1,"ShownState":1,"FloatingBounds":null}}}""");
			_item.StyleFor(Look.Lines);
			_item.IsStyleFrozen = true;
			_layout.Load(saved);
			Assert.Null(_item.FrozenStyle);
			Assert.Equal(DockItemState.Floating, _item.State);
		}

		[Theory]
		[InlineData("Poster")]
		[InlineData("0")]
		[InlineData(" ")]
		public void A_frozen_style_the_view_does_not_have_goes_by_size_and_can_be_frozen_anew(string unknown)
		{
			_layout.Load(Saved(new(DockItemState.Docked, DockItemState.Docked, null) { FrozenStyle = unknown }));
			Assert.Equal(Look.Cards, _item.StyleFor(Look.Cards));
			Assert.False(_item.IsStyleFrozen);
			_item.IsStyleFrozen = true;
			Assert.Equal(nameof(Look.Cards), _item.FrozenStyle);
		}

		[Fact]
		public void Each_key_has_its_own_and_a_reset_lets_go_of_it()
		{
			_layout.Tree.SetDefault(DockNodeState.Row(DockNodeState.Tabs(1, "notes"), DockNodeState.Background(1)));
			var set = new DockLayoutSet(_layout, _ => new[] { "notes" });
			set.Switch("one");
			_item.StyleFor(Look.Lines);
			_item.IsStyleFrozen = true;
			set.Switch("two");
			_item.IsStyleFrozen = false;
			set.Switch("one");
			Assert.Equal(nameof(Look.Lines), _item.FrozenStyle);
			set.Reset();
			Assert.Null(_item.FrozenStyle);
		}

		[Fact]
		public void Freezing_changes_a_named_layout()
		{
			var set = new DockLayoutSet(_layout, _ => new[] { "notes" });
			set.Switch("one");
			var names = new DockNamedLayouts(_layout, set, "Default") { IsAutoSaved = false };
			_item.StyleFor(Look.Lines);
			Assert.False(names.HasChanges);
			_item.IsStyleFrozen = true;
			Assert.True(names.HasChanges);
			_item.IsStyleFrozen = false;
			Assert.False(names.HasChanges);
		}
	}
}
