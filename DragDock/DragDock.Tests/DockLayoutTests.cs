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

		[Fact]
		public void An_items_view_is_named_by_its_id_unless_it_is_given_one_and_items_can_share_it()
		{
			var layout = new DockLayout();
			var one = layout.Add("document-1", "One", null, view: "document");
			var two = layout.Add("document-2", "Two", null, view: "document");

			Assert.Equal("notes", layout.Add("notes", "Notes", null).View);
			Assert.Equal("page", layout.AddBackground("page", "Page", null).View);
			Assert.Equal(("document", "document"), (one.View, two.View));
			Assert.Same(two, layout.Find("document-2"));
			Assert.Throws<ArgumentException>(() => layout.Add("document-3", "Three", null, view: " "));
			Assert.Null(layout.Find("document-3"));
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

		// -- ANOTHER TITLE --

		[Fact]
		public void A_title_can_change_and_is_nothing_to_save()
		{
			var layout = new DockLayout();
			var item = layout.Add("doc1", "Untitled", null);
			var told = new List<string?>();
			var saves = 0;
			item.PropertyChanged += (_, e) => told.Add(e.PropertyName);
			layout.SaveNeeded += (_, _) => saves++;

			item.Title = "Budget.txt";
			item.Title = "Budget.txt";

			Assert.Equal("Budget.txt", item.Title);
			Assert.Equal([nameof(DockItem.Title)], told);
			Assert.Equal(0, saves);
			Assert.Same(item, layout.Find("doc1"));
		}

		[Theory]
		[InlineData("")]
		[InlineData("  ")]
		[InlineData(null)]
		public void A_title_cannot_become_empty(string? title)
		{
			var item = new DockLayout().Add("doc1", "Untitled", null);
			Assert.Throws<ArgumentException>(() => item.Title = title!);
			Assert.Equal("Untitled", item.Title);
		}

		// -- WHEN TO SAVE --

		// notes and files on the left as tabs, more on the right.
		private static (DockLayout Layout, DockItem Notes, DockItem Files, DockItem More) Three()
		{
			var layout = new DockLayout();
			var items = (layout.Add("notes", "Notes", null), layout.Add("files", "Files", null), layout.Add("more", "More", null));
			layout.Tree.SetDefault(DockNodeState.Row(DockNodeState.Tabs(1, "notes", "files"), DockNodeState.Background(3), DockNodeState.Tabs(1, "more")));
			return (layout, items.Item1, items.Item2, items.Item3);
		}

		private static string Text(DockLayout layout) => System.Text.Json.JsonSerializer.Serialize(layout.Save());

		public static TheoryData<string> Moves => new()
		{
			"hide", "show", "float", "float a group", "dock", "dock back", "frame", "tab to front", "move tab", "beside", "in a window", "tab in a window",
			"line", "line back", "whole tree", "load", "forget",
		};

		[Theory]
		[MemberData(nameof(Moves))]
		public void Whatever_changes_what_is_saved_the_last_save_has_it(string move)
		{
			var (layout, notes, files, more) = Three();
			if (move == "show") notes.Hide();
			if (move is "dock back" or "in a window" or "tab in a window" or "frame") layout.Float(layout.GroupOf(notes));
			var metrics = new DockMetrics(10, 10, 24, 6, 10, 10);
			var line = layout.Tree.Arrange(1000, 800, metrics).Lines[0];
			var before = Text(layout);
			var saved = before;
			var halves = 0;
			layout.SaveNeeded += (_, _) =>
			{
				saved = Text(layout);
				if (layout.IsArranging) halves++;
			};

			switch (move)
			{
				case "hide": notes.Hide(); break;
				case "show": notes.Show(); break;
				case "float": more.Float(); break;
				case "float a group": layout.Float(layout.GroupOf(notes)); break;
				case "dock": layout.Dock(more, DockTarget.Window(DockSide.Bottom)); break;
				case "dock back": layout.DockBack(layout.GroupOf(notes)); break;
				case "frame": notes.FloatingBounds = SomeBounds; break;
				case "tab to front": layout.BringToFront(files); break;
				case "move tab": layout.MoveTab(notes, files); break;
				case "beside": layout.Dock(files, DockTarget.Item("more", DockSide.Top)); break;
				case "in a window": layout.DockIn(layout.Floats.Of("notes")!, DockGroup.Only(more), DockTarget.Item("notes", DockSide.Right)); break;
				case "tab in a window": layout.MoveTab(notes, files); break;
				case "line": layout.Tree.BeginDrag(line).MoveTo(80); break;
				case "line back":
					var drag = layout.Tree.BeginDrag(line);
					drag.MoveTo(80);
					drag.Cancel();
					break;
				case "whole tree": layout.Tree.Load(DockNodeState.Row(DockNodeState.Tabs(2, "notes", "files"), DockNodeState.Background(2), DockNodeState.Tabs(1, "more"))); break;
				case "load":
					var other = Three();
					other.Files.Hide();
					other.More.Float();
					layout.Load(other.Layout.Save());
					break;
				case "forget": layout.Remove(notes, forget: true); break;
			}

			if (move != "line back") Assert.NotEqual(before, Text(layout));
			Assert.Equal(Text(layout), saved);
			Assert.Equal(0, halves);
		}

		[Fact]
		public void A_corner_drag_is_saved()
		{
			var layout = new DockLayout();
			layout.Add("notes", "Notes", null);
			var page = layout.AddBackground("page", "Page", null);
			layout.Tree.SetDefault(DockNodeState.Row(DockNodeState.Tabs(1, "notes"), DockNodeState.Background(3, "page")));
			page.Dock();
			var before = Text(layout);
			var saved = "";
			layout.SaveNeeded += (_, _) => saved = Text(layout);

			var drag = layout.Tree.BeginCornerDrag("page", true, true, 1000, 800, new DockMetrics(10, 10, 24, 6, 10, 10))!;
			drag.MoveTo(-200, -100);
			drag.End();

			Assert.NotEqual(before, saved);
			Assert.Equal(Text(layout), saved);
		}

		[Fact]
		public void A_move_of_several_is_saved_once_they_are_all_there()
		{
			var (layout, notes, _, _) = Three();
			var saves = 0;
			layout.SaveNeeded += (_, _) => saves++;
			layout.Float(layout.GroupOf(notes));
			Assert.Equal(1, saves);
			layout.DockBack(layout.GroupOf(notes));
			Assert.Equal(2, saves);
		}

		[Fact]
		public void What_is_not_saved_asks_for_no_save()
		{
			var (layout, notes, files, _) = Three();
			var saves = 0;
			layout.SaveNeeded += (_, _) => saves++;
			layout.Use(notes);
			notes.IsAvailable = false;
			layout.Add("late", "Late", null);
			layout.Remove(files);
			Assert.Equal(0, saves);
		}

		private static DockLayoutState Saved(params (string Id, DockLayoutItemState State)[] items) =>
			new(DockLayoutState.CurrentVersion, items.ToDictionary(i => i.Id, i => i.State));
	}
}
