using System.Linq;
using Xunit;
using static DragDock.DockNodeState;

namespace DragDock.Tests
{
	/// <summary>The order of the Ctrl+Tab list. "-" is the app's background.</summary>
	public class DockLastUsedTests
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

		private static string Order(DockLayout layout, bool withDocked = true) =>
			string.Concat(layout.LastUsed(withDocked).Select(i => i?.Id ?? "-"));

		private static void Use(DockLayout layout, string ids)
		{
			foreach (var id in ids) layout.Use(layout.Find(id.ToString()));
		}

		[Fact]
		public void BeforeAnythingIsUsedTheOnesInFrontComeFirst() => Assert.Equal("-abdc", Order(Make()));

		[Fact]
		public void TheLastUsedIsFirst()
		{
			var layout = Make();
			Use(layout, "dc");
			Assert.Equal("cd-ab", Order(layout));
			layout.Use(null);
			Assert.Equal("-cdab", Order(layout));
			Use(layout, "d");
			Assert.Equal("d-cab", Order(layout));
		}

		[Fact]
		public void GoingToTheSecondEachTimeSwapsBetweenTwo()
		{
			var layout = Make();
			Use(layout, "ad");
			var walk = string.Concat(Enumerable.Range(0, 4).Select(_ =>
			{
				layout.Use(layout.LastUsed()[1]);
				return layout.InUse!.Id;
			}));
			Assert.Equal("adad", walk);
		}

		[Fact]
		public void AHiddenOneIsNotListedAndComesBackWhereItWas()
		{
			var layout = Make();
			Use(layout, "ad");
			layout.Find("a")!.Hide();
			Assert.Equal("d-bc", Order(layout));
			layout.Find("a")!.Show();
			Assert.Equal("da-bc", Order(layout));
			layout.Find("d")!.IsAvailable = false; // it was in use: the background is now
			Assert.Equal("-abc", Order(layout));
		}

		[Fact]
		public void FloatingOnesAreListedOnceAndAloneWhileTheDockedAreNotOnScreen()
		{
			var layout = Make();
			layout.Find("b")!.Float();
			Assert.Equal("-acdb", Order(layout));
			Assert.Equal("-b", Order(layout, withDocked: false));
		}
	}
}
