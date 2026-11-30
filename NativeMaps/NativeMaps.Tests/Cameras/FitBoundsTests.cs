using NativeMaps.Core.Cameras;

namespace NativeMaps.Tests.Cameras
{
	public class FitBoundsTests
	{
		private static readonly GeoPoint SouthWest = new(-10, -10);
		private static readonly GeoPoint NorthEast = new(10, 10);

		private static MapCamera Camera(double bearing = 0)
		{
			var camera = new MapCamera { Bearing = bearing };
			camera.SetViewport(1000, 500);
			return camera;
		}

		// Moves the camera to the fit and says where the box's corners land on screen.
		private static (double X, double Y)[] Corners(MapCamera camera, ViewPadding padding = default, double maxZoom = double.PositiveInfinity)
		{
			var (center, zoom) = camera.FitBounds(SouthWest, NorthEast, padding, maxZoom);
			camera.CenterWorld = center;
			camera.Zoom = zoom;
			return new[] { SouthWest, NorthEast, new GeoPoint(-10, 10), new GeoPoint(10, -10) }
				.Select(p => camera.WorldToScreen(WebMercator.ToWorld(p))).ToArray();
		}

		[Fact]
		public void TheBoxFillsTheViewDownwards_WhenThatIsTheTighterWay()
		{
			var corners = Corners(Camera());

			// A square box in a wide view: it touches the top and bottom, and sits in the middle across.
			Assert.Equal(0, corners.Min(c => c.Y), 1);
			Assert.Equal(500, corners.Max(c => c.Y), 1);
			Assert.Equal(500, (corners.Min(c => c.X) + corners.Max(c => c.X)) / 2, 1);
		}

		[Fact]
		public void PaddingKeepsTheBoxInsideTheRoomLeft()
		{
			var corners = Corners(Camera(), new ViewPadding(Left: 300, Top: 50, Right: 100, Bottom: 50));

			Assert.Equal(50, corners.Min(c => c.Y), 1);
			Assert.Equal(450, corners.Max(c => c.Y), 1);
			// Centered in the room between x = 300 and x = 900.
			Assert.Equal(600, (corners.Min(c => c.X) + corners.Max(c => c.X)) / 2, 1);
		}

		[Fact]
		public void ATurnedMapFramesTheTurnedBox()
		{
			var corners = Corners(Camera(bearing: 45));

			Assert.All(corners, c =>
			{
				Assert.InRange(c.X, -0.5, 1000.5);
				Assert.InRange(c.Y, -0.5, 500.5);
			});
			Assert.Equal(500, corners.Max(c => c.Y) - corners.Min(c => c.Y), 1);
		}

		[Fact]
		public void MaxZoomCapsATinyBox()
		{
			var camera = Camera();
			var (_, zoom) = camera.FitBounds(new GeoPoint(-97.0, 35.0), new GeoPoint(-96.9999, 35.0001), maxZoom: 12);

			Assert.Equal(12, zoom);
		}
	}
}
