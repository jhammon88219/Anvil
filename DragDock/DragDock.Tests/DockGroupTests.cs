using System.Linq;
using Xunit;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>Several items moved together, floating windows with tabs, and the order of tabs.</summary>
	public class DockGroupTests
	{
		private static readonly DockMetrics s_metrics = new(100, 50, 30, 6, 100, 100);

		// a, b and c are tabs on the left with b in front; d is under them; the background is on the right.
		private static DockLayout Make()
		{
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "c", "d" }) layout.Add(id, id.ToUpperInvariant(), null);
			layout.Tree.SetDefault(Row(Column(1, Tabs(1, "a", "b", "c"), Tabs(1, "d")), Background(3)));
			layout.Tree.Activate("b");
			return layout;
		}

		private static string Ids(DockGroup group) => string.Join("", group.Items.Select(i => i.Id)) + ":" + group.Front.Id;

		private static string Group(DockLayout layout, string id) => Ids(layout.GroupOf(layout.Find(id)!));

		private static void FloatAll(DockLayout layout, string id) => layout.Float(layout.GroupOf(layout.Find(id)!));

		[Fact]
		public void AGroupIsWhatShowsAsTabsNow()
		{
			var layout = Make();
			Assert.Equal("abc:b", Group(layout, "c"));
			Assert.Equal("d:d", Group(layout, "d"));
			layout.Find("b")!.Hide();
			Assert.Equal("ac:a", Group(layout, "c"));
			Assert.Equal("b:b", Group(layout, "b"));
		}

		[Fact]
		public void AGroupFloatsInOneWindowAndGoesBackAsItWas()
		{
			var layout = Make();
			FloatAll(layout, "a");
			Assert.Equal("abc:b", Group(layout, "a"));
			Assert.Single(layout.Floats.All);
			Assert.Single(layout.Tree.Arrange(1000, 600, s_metrics).Cells); // only d

			layout.BringToFront(layout.Find("c")!);
			layout.DockBack(layout.GroupOf(layout.Find("a")!));
			Assert.Equal("abc:c", Group(layout, "a")); // the one in front stays in front
			Assert.All(layout.Items, i => Assert.True(i.IsDocked));
			Assert.Empty(layout.Floats.All);
			Assert.Equal(2, layout.Tree.Arrange(1000, 600, s_metrics).Cells.Count);
		}

		[Fact]
		public void AGroupDocksAsOneSetOfTabs()
		{
			var layout = Make();
			FloatAll(layout, "a");
			var preview = layout.Tree.Preview(["a", "b", "c"], DockTarget.Item("d", DockSide.Right), 1000, 600, s_metrics);
			Assert.True(layout.Dock(layout.GroupOf(layout.Find("a")!), DockTarget.Item("d", DockSide.Right)));
			Assert.Equal("abc:b", Group(layout, "a"));
			Assert.Equal(preview, layout.Tree.Arrange(1000, 600, s_metrics).Cells.Single(c => c.ActiveId == "b").Rect);

			Assert.True(layout.Dock(layout.GroupOf(layout.Find("a")!), DockTarget.Item("d", DockSide.Center)));
			Assert.Equal("dabc:b", Group(layout, "d"));
		}

		[Fact]
		public void AGroupCannotDockAgainstItself()
		{
			var layout = Make();
			Assert.False(layout.Tree.CanDock(["a", "b", "c"], DockTarget.Item("a", DockSide.Right)));
			Assert.False(layout.Tree.CanDock(["a", "b", "c"], DockTarget.Item("a", DockSide.Center)));
			Assert.True(layout.Tree.CanDock(["a", "b"], DockTarget.Item("a", DockSide.Right)));
			Assert.False(layout.Tree.CanDock(["a", "b"], DockTarget.Item("c", DockSide.Center))); // they are there already
			Assert.True(layout.Tree.CanDock(["a", "d"], DockTarget.Item("c", DockSide.Center)));
			Assert.False(layout.Tree.CanDock([], DockTarget.Item("c", DockSide.Center)));
		}

		[Fact]
		public void ATabPulledOutOfAWindowCanGoBackToItsPlace()
		{
			var layout = Make();
			FloatAll(layout, "a");
			var window = layout.Floats.Of("b")!;
			var before = window.Tree.Save()!;
			layout.Float(DockGroup.Only(layout.Find("b")!));
			Assert.Equal("b:b", Group(layout, "b"));
			Assert.Equal("ac:c", Group(layout, "a"));
			Assert.Same(window, layout.Floats.Of("a")); // the others keep their window

			layout.FloatAgain(window, before, layout.Find("b")!);
			Assert.Equal("abc:b", Group(layout, "a"));
			Assert.Single(layout.Floats.All);
		}

		[Fact]
		public void ATabOfAWindowDocksAloneAndAHiddenOneComesBackToIt()
		{
			var layout = Make();
			FloatAll(layout, "a");
			layout.Find("a")!.Dock();
			Assert.Equal("bc:b", Group(layout, "b"));
			layout.Find("b")!.Hide();
			Assert.Equal("c:c", Group(layout, "c"));
			Assert.True(layout.IsOpen(layout.Find("c")!));
			layout.Find("b")!.Show();
			Assert.Equal("bc:b", Group(layout, "c"));
			Assert.False(layout.IsOpen(layout.Find("c")!));
		}

		[Fact]
		public void TabsMoveWhereverTheyAre()
		{
			var layout = Make();
			int tree = 0, floats = 0;
			layout.Tree.Changed += (_, _) => tree++;
			layout.Floats.Changed += (_, _) => floats++;
			layout.MoveTab(layout.Find("a")!, layout.Find("c")!);
			Assert.Equal("bca:b", Group(layout, "a"));
			layout.MoveTab(layout.Find("a")!, layout.Find("d")!); // not one of its tabs
			layout.MoveTab(layout.Find("a")!, layout.Find("a")!);
			Assert.Equal(1, tree);
			FloatAll(layout, "a");
			floats = 0;
			layout.MoveTab(layout.Find("a")!, layout.Find("b")!);
			Assert.Equal("abc:b", Group(layout, "a"));
			Assert.Equal(1, floats);
		}

		[Fact]
		public void SeveralAtOnceIsOneArrangement()
		{
			var layout = Make();
			int arranged = 0, early = 0;
			layout.Arranged += (_, _) => arranged++;
			layout.Changed += (_, _) => early += layout.IsArranging ? 0 : 1;
			FloatAll(layout, "a");
			Assert.Equal((1, 0), (arranged, early));
			layout.DockBack(layout.GroupOf(layout.Find("a")!));
			Assert.Equal((2, 0), (arranged, early));
			Assert.False(layout.Dock(layout.GroupOf(layout.Find("a")!), DockTarget.Item("a", DockSide.Left)));
			Assert.False(layout.IsArranging);
		}

		[Fact]
		public void WindowsWithTabsAreSavedAndLoaded()
		{
			var layout = Make();
			FloatAll(layout, "a");
			layout.Find("d")!.Float();
			var state = System.Text.Json.JsonSerializer.Deserialize<DockLayoutState>(System.Text.Json.JsonSerializer.Serialize(layout.Save()))!;
			Assert.Single(state.Floats!); // d is alone: its state says enough

			var again = Make();
			again.Load(state);
			Assert.Equal("abc:b", Group(again, "a"));
			Assert.Equal("d:d", Group(again, "d"));

			var before = new DockLayout(); // loaded before its items are there
			before.Load(state);
			foreach (var id in new[] { "a", "b", "c", "d" }) before.Add(id, id, null);
			Assert.Equal("abc:b", Group(before, "a"));

			again.Load(state with { Floats = null }); // as saved by a build that had no tabs there
			Assert.Equal("a:a", Group(again, "a"));
			Assert.Equal(4, again.Floats.All.Count);
		}

		[Fact]
		public void ADamagedWindowIsDropped()
		{
			var layout = Make();
			FloatAll(layout, "a");
			var state = layout.Save();
			layout.Load(state with { Floats = [null!, new() { ItemIds = ["a", "a", "", "b"], ActiveId = "zz" }, new() { ItemIds = ["b", "c"] }, new()] });
			Assert.Equal("ab:a", Group(layout, "a"));
			Assert.Equal("c:c", Group(layout, "c"));
			layout.Load(state with { Items = state.Items.ToDictionary(i => i.Key, i => i.Value with { State = DockItemState.Docked, ShownState = DockItemState.Docked }) });
			Assert.Empty(layout.Floats.All);
		}

		[Fact]
		public void ALayoutSetKeepsWindowsApart()
		{
			var layout = Make();
			var set = new DockLayoutSet(layout, key => key == "one" ? ["a", "b", "c"] : ["a", "b", "c", "d"]);
			set.Switch("one");
			FloatAll(layout, "a");
			var window = layout.Floats.Of("a");
			set.Switch("two");
			layout.Float(DockGroup.Only(layout.Find("c")!));
			set.Switch("one");
			Assert.Equal("abc:b", Group(layout, "a"));
			set.Switch("two");
			Assert.Equal("ab:b", Group(layout, "a"));
			Assert.Equal("c:c", Group(layout, "c"));
			set.Reset();
			Assert.Empty(layout.Floats.All);
			Assert.NotNull(window);
		}

		[Theory]
		[InlineData(0, 10, 0)]    // on itself
		[InlineData(0, 90, 0)]    // on the wide one, but it would not lie under the pointer there
		[InlineData(0, 175, 1)]   // far enough
		[InlineData(0, 230, 2)]
		[InlineData(0, 900, 2)]   // past the end
		[InlineData(2, 190, 2)]   // the other way
		[InlineData(2, 100, 1)]
		[InlineData(2, 20, 0)]
		[InlineData(2, -50, 0)]
		[InlineData(1, 40, 0)]    // the wide one over a narrow one: at once
		[InlineData(1, 205, 2)]
		public void ADraggedTabTakesAPlaceItLiesUnder(int dragged, double x, int place)
		{
			Assert.Equal(place, DockTabOrder.PlaceAt([50, 150, 60], dragged, x));
		}

		[Fact]
		public void TabsNeverSwapBackAndForth()
		{
			var random = new Random(3);
			for (int round = 0; round < 2000; round++)
			{
				var widths = Enumerable.Range(0, random.Next(2, 6)).Select(_ => random.Next(6) == 0 ? 0.0 : random.Next(20, 200)).ToList();
				int dragged = random.Next(widths.Count);
				if (widths[dragged] == 0) continue;
				double x = random.Next(-20, 700);
				var place = DockTabOrder.PlaceAt(widths, dragged, x);
				var width = widths[dragged];
				widths.RemoveAt(dragged);
				widths.Insert(place, width);
				Assert.Equal(place, DockTabOrder.PlaceAt(widths, place, x));
			}
		}
	}
}
