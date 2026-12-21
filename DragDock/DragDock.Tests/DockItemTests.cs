using System.Collections.Generic;

namespace DragDock.Tests
{
	public class DockItemTests
	{
		private static DockItem NewItem() => new DockLayout().Add("cards", "Warning Cards", "nowcast", viewModel: null);

		[Fact]
		public void A_new_item_starts_docked_and_visible()
		{
			var item = NewItem();

			Assert.Equal(DockItemState.Docked, item.State);
			Assert.Equal(DockItemState.Docked, item.ShownState);
			Assert.True(item.IsDocked);
			Assert.False(item.IsFloating);
			Assert.True(item.IsVisible);
			Assert.Null(item.FloatingBounds);
		}

		[Fact]
		public void Float_and_dock_move_the_item_both_ways()
		{
			var item = NewItem();

			item.Float();
			Assert.Equal(DockItemState.Floating, item.State);
			Assert.True(item.IsFloating);

			item.Dock();
			Assert.Equal(DockItemState.Docked, item.State);
			Assert.True(item.IsDocked);
		}

		[Theory]
		[InlineData(false, DockItemState.Docked)]
		[InlineData(true, DockItemState.Floating)]
		public void Show_puts_a_hidden_item_back_where_it_was(bool floatFirst, DockItemState expected)
		{
			var item = NewItem();
			if (floatFirst) item.Float();

			item.Hide();
			Assert.Equal(DockItemState.Hidden, item.State);
			Assert.False(item.IsVisible);
			Assert.Equal(expected, item.ShownState);

			item.Show();
			Assert.Equal(expected, item.State);
		}

		[Fact]
		public void IsVisible_set_hides_and_shows_like_a_menu_toggle()
		{
			var item = NewItem();
			item.Float();

			item.IsVisible = false;
			Assert.Equal(DockItemState.Hidden, item.State);

			item.IsVisible = true;
			Assert.Equal(DockItemState.Floating, item.State);
		}

		[Fact]
		public void Float_or_dock_from_hidden_shows_the_item_there()
		{
			var item = NewItem();
			item.Hide();
			item.Float();
			Assert.Equal(DockItemState.Floating, item.State);

			item.Hide();
			item.Dock();
			Assert.Equal(DockItemState.Docked, item.State);
		}

		[Fact]
		public void Repeating_an_operation_changes_nothing_and_raises_nothing()
		{
			var item = NewItem();
			var raised = 0;
			item.StateChanged += (_, _) => raised++;

			item.Dock();
			item.Show();
			Assert.Equal(0, raised);

			item.Hide();
			item.Hide();
			Assert.Equal(1, raised);
		}

		[Fact]
		public void Floating_bounds_survive_docking_and_hiding()
		{
			var item = NewItem();
			var bounds = new DockItemBounds(100, 200, 480, 300);
			item.Float();
			item.FloatingBounds = bounds;

			item.Dock();
			item.Hide();
			item.Float();

			Assert.Equal(bounds, item.FloatingBounds);
		}

		[Fact]
		public void A_state_change_raises_property_changed_for_every_derived_property()
		{
			var item = NewItem();
			var names = new List<string?>();
			item.PropertyChanged += (_, e) => names.Add(e.PropertyName);

			item.Float();

			Assert.Contains(nameof(DockItem.State), names);
			Assert.Contains(nameof(DockItem.ShownState), names);
			Assert.Contains(nameof(DockItem.IsDocked), names);
			Assert.Contains(nameof(DockItem.IsFloating), names);
			Assert.Contains(nameof(DockItem.IsVisible), names);
		}
	}
}
