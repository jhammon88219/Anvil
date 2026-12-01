using NativeMaps.Core.Cameras;

namespace NativeMaps.Tests.Cameras
{
	public class MapPanesTests
	{
		[Fact]
		public void OnePaneFillsTheView()
		{
			Assert.Equal(1, MapPanes.Single.Count);
			Assert.Equal(new PaneBounds(0, 0, 800, 600), MapPanes.Single.Bounds(0, 800, 600));
			Assert.Equal(0, MapPanes.Single.PaneAt(799, 599, 800, 600));
		}

		[Fact]
		public void TwoAcrossShareWhatTheGutterLeaves()
		{
			var panes = new MapPanes(2, 1, Gutter: 5);

			Assert.Equal(new PaneBounds(0, 0, 397.5, 600), panes.Bounds(0, 800, 600));
			Assert.Equal(new PaneBounds(402.5, 0, 397.5, 600), panes.Bounds(1, 800, 600));
		}

		[Fact]
		public void BottomRowFirst_PutsPaneZeroBottomLeft()
		{
			var panes = new MapPanes(2, 2, Gutter: 10, BottomRowFirst: true);

			Assert.Equal(new PaneBounds(0, 305, 395, 295), panes.Bounds(0, 800, 600));   // bottom left
			Assert.Equal(new PaneBounds(405, 305, 395, 295), panes.Bounds(1, 800, 600)); // bottom right
			Assert.Equal(new PaneBounds(0, 0, 395, 295), panes.Bounds(2, 800, 600));     // top left
			Assert.Equal(3, panes.PaneAt(700, 100, 800, 600));
			Assert.Equal(0, panes.PaneAt(10, 590, 800, 600));
		}

		[Fact]
		public void TopRowFirstReadsLikeText()
		{
			var panes = new MapPanes(2, 2);

			Assert.Equal(new PaneBounds(0, 0, 400, 300), panes.Bounds(0, 800, 600));
			Assert.Equal(new PaneBounds(400, 300, 400, 300), panes.Bounds(3, 800, 600));
		}

		[Fact]
		public void AGutterCountsForTheNearerPane_AndOutsideForTheEdgePane()
		{
			var panes = new MapPanes(2, 1, Gutter: 10);   // panes 0-395 and 405-800

			Assert.Equal(0, panes.PaneAt(399, 300, 800, 600));
			Assert.Equal(1, panes.PaneAt(401, 300, 800, 600));
			Assert.Equal(0, panes.PaneAt(-50, 300, 800, 600));
			Assert.Equal(1, panes.PaneAt(900, 300, 800, 600));
		}

		[Fact]
		public void APaneOutOfRangeGivesPaneZero_AndNonsenseCountsAsOne()
		{
			var panes = new MapPanes(2, 1);
			Assert.Equal(panes.Bounds(0, 800, 600), panes.Bounds(7, 800, 600));

			var nonsense = new MapPanes(0, -3, Gutter: -4);
			Assert.Equal(1, nonsense.Count);
			Assert.Equal(new PaneBounds(0, 0, 800, 600), nonsense.Bounds(0, 800, 600));
		}
	}
}
