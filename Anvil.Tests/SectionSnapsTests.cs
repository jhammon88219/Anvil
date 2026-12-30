using System.Linq;
using DragDock;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>The heights each section snaps to, in px of the whole section. They come from what each one shows, so a change there that
	/// moves one shows up here.</summary>
	public class SectionSnapsTests
	{
		[Fact]
		public void Each_section_snaps_to_the_heights_it_was_drawn_for()
		{
			var map = PastCastTimeframeLoadTests.NewMap();
			AssertHeights(map.RadarConsoleDock, 40, 70, 96, 120, 138);
			AssertHeights(map.NowCastActivityDock, 40, 70, 96, 122, 180, 322, 348);
			AssertHeights(map.PastCastActivityDock, 40, 70, 96, 153, 341);
			AssertHeights(map.ForeCastActivityDock, 40, 70, 96);
			AssertHeights(map.WarningCardsDock, 40, 70, 102, 122, 219, 304, 441);
			AssertHeights(map.NowCastSelectedDetailsDock, 40, 70, 96, 110, 150);
			AssertHeights(map.PastCastSelectedDetailsDock, 40, 70, 96, 110, 150);
			AssertHeights(map.PastCastCastingDock, 40, 70, 96, 126, 160);
			AssertHeights(map.NowCastLayersDock, 40, 70, 102, 182, 296);
			AssertHeights(map.PastCastLayersDock, 40, 70, 134, 182, 372);
			AssertHeights(map.ForeCastLayersDock, 40, 70, 106);
			AssertHeights(map.ProductsAndTiltsDock, 40, 70, 80, 100, 126, 164, 218);
			AssertHeights(map.MapToolsDock, 40, 70, 106, 142, 225, 353);
		}

		private static void AssertHeights(DockItem section, params double[] heights) =>
			Assert.Equal(heights, section.Snaps!.Heights.Where(h => !h.IsPartOfWindow).Select(h => h.Value));
	}
}
