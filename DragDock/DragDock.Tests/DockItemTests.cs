using System.Collections.Generic;

namespace DragDock.Tests
{
	public class DockItemTests
	{
		[Fact]
		public void The_group_can_change_and_says_so_without_anything_to_save()
		{
			var layout = new DockLayout();
			var item = layout.Add("console", "Console", null, "One");
			int saves = 0;
			layout.Changed += (_, _) => saves++;
			var said = new System.Collections.Generic.List<string?>();
			item.PropertyChanged += (_, e) => said.Add(e.PropertyName);
			item.Group = "Two";
			item.Group = "Two";
			Assert.Equal("Two", item.Group);
			Assert.Equal(new[] { nameof(DockItem.Group) }, said);
			Assert.Equal(0, saves);
		}

		private static DockItem NewItem() => new DockLayout().Add("cards", "Warning Cards", viewModel: null);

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

		[Fact]
		public void Availability_changes_leave_the_state_alone_and_are_not_layout_changes()
		{
			var layout = new DockLayout();
			var item = layout.Add("cards", "Warning Cards", viewModel: null);
			item.Float();
			var layoutChanges = 0;
			var availabilityChanges = 0;
			var names = new List<string?>();
			layout.Changed += (_, _) => layoutChanges++;
			item.AvailabilityChanged += (_, _) => availabilityChanges++;
			item.PropertyChanged += (_, e) => names.Add(e.PropertyName);

			Assert.True(item.IsAvailable);
			item.IsAvailable = false;
			item.IsAvailable = false;

			Assert.False(item.IsAvailable);
			Assert.Equal(DockItemState.Floating, item.State);
			Assert.Equal(1, availabilityChanges);
			Assert.Equal(new[] { nameof(DockItem.IsAvailable) }, names);
			Assert.Equal(0, layoutChanges);
		}

		[Fact]
		public void Disabling_an_item_leaves_its_place_alone_and_is_not_a_layout_change()
		{
			var layout = new DockLayout();
			var item = layout.Add("cards", "Warning Cards", viewModel: null);
			item.Float();
			var layoutChanges = 0;
			var names = new List<string?>();
			layout.Changed += (_, _) => layoutChanges++;
			item.PropertyChanged += (_, e) => names.Add(e.PropertyName);

			Assert.True(item.IsEnabled);
			item.IsEnabled = false;
			item.IsEnabled = false;

			Assert.True(item.IsFloating);
			Assert.Equal(new[] { nameof(DockItem.IsEnabled) }, names);
			Assert.Equal(0, layoutChanges);
		}

		[Fact]
		public void Loading_another_layout_never_gives_a_new_frame_to_a_window_about_to_close()
		{
			var layout = new DockLayout();
			var item = layout.Add("cards", "Warning Cards", viewModel: null);
			item.FloatingBounds = new DockItemBounds(9, 9, 90, 90);
			var docked = layout.Save();
			item.FloatingBounds = new DockItemBounds(1, 1, 10, 10);
			item.Float();
			var floating = layout.Save();

			var statesAtFrameChange = new List<DockItemState>();
			item.FloatingBoundsChanged += (_, _) => statesAtFrameChange.Add(item.State);
			layout.Load(docked);
			layout.Load(floating);
			Assert.Equal(new[] { DockItemState.Docked, DockItemState.Docked }, statesAtFrameChange);
			Assert.True(item.IsFloating);
		}

		[Fact]
		public void Availability_is_not_saved()
		{
			var layout = new DockLayout();
			var item = layout.Add("cards", "Warning Cards", viewModel: null);
			item.Float();
			item.IsAvailable = false;

			var restored = new DockLayout();
			restored.Load(layout.Save());
			var again = restored.Add("cards", "Warning Cards", viewModel: null);

			Assert.True(again.IsAvailable);
			Assert.Equal(DockItemState.Floating, again.State);
		}
	}
}
