using NativeMaps.Core.Cameras;

namespace NativeMaps.Tests.Cameras
{
	public class WebMercatorTests
	{
		[Theory]
		[InlineData(0, 0, 0.5, 0.5)]
		[InlineData(-180, 0, 0, 0.5)]
		[InlineData(180, 0, 1, 0.5)]
		[InlineData(0, WebMercator.MaxLatitude, 0.5, 0)]
		[InlineData(0, -WebMercator.MaxLatitude, 0.5, 1)]
		public void MapsKnownPlaces(double longitude, double latitude, double x, double y)
		{
			var world = WebMercator.ToWorld(new GeoPoint(longitude, latitude));

			Assert.Equal(x, world.X, 9);
			Assert.Equal(y, world.Y, 9);
		}

		[Fact]
		public void ClampsLatitudesPastTheSquaresEdge()
		{
			Assert.Equal(0, WebMercator.ToWorld(new GeoPoint(0, 90)).Y, 9);
			Assert.Equal(1, WebMercator.ToWorld(new GeoPoint(0, -90)).Y, 9);
		}

		[Theory]
		[InlineData(-97.5164, 35.4676)] // Oklahoma City
		[InlineData(151.2093, -33.8688)]
		[InlineData(-179.9, 84)]
		public void RoundTrips(double longitude, double latitude)
		{
			var back = WebMercator.ToGeo(WebMercator.ToWorld(new GeoPoint(longitude, latitude)));

			Assert.Equal(longitude, back.Longitude, 9);
			Assert.Equal(latitude, back.Latitude, 9);
		}

		[Fact]
		public void MatchesTheTileGrid()
		{
			// Oklahoma City is in tile 10/234/403 of the standard XYZ grid. By hand: column = (180 - 97.5164) / 360 * 1024
			// = 234.6; row = (0.5 - ln(tan(45 + 35.4676 / 2 degrees)) / (2 pi)) * 1024 = 403.96.
			var world = WebMercator.ToWorld(new GeoPoint(-97.5164, 35.4676));

			Assert.Equal(234, (int)(world.X * 1024));
			Assert.Equal(403, (int)(world.Y * 1024));
		}
	}
}
