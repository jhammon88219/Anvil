using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DragDock.Tests
{
	public class DockLayoutTests
	{
		private static readonly DockItemBounds SomeBounds = new(-1200, 40, 480, 320);

		[Fact]
		public void Add_keeps_order_and_find_returns_the_item()
		{
			var layout = new DockLayout();
			var vm = new object();
			var notes = layout.Add("notes", "Notes", vm);
			var files = layout.Add("files", "Files", null);

			Assert.Equal(new[] { notes, files }, layout.Items);
			Assert.Same(notes, layout.Find("notes"));
			Assert.Same(vm, notes.ViewModel);
			Assert.Null(layout.Find("nope"));
		}

		[Fact]
		public void Add_keeps_the_group_and_leaves_it_empty_when_none_is_given()
		{
			var layout = new DockLayout();

			Assert.Equal("Editor", layout.Add("notes", "Notes", null, "Editor").Group);
			Assert.Equal("", layout.Add("files", "Files", null).Group);
		}

		[Theory]
		[InlineData("", "Title")]
		[InlineData("id", " ")]
		public void Add_refuses_empty_names(string id, string title)
		{
			Assert.Throws<ArgumentException>(() => new DockLayout().Add(id, title, null));
		}

		[Fact]
		public void Add_refuses_a_duplicate_id()
		{
			var layout = new DockLayout();
			layout.Add("notes", "Notes", null);

			Assert.Throws<ArgumentException>(() => layout.Add("notes", "Again", null));
		}

		[Fact]
		public void Floating_lists_only_the_floating_items()
		{
			var layout = new DockLayout();
			layout.Add("a", "A", null);
			var b = layout.Add("b", "B", null);
			var c = layout.Add("c", "C", null);
			b.Float();
			c.Hide();

			Assert.Equal(new[] { b }, layout.Floating);
		}

		[Fact]
		public void Changed_is_raised_for_state_and_bounds_but_not_for_add()
		{
			var layout = new DockLayout();
			var seen = new List<DockItem>();
			layout.Changed += (_, item) => seen.Add(item);

			var item = layout.Add("notes", "Notes", null);
			Assert.Empty(seen);

			item.Float();
			item.FloatingBounds = SomeBounds;
			Assert.Equal(2, seen.Count);
			Assert.All(seen, s => Assert.Same(item, s));
		}

		[Fact]
		public void Save_then_load_into_a_new_layout_restores_every_item()
		{
			var first = new DockLayout();
			var floating = first.Add("notes", "Notes", null);
			var hidden = first.Add("files", "Files", null);
			first.Add("docked", "Docked", null);
			floating.Float();
			floating.FloatingBounds = SomeBounds;
			hidden.Float();
			hidden.Hide();

			var second = new DockLayout();
			var notes = second.Add("notes", "Notes", null);
			var files = second.Add("files", "Files", null);
			var docked = second.Add("docked", "Docked", null);
			second.Load(first.Save());

			Assert.Equal(DockItemState.Floating, notes.State);
			Assert.Equal(SomeBounds, notes.FloatingBounds);
			Assert.Equal(DockItemState.Hidden, files.State);
			Assert.Equal(DockItemState.Floating, files.ShownState);
			Assert.Equal(DockItemState.Docked, docked.State);
		}

		[Fact]
		public void Load_before_add_waits_and_applies_on_add_without_raising_changed()
		{
			var saved = Saved(("notes", new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, SomeBounds)));
			var layout = new DockLayout();
			var raised = 0;
			layout.Changed += (_, _) => raised++;

			layout.Load(saved);
			var notes = layout.Add("notes", "Notes", null);

			Assert.Equal(DockItemState.Floating, notes.State);
			Assert.Equal(SomeBounds, notes.FloatingBounds);
			Assert.Equal(0, raised);
		}

		[Fact]
		public void Load_after_add_raises_changed_so_the_ui_follows()
		{
			var layout = new DockLayout();
			var notes = layout.Add("notes", "Notes", null);
			var raised = 0;
			layout.Changed += (_, _) => raised++;

			layout.Load(Saved(("notes", new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, null))));

			Assert.Equal(DockItemState.Floating, notes.State);
			Assert.True(raised > 0);
		}

		[Fact]
		public void Save_keeps_states_whose_items_were_never_added()
		{
			var parked = new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, SomeBounds);
			var layout = new DockLayout();
			layout.Load(Saved(("switched-off", parked)));
			layout.Add("notes", "Notes", null);

			var state = layout.Save();

			Assert.Equal(parked, state.Items["switched-off"]);
			Assert.True(state.Items.ContainsKey("notes"));
		}

		[Fact]
		public void Load_ignores_null_and_unknown_versions()
		{
			var layout = new DockLayout();
			var notes = layout.Add("notes", "Notes", null);
			var floating = new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, null);

			layout.Load(null);
			layout.Load(new DockLayoutState(99, new() { ["notes"] = floating }));

			Assert.Equal(DockItemState.Docked, notes.State);
		}

		[Fact]
		public void Load_repairs_damaged_entries_instead_of_throwing()
		{
			var layout = new DockLayout();
			var badState = layout.Add("bad-state", "A", null);
			var badShown = layout.Add("bad-shown", "B", null);
			var badBounds = layout.Add("bad-bounds", "C", null);
			var nullEntry = layout.Add("null-entry", "D", null);

			layout.Load(new DockLayoutState(DockLayoutState.CurrentVersion, new()
			{
				["bad-state"] = new((DockItemState)42, DockItemState.Floating, null),
				["bad-shown"] = new(DockItemState.Hidden, DockItemState.Hidden, null),
				["bad-bounds"] = new(DockItemState.Floating, DockItemState.Floating, new DockItemBounds(10, 10, 0, 300)),
				["null-entry"] = null!,
			}));

			Assert.Equal(DockItemState.Docked, badState.State);
			Assert.Equal(DockItemState.Hidden, badShown.State);
			Assert.Equal(DockItemState.Docked, badShown.ShownState);
			Assert.Equal(DockItemState.Floating, badBounds.State);
			Assert.Null(badBounds.FloatingBounds);
			Assert.Equal(DockItemState.Docked, nullEntry.State);
		}

		[Fact]
		public void Saved_state_round_trips_through_system_text_json()
		{
			var layout = new DockLayout();
			var notes = layout.Add("notes", "Notes", null);
			notes.Float();
			notes.FloatingBounds = SomeBounds;
			notes.Hide();

			var json = JsonSerializer.Serialize(layout.Save());
			var back = JsonSerializer.Deserialize<DockLayoutState>(json);

			Assert.NotNull(back);
			Assert.Equal(DockLayoutState.CurrentVersion, back!.Version);
			Assert.Equal(layout.Save().Items.Single().Value, back.Items["notes"]);
		}

		// -- ADDED LATER, while the window is open --

		[Fact]
		public void Adding_an_item_says_so_once_it_has_its_saved_state_and_is_nothing_to_save()
		{
			var layout = new DockLayout();
			layout.Load(Saved(("notes", new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, SomeBounds))));
			var added = new List<(DockItem Item, DockItemState State, bool IsFound, bool HasWindow)>();
			var saves = 0;
			layout.ItemAdded += (_, item) => added.Add((item, item.State, layout.Find(item.Id) == item, layout.Floats.Of(item.Id) is not null));
			layout.Changed += (_, _) => saves++;
			layout.Tree.Changed += (_, _) => saves++;
			layout.Floats.Changed += (_, _) => saves++;

			var notes = layout.Add("notes", "Notes", null);

			Assert.Equal((notes, DockItemState.Floating, true, true), Assert.Single(added));
			Assert.Equal(0, saves);
		}

		[Fact]
		public void Adding_the_background_says_so_once_it_is_the_background()
		{
			var layout = new DockLayout();
			var added = new List<bool>();
			layout.ItemAdded += (_, item) => added.Add(item.IsBackground);

			layout.AddBackground("page", "Page", null);

			Assert.True(Assert.Single(added));
		}

		[Fact]
		public void An_item_added_later_shows_in_the_place_kept_for_it()
		{
			var layout = new DockLayout();
			layout.Add("notes", "Notes", null);
			layout.Tree.SetDefault(DockNodeState.Row(DockNodeState.Tabs(1, "notes"), DockNodeState.Background(3), DockNodeState.Tabs(1, "files")));
			Assert.Single(layout.Tree.Shown);

			layout.Add("files", "Files", null);

			Assert.Equal(new[] { "notes", "files" }, layout.Tree.Shown.SelectMany(layout.Tree.ShownIn));
		}

		[Fact]
		public void An_item_added_later_with_no_place_shows_once_it_is_given_one()
		{
			var layout = new DockLayout();
			layout.Add("notes", "Notes", null);
			layout.Tree.SetDefault(DockNodeState.Row(DockNodeState.Tabs(1, "notes"), DockNodeState.Background(3)));

			var files = layout.Add("files", "Files", null);
			Assert.False(layout.IsOpen(files));

			Assert.True(layout.Dock(files, DockTarget.Item("notes", DockSide.Center)));
			Assert.True(layout.IsOpen(files));
			Assert.Equal(2, layout.GroupOf(files).Items.Count);
		}

		[Fact]
		public void An_item_added_later_in_the_closed_center_says_when_it_can_be_seen()
		{
			var layout = new DockLayout();
			var page = layout.AddBackground("page", "Page", null);
			layout.Tree.SetDefault(DockNodeState.Background(1, "files"));
			var files = layout.Add("files", "Files", null);
			Assert.True(files.IsWaiting);
			var names = new List<string?>();
			files.PropertyChanged += (_, e) => names.Add(e.PropertyName);

			page.Dock();

			Assert.True(files.IsVisible);
			Assert.Contains(nameof(DockItem.IsVisible), names);
		}

		[Fact]
		public void It_says_which_items_have_nowhere_to_show()
		{
			var layout = new DockLayout();
			var notes = layout.Add("notes", "Notes", null);
			var files = layout.Add("files", "Files", null);
			Assert.False(layout.HasPlace(notes));                     // no arrangement at all yet
			layout.Tree.SetDefault(DockNodeState.Row(DockNodeState.Tabs(1, "notes", "Files"), DockNodeState.Background(3)));

			Assert.True(layout.HasPlace(notes));
			Assert.False(layout.HasPlace(files));                     // misspelled there
			notes.Hide();
			files.Hide();
			Assert.True(layout.HasPlace(notes));
			Assert.False(layout.HasPlace(files));
			files.Float();
			Assert.True(layout.HasPlace(files));
			layout.Remove(notes);
			Assert.False(layout.HasPlace(notes));
		}

		[Fact]
		public void An_item_waiting_in_the_center_has_a_place_and_so_has_the_backgrounds_own_if_it_was_given_one()
		{
			var layout = new DockLayout();
			var page = layout.AddBackground("page", "Page", null);
			layout.Tree.SetDefault(DockNodeState.Background(1, "files"));
			var files = layout.Add("files", "Files", null);
			Assert.True(files.IsWaiting && layout.HasPlace(files));
			page.Dock();
			Assert.False(layout.HasPlace(page));                      // the arrangement does not name it
			layout.PutInCenter(page);
			Assert.True(layout.HasPlace(page));
		}

		private static DockLayoutState Saved(params (string Id, DockLayoutItemState State)[] items) =>
			new(DockLayoutState.CurrentVersion, items.ToDictionary(i => i.Id, i => i.State));
	}
}
