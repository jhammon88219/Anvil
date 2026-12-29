using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace DragDock.Tests
{
	public class DockNamedLayoutsTests
	{
		private sealed class App
		{
			public readonly DockLayout Layout = new();
			public readonly DockItem A, B, C;
			public readonly DockLayoutSet Set;
			public readonly DockNamedLayouts Names;
			public int Raised;

			// "day" covers a and b, "night" covers b and c.
			public App(DockLayoutState? layout = null, string key = "day", Dictionary<string, DockLayoutState>? remembered = null, DockNamedLayoutsState? names = null)
			{
				Layout.Load(layout);
				A = Layout.Add("a", "A", null);
				B = Layout.Add("b", "B", null);
				C = Layout.Add("c", "C", null);
				Layout.Tree.SetDefault(DockNodeState.Row(
					DockNodeState.Column(0.2, DockNodeState.Tabs(0.5, "a"), DockNodeState.Tabs(0.5, "b")), DockNodeState.Background(0.6), DockNodeState.Tabs(0.2, "c")));
				Set = new DockLayoutSet(Layout, k => k == "day" ? ["a", "b"] : ["b", "c"]);
				Set.Load(key, remembered);
				Names = new DockNamedLayouts(Layout, Set, "Default");
				Names.Load(names);
				Names.Changed += (_, _) => Raised++;
			}

			public App Restart()
			{
				var file = JsonSerializer.Serialize((Layout.Save(), Set.Remembered, Names.ToState()), new JsonSerializerOptions { IncludeFields = true });
				var (layout, remembered, names) = JsonSerializer.Deserialize<(DockLayoutState, Dictionary<string, DockLayoutState>, DockNamedLayoutsState)>(
					file, new JsonSerializerOptions { IncludeFields = true });
				return new App(layout, Set.CurrentKey, remembered, names);
			}

			public string Names_ => string.Join(" ", Names.All.Select(l => l == Names.Current ? $"[{l.Name}]" : l.Name));
		}

		private static App Manual()
		{
			var app = new App();
			app.Names.IsAutoSaved = false;
			return app;
		}

		[Fact]
		public void It_starts_with_the_default_and_saves_by_itself()
		{
			var app = new App();
			Assert.Equal("[Default]", app.Names_);
			Assert.True(app.Names.IsAutoSaved && app.Names.Current.IsDefault);
			app.A.Hide();
			Assert.False(app.Names.HasChanges);
		}

		[Fact]
		public void Auto_saved_layouts_each_come_back_as_they_were_left()
		{
			var app = new App();
			app.Names.SaveAs("Chase");
			app.A.Float();
			app.A.FloatingBounds = new DockItemBounds(1, 2, 300, 200);
			app.Names.Pick(app.Names.All[0]);
			Assert.True(app.A.IsDocked);
			app.B.Hide();
			app.Names.Pick(app.Names.Find("chase ")!);
			Assert.True(app.A.IsFloating && app.B.IsDocked);
			Assert.Equal(new DockItemBounds(1, 2, 300, 200), app.A.FloatingBounds);
			app.Names.Pick(app.Names.All[0]);
			Assert.True(app.A.IsDocked && !app.B.IsVisible);
		}

		[Fact]
		public void One_name_covers_every_key()
		{
			var app = new App();
			app.Set.Switch("night");
			app.C.Hide();
			app.Names.SaveAs("Chase");
			app.C.Show();
			app.Set.Switch("day");
			app.A.Hide();
			app.Names.Pick(app.Names.All[0]);                        // picked in day, so night's comes back on the next switch
			Assert.True(app.A.IsVisible);
			app.Set.Switch("night");
			Assert.False(app.C.IsVisible);
			app.Names.Pick(app.Names.All[1]);
			Assert.True(app.C.IsVisible);
			app.Set.Switch("day");
			Assert.False(app.A.IsVisible);
			Assert.Equal("Default [Chase]", app.Names_);
		}

		[Fact]
		public void Without_auto_save_changes_show_until_saved_or_put_back()
		{
			var app = Manual();
			var raised = app.Raised;
			app.A.Hide();
			Assert.True(app.Names.HasChanges);
			app.B.Hide();
			Assert.Equal(raised + 1, app.Raised);                     // once, not at every move
			app.Names.GoBack();
			Assert.True(app.A.IsVisible && app.B.IsVisible && !app.Names.HasChanges);
			app.A.Hide();
			app.Names.Save();
			Assert.False(app.Names.HasChanges);
			app.B.Hide();
			app.Names.GoBack();
			Assert.True(!app.A.IsVisible && app.B.IsVisible);
		}

		[Fact]
		public void Putting_it_back_by_hand_is_no_change()
		{
			var app = Manual();
			app.A.Hide();
			app.A.Show();
			Assert.False(app.Names.HasChanges);
			app.Layout.Dock(app.A, DockTarget.Item("b", DockSide.Bottom));
			Assert.True(app.Names.HasChanges);
			app.Layout.Dock(app.A, DockTarget.Item("b", DockSide.Top));
			Assert.False(app.Names.HasChanges);
			app.A.FloatingBounds = new DockItemBounds(1, 1, 200, 200); // not floating: only where it would open
			Assert.False(app.Names.HasChanges);
			app.A.Float();
			app.Names.Save();
			app.A.FloatingBounds = new DockItemBounds(9, 1, 200, 200);
			Assert.True(app.Names.HasChanges);
		}

		[Fact]
		public void Sizes_and_shutting_count_and_the_front_tab_does_not()
		{
			var app = Manual();
			app.Layout.Tree.SetShut("a", true);
			Assert.True(app.Names.HasChanges);
			app.Layout.Tree.SetShut("a", false);
			app.Layout.Dock(app.A, DockTarget.Item("b", DockSide.Center));
			app.Names.Save();
			app.Layout.BringToFront(app.B);
			app.Layout.BringToFront(app.A);
			app.Layout.BringToFront(app.B);
			Assert.False(app.Names.HasChanges);
			app.Layout.MoveTab(app.B, app.A);
			Assert.True(app.Names.HasChanges);
		}

		[Fact]
		public void Changes_of_a_key_that_is_not_on_screen_count_and_go_back_too()
		{
			var app = Manual();
			app.Set.Switch("night");                                  // first visit: not the user's change
			Assert.False(app.Names.HasChanges);
			app.C.Hide();
			app.Set.Switch("day");
			Assert.True(app.Names.HasChanges);
			app.Names.GoBack();
			Assert.False(app.Names.HasChanges);
			app.Set.Switch("night");
			Assert.True(app.C.IsVisible);
			Assert.False(app.Names.HasChanges);
		}

		[Fact]
		public void Going_between_keys_is_never_a_change()
		{
			var app = Manual();
			app.Layout.Dock(app.B, DockTarget.Item("c", DockSide.Top));
			app.Names.Save();
			for (var i = 0; i < 6; i++)
			{
				app.Set.Switch(i % 2 == 0 ? "night" : "day");
				Assert.False(app.Names.HasChanges);
			}
		}

		[Fact]
		public void Picking_another_drops_what_was_not_saved_and_saving_as_new_leaves_the_old_as_saved()
		{
			var app = Manual();
			app.A.Hide();
			app.Names.SaveAs("Chase");
			Assert.False(app.Names.HasChanges);
			app.B.Hide();
			app.Names.Pick(app.Names.All[0]);
			Assert.True(app.A.IsVisible && app.B.IsVisible);
			app.Names.Pick(app.Names.All[1]);
			Assert.True(!app.A.IsVisible && app.B.IsVisible && !app.Names.HasChanges);
		}

		[Fact]
		public void Reset_is_a_change_like_any_other()
		{
			var app = Manual();
			app.A.Hide();
			app.Names.Save();
			app.Set.Reset();
			Assert.True(app.A.IsVisible && app.Names.HasChanges);
			app.Names.GoBack();
			Assert.False(app.A.IsVisible);
		}

		[Fact]
		public void Turning_auto_save_on_keeps_the_changes_and_off_starts_from_what_is_there()
		{
			var app = Manual();
			app.A.Hide();
			app.Names.IsAutoSaved = true;
			Assert.False(app.Names.HasChanges || app.A.IsVisible);
			app.B.Hide();
			app.Names.IsAutoSaved = false;
			Assert.False(app.Names.HasChanges);
			app.B.Show();
			app.Names.GoBack();
			Assert.False(app.A.IsVisible || app.B.IsVisible);
		}

		[Fact]
		public void Saving_under_a_name_that_is_there_replaces_it()
		{
			var app = new App();
			app.Names.SaveAs("Chase");
			app.Names.Pick(app.Names.All[0]);
			app.A.Hide();
			app.Names.SaveAs(" chase");
			Assert.Equal("Default [Chase]", app.Names_);
			Assert.False(app.A.IsVisible);
			Assert.Throws<ArgumentException>(() => app.Names.SaveAs("  "));
		}

		[Fact]
		public void Layouts_can_be_renamed_moved_and_deleted_but_the_default_only_moved()
		{
			var app = new App();
			var chase = app.Names.SaveAs("Chase");
			var stream = app.Names.SaveAs("Stream");
			Assert.False(app.Names.Rename(chase, "stream"));
			Assert.False(app.Names.Rename(app.Names.All[0], "Mine"));
			Assert.True(app.Names.Rename(chase, "CHASE"));
			app.Names.Move(stream, up: true);
			app.Names.Move(app.Names.All[0], up: false);
			app.Names.Move(stream, up: true);
			Assert.Equal("[Stream] Default CHASE", app.Names_);

			Assert.False(app.Names.Delete(app.Names.All[1]));
			app.A.Hide();
			Assert.True(app.Names.Delete(stream));
			Assert.Equal("[Default] CHASE", app.Names_);
			Assert.True(app.A.IsVisible);                             // the default's own
			Assert.True(app.Names.Delete(chase));
			Assert.Equal("[Default]", app.Names_);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void Everything_is_there_again_after_a_restart(bool autoSaved)
		{
			var app = new App();
			app.Names.IsAutoSaved = autoSaved;
			app.Set.Switch("night");
			app.Set.Switch("day");
			app.Names.SaveAs("Chase");
			app.Layout.Dock(app.A, DockTarget.Item("b", DockSide.Right));

			var again = app.Restart();
			Assert.Equal("Default [Chase]", again.Names_);
			Assert.Equal(autoSaved, again.Names.IsAutoSaved);
			Assert.Equal(!autoSaved, again.Names.HasChanges);
			again.Set.Switch("night");
			Assert.Equal(!autoSaved, again.Names.HasChanges);
			again.Set.Switch("day");
			if (!autoSaved) again.Names.GoBack();
			Assert.False(again.Names.HasChanges);
			var a = again.Layout.Tree.Save()!.Children![0];
			Assert.Equal(autoSaved ? DockNodeKind.Row : DockNodeKind.Column, a.Kind == DockNodeKind.Tabs ? DockNodeKind.Row : a.Kind);
			again.Names.Pick(again.Names.All[0]);
			Assert.False(again.Names.HasChanges);
		}

		[Fact]
		public void Unchanged_layouts_are_unchanged_after_a_restart()
		{
			var app = Manual();
			app.Set.Switch("night");
			app.Layout.Dock(app.B, DockTarget.Item("c", DockSide.Center));
			app.Names.Save();
			var again = app.Restart();
			Assert.False(again.Names.HasChanges);
			again.Set.Switch("day");
			Assert.False(again.Names.HasChanges);
		}

		[Fact]
		public void Damaged_data_still_gives_a_default()
		{
			var app = new App(names: new DockNamedLayoutsState
			{
				CurrentName = "gone",
				Layouts = [null!, new() { Name = " " }, new() { Name = "One" }, new() { Name = "one" }, new() { Name = "Default" }],
			});
			Assert.Equal("[Default] One", app.Names_);
			app.Names.Pick(app.Names.All[1]);                        // it holds nothing: what is on screen stays
			Assert.True(app.A.IsVisible);
		}

		[Fact]
		public void Room_given_back_to_the_background_is_no_change()
		{
			var app = Manual();
			app.Layout.Dock(app.B, DockTarget.Item("c", DockSide.Bottom));
			Assert.True(app.Names.HasChanges);
			app.Set.Reset(); // c follows b to the left, and the background gets the room c had
			Assert.False(app.Names.HasChanges);
			app.Layout.Dock(app.A, DockTarget.Window(DockSide.Right));
			Assert.True(app.Names.HasChanges);
		}

		[Fact]
		public void A_layout_saved_before_the_room_left_out_was_noted_has_no_changes()
		{
			var app = Manual();
			app.Set.Switch("night");
			app.Names.Save();
			var options = new JsonSerializerOptions { IncludeFields = true };
			string Old<T>(T state) => System.Text.RegularExpressions.Regex.Replace(JsonSerializer.Serialize(state, options), ",\"LeftOutShare\":[0-9.eE+-]+", "");
			Assert.NotEqual(JsonSerializer.Serialize(app.Names.ToState(), options), Old(app.Names.ToState()));
			var names = JsonSerializer.Deserialize<DockNamedLayoutsState>(Old(app.Names.ToState()), options)!;
			var again = new App(app.Layout.Save(), "night", app.Set.Remembered.ToDictionary(r => r.Key, r => r.Value), names);
			Assert.False(again.Names.HasChanges);
			again.Set.Switch("day");
			Assert.False(again.Names.HasChanges);
		}
	}
}
