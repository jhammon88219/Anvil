using System.Linq;
using Xunit;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>Stepping through sections and tabs from the keyboard.</summary>
	public class DockNextTests
	{
		// a over b and c (tabs) on the left, the background, then d on the right. e is hidden.
		private static DockLayout Make()
		{
			var layout = new DockLayout();
			foreach (var id in new[] { "a", "b", "c", "d", "e" }) layout.Add(id, id.ToUpperInvariant(), null);
			layout.Tree.SetDefault(Row(Column(1, Tabs(1, "a"), Tabs(1, "b", "c")), Background(3), Column(1, Tabs(1, "d"), Tabs(1, "e"))));
			layout.Find("e")!.Hide();
			return layout;
		}

		// What the key visits, one press after another.
		private static string Walk(DockLayout layout, int presses, bool back = false, bool withDocked = true) =>
			string.Concat(Enumerable.Range(0, presses).Select(_ =>
			{
				layout.Use(layout.Next(back, withDocked));
				return layout.InUse?.Id ?? "-";
			}));

		[Fact]
		public void GoesRoundTheFrontOfEveryPlace()
		{
			var layout = Make();
			Assert.Equal("abdab", Walk(layout, 5));
			layout.Use(null);
			Assert.Equal("dbad", Walk(layout, 4, back: true));
		}

		[Fact]
		public void GoesToTheTabInFront()
		{
			var layout = Make();
			layout.BringToFront(layout.Find("c")!);
			Assert.Equal("acd", Walk(layout, 3));
		}

		[Fact]
		public void FloatingWindowsComeAfterTheDockedOnes()
		{
			var layout = Make();
			layout.Find("a")!.Float();
			Assert.Equal("bdab", Walk(layout, 4));
			Assert.True(layout.DockIn(layout.Floats.Of("a")!, DockGroup.Only(layout.Find("d")!), DockTarget.Item("a", DockSide.Right)));
			layout.Use(null);
			Assert.Equal("badb", Walk(layout, 4));
		}

		[Fact]
		public void ATabThatFloatsIsCountedWhereItIsNow()
		{
			var layout = Make();
			layout.Find("c")!.Float(); // b still shows where c was
			layout.Use(layout.Find("c"));
			Assert.Equal("abdca", Walk(layout, 5));
			layout.Use(layout.Find("c"));
			Assert.Equal("dbac", Walk(layout, 4, back: true));
		}

		[Fact]
		public void DockedOnesAreLeftOutWhileTheyAreNotOnScreen()
		{
			var layout = Make();
			Assert.Null(layout.Next(withDocked: false));
			layout.Find("a")!.Float();
			layout.Use(layout.Find("d"));
			Assert.Equal("aa", Walk(layout, 2, withDocked: false));
		}

		[Fact]
		public void NothingOnScreenGoesNowhere()
		{
			var layout = Make();
			foreach (var item in layout.Items) item.Hide();
			Assert.Null(layout.Next());
			Assert.Null(layout.NextTab());
		}

		[Fact]
		public void TabsGoRoundBothWays()
		{
			var layout = Make();
			Assert.Null(layout.NextTab()); // nothing in use
			layout.Use(layout.Find("a"));
			Assert.Null(layout.NextTab()); // no tabs
			layout.Dock(layout.Find("d")!, DockTarget.Item("b", DockSide.Center));
			layout.Use(layout.Find("b"));
			Assert.Equal("c", layout.NextTab()!.Id);
			Assert.Equal("d", layout.NextTab(back: true)!.Id);
			layout.Find("c")!.Hide();
			Assert.Equal("d", layout.NextTab()!.Id);
		}
	}
}
