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
			var cards = layout.Add("cards", "Warning Cards", "nowcast", vm);
			var reports = layout.Add("reports", "Storm Reports", "nowcast", null);

			Assert.Equal(new[] { cards, reports }, layout.Items);
			Assert.Same(cards, layout.Find("cards"));
			Assert.Same(vm, cards.ViewModel);
			Assert.Null(layout.Find("nope"));
		}

		[Fact]
		public void Add_keeps_the_group_and_leaves_it_empty_when_none_is_given()
		{
			var layout = new DockLayout();

			Assert.Equal("NowCast", layout.Add("cards", "Warning Cards", "nowcast", null, "NowCast").Group);
			Assert.Equal("", layout.Add("reports", "Storm Reports", "nowcast", null).Group);
		}

		[Theory]
		[InlineData("", "Title", "slot")]
		[InlineData("id", " ", "slot")]
		[InlineData("id", "Title", "")]
		public void Add_refuses_empty_names(string id, string title, string slot)
		{
			Assert.Throws<ArgumentException>(() => new DockLayout().Add(id, title, slot, null));
		}

		[Fact]
		public void Add_refuses_a_duplicate_id()
		{
			var layout = new DockLayout();
			layout.Add("cards", "Warning Cards", "nowcast", null);

			Assert.Throws<ArgumentException>(() => layout.Add("cards", "Again", "nowcast", null));
		}

		[Fact]
		public void DockedIn_and_Floating_list_items_by_where_they_are()
		{
			var layout = new DockLayout();
			var a = layout.Add("a", "A", "left", null);
			var b = layout.Add("b", "B", "left", null);
			var c = layout.Add("c", "C", "right", null);
			b.Float();
			c.Hide();

			Assert.Equal(new[] { a }, layout.DockedIn("left"));
			Assert.Empty(layout.DockedIn("right"));
			Assert.Equal(new[] { b }, layout.Floating);
		}

		[Fact]
		public void Changed_is_raised_for_state_and_bounds_but_not_for_add()
		{
			var layout = new DockLayout();
			var seen = new List<DockItem>();
			layout.Changed += (_, item) => seen.Add(item);

			var item = layout.Add("cards", "Warning Cards", "nowcast", null);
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
			var floating = first.Add("cards", "Warning Cards", "nowcast", null);
			var hidden = first.Add("reports", "Storm Reports", "nowcast", null);
			first.Add("docked", "Docked", "nowcast", null);
			floating.Float();
			floating.FloatingBounds = SomeBounds;
			hidden.Float();
			hidden.Hide();

			var second = new DockLayout();
			var cards = second.Add("cards", "Warning Cards", "nowcast", null);
			var reports = second.Add("reports", "Storm Reports", "nowcast", null);
			var docked = second.Add("docked", "Docked", "nowcast", null);
			second.Load(first.Save());

			Assert.Equal(DockItemState.Floating, cards.State);
			Assert.Equal(SomeBounds, cards.FloatingBounds);
			Assert.Equal(DockItemState.Hidden, reports.State);
			Assert.Equal(DockItemState.Floating, reports.ShownState);
			Assert.Equal(DockItemState.Docked, docked.State);
		}

		[Fact]
		public void Load_before_add_waits_and_applies_on_add_without_raising_changed()
		{
			var saved = Saved(("cards", new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, SomeBounds)));
			var layout = new DockLayout();
			var raised = 0;
			layout.Changed += (_, _) => raised++;

			layout.Load(saved);
			var cards = layout.Add("cards", "Warning Cards", "nowcast", null);

			Assert.Equal(DockItemState.Floating, cards.State);
			Assert.Equal(SomeBounds, cards.FloatingBounds);
			Assert.Equal(0, raised);
		}

		[Fact]
		public void Load_after_add_raises_changed_so_the_ui_follows()
		{
			var layout = new DockLayout();
			var cards = layout.Add("cards", "Warning Cards", "nowcast", null);
			var raised = 0;
			layout.Changed += (_, _) => raised++;

			layout.Load(Saved(("cards", new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, null))));

			Assert.Equal(DockItemState.Floating, cards.State);
			Assert.True(raised > 0);
		}

		[Fact]
		public void Save_keeps_states_whose_items_were_never_added()
		{
			var parked = new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, SomeBounds);
			var layout = new DockLayout();
			layout.Load(Saved(("switched-off", parked)));
			layout.Add("cards", "Warning Cards", "nowcast", null);

			var state = layout.Save();

			Assert.Equal(parked, state.Items["switched-off"]);
			Assert.True(state.Items.ContainsKey("cards"));
		}

		[Fact]
		public void Load_ignores_null_and_unknown_versions()
		{
			var layout = new DockLayout();
			var cards = layout.Add("cards", "Warning Cards", "nowcast", null);
			var floating = new DockLayoutItemState(DockItemState.Floating, DockItemState.Floating, null);

			layout.Load(null);
			layout.Load(new DockLayoutState(99, new() { ["cards"] = floating }));

			Assert.Equal(DockItemState.Docked, cards.State);
		}

		[Fact]
		public void Load_repairs_damaged_entries_instead_of_throwing()
		{
			var layout = new DockLayout();
			var badState = layout.Add("bad-state", "A", "slot", null);
			var badShown = layout.Add("bad-shown", "B", "slot", null);
			var badBounds = layout.Add("bad-bounds", "C", "slot", null);
			var nullEntry = layout.Add("null-entry", "D", "slot", null);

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
			var cards = layout.Add("cards", "Warning Cards", "nowcast", null);
			cards.Float();
			cards.FloatingBounds = SomeBounds;
			cards.Hide();

			var json = JsonSerializer.Serialize(layout.Save());
			var back = JsonSerializer.Deserialize<DockLayoutState>(json);

			Assert.NotNull(back);
			Assert.Equal(DockLayoutState.CurrentVersion, back!.Version);
			Assert.Equal(layout.Save().Items.Single().Value, back.Items["cards"]);
		}

		private static DockLayoutState Saved(params (string Id, DockLayoutItemState State)[] items) =>
			new(DockLayoutState.CurrentVersion, items.ToDictionary(i => i.Id, i => i.State));
	}
}
