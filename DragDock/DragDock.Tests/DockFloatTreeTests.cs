using System.Linq;
using System.Text.Json;
using Xunit;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>Floating windows that hold items beside each other: docking in them, and moving, hiding and saving all of one.</summary>
	public class DockFloatTreeTests
	{
		private static readonly DockMetrics s_metrics = new(100, 50, 30, 6, 100, 100);

		// a, b, c and d are stacked on the left, the background is on the right.
		private static DockLayout Make()
		{
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "c", "d" }) layout.Add(id, id.ToUpperInvariant(), null);
			layout.Tree.SetDefault(Row(Column(1, Tabs(1, "a"), Tabs(1, "b"), Tabs(1, "c"), Tabs(1, "d")), Background(3)));
			return layout;
		}

		// The same with a floating, b to its right in the same window, and c a tab with b.
		private static DockLayout MakeWindow(out DockFloat window)
		{
			var layout = Make();
			layout.Find("a")!.Float();
			window = layout.Floats.Of("a")!;
			Assert.True(In(layout, window, "b", DockTarget.Item("a", DockSide.Right)));
			Assert.True(In(layout, window, "c", DockTarget.Item("b", DockSide.Center)));
			return layout;
		}

		private static bool In(DockLayout layout, DockFloat window, string id, DockTarget target) =>
			layout.DockIn(window, DockGroup.Only(layout.Find(id)!), target);

		// Tabs as "ab", side by side as [..], stacked as (..).
		private static string Shape(DockNodeState? s) => s?.Kind switch
		{
			null => "",
			DockNodeKind.Tabs => string.Join("", s.ItemIds!),
			DockNodeKind.Background => "*",
			DockNodeKind.Row => "[" + string.Join(" ", s.Children!.Select(Shape)) + "]",
			_ => "(" + string.Join(" ", s.Children!.Select(Shape)) + ")",
		};

		[Fact]
		public void ItemsDockInAWindowOnEverySideAndAsTabs()
		{
			var layout = MakeWindow(out var window);
			Assert.Equal("[a bc]", Shape(window.Tree.Save()));
			Assert.True(In(layout, window, "d", DockTarget.Window(DockSide.Bottom)));
			Assert.Equal("([a bc] d)", Shape(window.Tree.Save()));
			Assert.Single(layout.Floats.All);
			Assert.All(layout.Items, i => Assert.True(i.IsFloating));
			Assert.True(layout.IsOpen(layout.Find("a")!));
			Assert.True(layout.IsOpen(layout.Find("c")!));
			Assert.False(layout.IsOpen(layout.Find("b")!)); // behind c
			Assert.Empty(layout.Tree.Arrange(1000, 600, s_metrics).Cells);
		}

		[Fact]
		public void AGroupIsTheTabsAndTheWindowIsAllOfIt()
		{
			var layout = MakeWindow(out var window);
			Assert.Equal(["a"], layout.GroupOf(layout.Find("a")!).Items.Select(i => i.Id));
			Assert.Equal(["b", "c"], layout.GroupOf(layout.Find("b")!).Items.Select(i => i.Id));
			var all = layout.AllIn(window)!;
			Assert.Equal(["a", "b", "c"], all.Items.Select(i => i.Id));
			Assert.Equal("c", all.Front.Id); // the last one that came
			layout.Use(layout.Find("a"));
			Assert.Equal("a", layout.AllIn(window)!.Front.Id);
			layout.Find("a")!.Hide(); // one place left: only tabs
			Assert.Null(layout.AllIn(window)!.Arrangement);
			Assert.Equal("c", layout.AllIn(window)!.Front.Id);
		}

		[Fact]
		public void AnItemTakesTheFrameOfTheWindowItDocksIn()
		{
			var layout = Make();
			layout.Find("a")!.Float();
			layout.Find("a")!.FloatingBounds = new DockItemBounds(10, 20, 300, 400);
			layout.Find("b")!.FloatingBounds = new DockItemBounds(1, 2, 3, 4);
			In(layout, layout.Floats.Of("a")!, "b", DockTarget.Item("a", DockSide.Bottom));
			Assert.Equal(new DockItemBounds(10, 20, 300, 400), layout.Find("b")!.FloatingBounds);
		}

		[Fact]
		public void AWholeWindowDocksAsItIsArranged()
		{
			var layout = MakeWindow(out var window);
			var all = layout.AllIn(window)!;
			var ids = all.Items.Select(i => i.Id).ToList();
			var target = DockTarget.Item("d", DockSide.Top);
			var preview = layout.Tree.Preview(ids, target, 1000, 600, s_metrics, all.Arrangement)!.Value;
			Assert.False(layout.Dock(all, DockTarget.Item("d", DockSide.Center)));
			Assert.Equal(3, layout.Floats.Of("a")!.ItemIds.Count);
			Assert.True(layout.Dock(all, target));
			Assert.Equal("[([a bc] d) *]", Shape(layout.Tree.Save()));
			Assert.Empty(layout.Floats.All);
			var cells = layout.Tree.Arrange(1000, 600, s_metrics).Cells;
			Assert.Equal(preview.X, cells.Single(c => c.ActiveId == "a").Rect.X, 6);
			Assert.Equal(preview.X + preview.Width, cells.Single(c => c.ActiveId == "c").Rect is var r ? r.X + r.Width : 0, 6);
		}

		[Fact]
		public void AWholeWindowDocksInAnotherWindow()
		{
			var layout = MakeWindow(out var window);
			layout.Find("d")!.Float();
			var other = layout.Floats.Of("d")!;
			Assert.True(layout.DockIn(other, layout.AllIn(window)!, DockTarget.Item("d", DockSide.Left)));
			Assert.Equal("[a bc d]", Shape(other.Tree.Save()));
			Assert.Same(other, Assert.Single(layout.Floats.All));
			Assert.False(layout.DockIn(window, DockGroup.Only(layout.Find("d")!), DockTarget.Window(DockSide.Left))); // gone
		}

		[Fact]
		public void AWholeWindowGoesBackWithItsFrontsInFront()
		{
			var layout = Make();
			layout.Tree.Load(Row(Tabs(1, "a", "b"), Tabs(1, "c", "d"), Background(3)));
			layout.Find("b")!.Float();
			var window = layout.Floats.Of("b")!;
			In(layout, window, "d", DockTarget.Item("b", DockSide.Right));
			layout.DockBack(layout.AllIn(window)!);
			Assert.True(layout.IsOpen(layout.Find("b")!));
			Assert.True(layout.IsOpen(layout.Find("d")!));
		}

		[Fact]
		public void HidingAWindowHidesAllItShowsAndTheyComeBackInPlace()
		{
			var layout = MakeWindow(out var window);
			layout.Hide(layout.AllIn(window)!);
			Assert.All(new[] { "a", "b", "c" }, id => Assert.False(layout.Find(id)!.IsVisible));
			Assert.Null(layout.AllIn(window));
			foreach (var id in new[] { "c", "a", "b" }) layout.Find(id)!.Show();
			Assert.Equal("[a bc]", Shape(window.Tree.Save()));
			layout.Find("a")!.Hide();
			layout.Hide(layout.AllIn(window)!); // only tabs now: one at a time
			Assert.Equal(1, new[] { "b", "c" }.Count(id => layout.Find(id)!.IsVisible));
		}

		[Fact]
		public void APartPulledOutCanGoBackWhereItWas()
		{
			var layout = MakeWindow(out var window);
			var before = window.Tree.Save()!;
			layout.Float(layout.GroupOf(layout.Find("b")!));
			Assert.Equal(2, layout.Floats.All.Count);
			layout.FloatAgain(window, before, layout.Find("c")!);
			Assert.Equal("[a bc]", Shape(window.Tree.Save()));
			Assert.Same(window, Assert.Single(layout.Floats.All));
		}

		[Fact]
		public void OpenShowsAShutOneWhereverItIs()
		{
			var layout = Make();
			layout.Find("a")!.Float();
			var window = layout.Floats.Of("a")!;
			In(layout, window, "b", DockTarget.Item("a", DockSide.Bottom));
			window.Tree.SetShut("b", true);
			Assert.False(layout.IsOpen(layout.Find("b")!));
			layout.Open(layout.Find("b")!);
			Assert.True(layout.IsOpen(layout.Find("b")!));
		}

		[Fact]
		public void TheArrangementOfAWindowIsSavedAndLoaded()
		{
			var layout = MakeWindow(out _);
			var state = JsonSerializer.Deserialize<DockLayoutState>(JsonSerializer.Serialize(layout.Save()))!;
			var again = Make();
			again.Load(state);
			Assert.Equal("[a bc]", Shape(Assert.Single(again.Floats.All).Tree.Save()));

			// What a build that only knew tabs there saved.
			again.Load(state with { Floats = [new() { ItemIds = ["b", "a", "c"], ActiveId = "a" }] });
			var window = Assert.Single(again.Floats.All);
			Assert.Equal("bac", Shape(window.Tree.Save()));
			Assert.Equal("a", again.AllIn(window)!.Front.Id);
		}

		[Fact]
		public void ADamagedArrangementLosesOnlyWhatMakesNoSense()
		{
			var layout = Make();
			foreach (var item in layout.Items) item.Float();
			var state = layout.Save();
			layout.Load(state with { Floats = [new() { Tree = Row(Background(), Tabs(1, "a", "a"), Row(), null!, Tabs(1, "b")) }, new() { Tree = Tabs(1, "b", "c") }, new() { Tree = Background() }] });
			Assert.Equal("[a b]", Shape(layout.Floats.Of("a")!.Tree.Save())); // no background in a window
			Assert.Equal(3, layout.Floats.All.Count);
		}

		[Fact]
		public void EveryMoveKeepsEveryItemInOneWindow()
		{
			var random = new Random(5);
			var sides = Enum.GetValues<DockSide>();
			for (int round = 0; round < 300; round++)
			{
				var layout = Make();
				for (int step = 0; step < 25; step++)
				{
					var item = layout.Items[random.Next(4)];
					var against = layout.Items[random.Next(4)];
					var group = random.Next(3) switch
					{
						0 => DockGroup.Only(item),
						1 => layout.GroupOf(item),
						_ => layout.Floats.Of(item.Id) is { } w && item.IsFloating ? layout.AllIn(w)! : DockGroup.Only(item),
					};
					var side = sides[random.Next(5)];
					switch (random.Next(6))
					{
						case 0: layout.Float(group); break;
						case 1: layout.DockBack(group); break;
						case 2: layout.Hide(group); break;
						case 3: layout.Dock(group, DockTarget.Item(against.Id, side)); break;
						default:
							if (layout.Floats.Of(against.Id) is { } into && layout.AllIn(into) is not null) layout.DockIn(into, group, DockTarget.Item(against.Id, side));
							break;
					}
					Assert.Equal(layout.Items.Where(i => i.ShownState == DockItemState.Floating).Select(i => i.Id).Order(),
						layout.Floats.All.SelectMany(f => f.ItemIds).Order());
					Assert.All(layout.Floats.All, f => Assert.NotNull(f.Tree.Root));
					Assert.Equal(4, layout.Tree.ItemIds.Count);
				}
			}
		}
	}
}
