using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DragDock.Tests
{
	/// <summary>Taking an item out of the layout, remembered or forgotten (DockLayout.Remove).</summary>
	public class DockRemoveTests
	{
		private readonly DockLayout _layout = new();
		private readonly DockItem _a, _b, _c;

		// a and b are tabs on the left, c is on the right.
		public DockRemoveTests()
		{
			_a = _layout.Add("a", "A", null);
			_b = _layout.Add("b", "B", null);
			_c = _layout.Add("c", "C", null);
			_layout.Tree.SetDefault(DockNodeState.Row(DockNodeState.Tabs(0.2, "a", "b"), DockNodeState.Background(0.5), DockNodeState.Tabs(0.3, "c")));
		}

		// The items by id: the order they were added in is not saved.
		private static string Json(DockLayout layout)
		{
			var state = layout.Save();
			return JsonSerializer.Serialize(state with { Items = state.Items.OrderBy(i => i.Key).ToDictionary(i => i.Key, i => i.Value) });
		}

		private double BackgroundWidth => _layout.Tree.Arrange(1000, 800, new DockMetrics(0, 0, 0, 0, 0, 0)).Background!.Value.Width;

		private IEnumerable<string> Shown => _layout.Tree.Shown.SelectMany(_layout.Tree.ShownIn);

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void A_removed_item_is_gone_and_the_others_stay(bool forget)
		{
			var removed = new List<DockItem>();
			_layout.ItemRemoved += (_, item) => removed.Add(item);

			Assert.True(_layout.Remove(_a, forget));

			Assert.Equal(new[] { _b, _c }, _layout.Items);
			Assert.Null(_layout.Find("a"));
			Assert.Equal(new[] { "b", "c" }, Shown);
			Assert.True(_layout.IsOpen(_b));                          // the tab beside it is in front now
			Assert.Equal(_a, Assert.Single(removed));
			Assert.False(_layout.Remove(_a, forget));                 // only once
			Assert.Single(removed);
		}

		[Fact]
		public void Remembered_is_nothing_to_save_and_comes_back_where_it_was()
		{
			_layout.Tree.MoveTab("a", "b");
			var before = Json(_layout);
			var saves = 0;
			_layout.Changed += (_, _) => saves++;
			_layout.Tree.Changed += (_, _) => saves++;

			_layout.Remove(_a);
			Assert.Equal(before, Json(_layout));
			Assert.Equal(0, saves);

			var again = _layout.Add("a", "A", null);
			Assert.NotSame(_a, again);
			Assert.Equal(before, Json(_layout));
			Assert.Equal(new[] { "b", "a", "c" }, Shown);
			Assert.True(_layout.IsOpen(again));
		}

		[Fact]
		public void A_remembered_floating_item_floats_again_with_the_same_neighbors()
		{
			_layout.Float(_layout.GroupOf(_a));
			_a.FloatingBounds = new DockItemBounds(1, 2, 300, 200);

			_layout.Remove(_a);
			Assert.Equal("b", _layout.Floats.ActiveIn(_layout.Floats.Of("b")!));

			var again = _layout.Add("a", "A", null);
			Assert.True(again.IsFloating);
			Assert.Equal(new DockItemBounds(1, 2, 300, 200), again.FloatingBounds);
			Assert.Equal(new[] { again, _b }, _layout.GroupOf(again).Items);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void Forgotten_leaves_nothing_behind_and_says_to_save(bool floats)
		{
			if (floats) _layout.Float(_layout.GroupOf(_a));
			var saves = new List<string>();
			_layout.Changed += (_, _) => saves.Add(Json(_layout));

			_layout.Remove(_a, forget: true);

			Assert.DoesNotContain("\"a\"", Assert.Single(saves));     // gone already when the app is told to save
			Assert.False(_layout.Tree.Contains("a"));
			Assert.Null(_layout.Floats.Of("a"));
			var again = _layout.Add("a", "A", null);
			Assert.True(again.IsDocked);
			Assert.False(_layout.IsOpen(again));                      // it has no place
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void Its_room_goes_to_the_background(bool forget)
		{
			Assert.Equal(500, BackgroundWidth, 3);
			_layout.Remove(_c, forget);
			Assert.Equal(800, BackgroundWidth, 3);
		}

		[Fact]
		public void The_only_item_of_a_floating_window_takes_the_window_with_it()
		{
			_c.Float();
			_layout.Remove(_c);
			Assert.Null(_layout.AllIn(_layout.Floats.Of("c")!));      // kept for it, and shows nothing

			_layout.Add("c", "C", null);
			_layout.Remove(_layout.Find("c")!, forget: true);
			Assert.Empty(_layout.Floats.All);
		}

		[Fact]
		public void It_is_not_in_use_any_more_nor_somewhere_to_go_to()
		{
			_layout.Use(_a);
			var raised = 0;
			_layout.InUseChanged += (_, _) => raised++;

			_layout.Remove(_a);

			Assert.Null(_layout.InUse);
			Assert.Equal(1, raised);
			Assert.DoesNotContain(_a, _layout.LastUsed());
			_layout.Use(_a);
			Assert.Null(_layout.InUse);
		}

		[Fact]
		public void Doing_something_with_a_removed_item_changes_nothing()
		{
			var group = _layout.GroupOf(_a);                          // a menu was opened on it
			_layout.Remove(_a, forget: true);
			var before = Json(_layout);
			var saves = 0;
			_layout.Changed += (_, _) => saves++;

			_layout.Float(group);
			_layout.DockBack(group);
			_layout.BringToFront(_a);
			Assert.False(_layout.Dock(_a, DockTarget.Window(DockSide.Left)));
			_a.Float();
			_a.Hide();

			Assert.Equal(before, Json(_layout));
			Assert.Equal(0, saves);
		}

		[Fact]
		public void An_app_can_remove_an_item_when_it_hears_that_it_was_hidden()
		{
			_layout.Changed += (_, item) => { if (item.State == DockItemState.Hidden) _layout.Remove(item, forget: true); };

			_layout.Hide(DockGroup.Only(_a));

			Assert.Equal(new[] { _b, _c }, _layout.Items);
			Assert.False(_layout.IsArranging);
			Assert.DoesNotContain("\"a\"", Json(_layout));
		}

		[Fact]
		public void Removing_the_backgrounds_item_makes_the_background_the_background_again()
		{
			var page = _layout.AddBackground("page", "Page", null);
			page.Dock();
			_layout.PutInCenter(_a);
			Assert.True(_layout.Tree.IsCenterOpen);

			_layout.Remove(page);

			Assert.Null(_layout.BackgroundItem);
			Assert.False(_layout.Tree.IsCenterOpen);
			Assert.True(_a.IsWaiting);
			Assert.True(_layout.AddBackground("page", "Page", null).IsDocked);
			Assert.True(_a.IsVisible);
		}

		// -- THE ARRANGEMENTS KEPT OF THE LAYOUT --

		private (DockLayoutSet Set, DockNamedLayouts Names) Kept()
		{
			var set = new DockLayoutSet(_layout, _ => _layout.Items.Select(i => i.Id));
			set.Switch("day");
			set.Switch("night");
			return (set, new DockNamedLayouts(_layout, set, "Default"));
		}

		private static string Json(DockLayoutSet set, DockNamedLayouts names) => JsonSerializer.Serialize(set.Remembered) + JsonSerializer.Serialize(names.ToState());

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void Forgotten_is_gone_from_every_kept_arrangement_and_remembered_is_not(bool forget)
		{
			var (set, names) = Kept();
			names.SaveAs("Mine");
			names.SaveAs("Other");
			Assert.Contains("\"a\"", Json(set, names));
			var told = 0;
			names.Changed += (_, _) => told++;

			_layout.Remove(_a, forget);

			Assert.Equal(!forget, Json(set, names).Contains("\"a\""));
			Assert.Equal(forget ? 1 : 0, told);
			set.Switch("day");
			Assert.Equal(new[] { "b", "c" }, Shown);
		}

		[Theory]
		[InlineData(false, "a")]
		[InlineData(true, "a")]
		[InlineData(false, "c")]
		[InlineData(true, "c")]
		public void Removing_an_item_is_no_unsaved_change_of_the_users(bool forget, string id)
		{
			var (set, names) = Kept();
			names.IsAutoSaved = false;

			_layout.Remove(_layout.Find(id)!, forget);

			Assert.False(names.HasChanges);
			set.Switch("day");
			Assert.False(names.HasChanges);
			_b.Hide();
			Assert.True(names.HasChanges);
			names.GoBack();
			Assert.True(_b.IsVisible);
		}

		[Fact]
		public void Forgetting_an_item_keeps_the_users_other_unsaved_changes()
		{
			var (_, names) = Kept();
			names.IsAutoSaved = false;
			_b.Hide();

			_layout.Remove(_a, forget: true);

			Assert.True(names.HasChanges);
			names.GoBack();
			Assert.True(_b.IsVisible);
			Assert.False(names.HasChanges);
		}
	}
}
