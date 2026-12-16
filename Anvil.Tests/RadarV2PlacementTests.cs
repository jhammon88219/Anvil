using System;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// RADAR ENGINE V2: where a gate lands on the map, against an independent answer: Py-ART's beam model
	/// (antenna_to_cartesian) for the distance along the ground and pyproj's WGS84 geodesic for the place.
	/// </summary>
	public class RadarV2PlacementTests
	{
		[Theory]
		// Site latitude and longitude, elevation, azimuth, range (m); the place, and the distance along the ground (m).
		[InlineData(35.333, -97.278, 0.5, 0, 100000, -97.278000000, 36.234097770, 99981.304)]
		[InlineData(35.333, -97.278, 0.5, 45, 100000, -96.494226384, 35.967652880, 99981.304)]
		[InlineData(35.333, -97.278, 0.5, 135, 230000, -95.521595200, 33.854868859, 229880.780)]
		[InlineData(35.333, -97.278, 0.5, 270, 230000, -99.805925662, 35.306566705, 229880.780)]
		[InlineData(35.333, -97.278, 0.5, 315, 460000, -100.985452781, 38.203632239, 459317.061)]
		[InlineData(48.393, -100.865, 0.5, 135, 230000, -98.731271866, 46.910799275, 229880.780)]
		[InlineData(48.393, -100.865, 0.5, 315, 460000, -105.515167360, 51.223126080, 459317.061)]
		[InlineData(35.333, -97.278, 19.5, 45, 100000, -96.542322965, 35.929144239, 93891.354)]
		public void AGate_LandsWherePyArtAndPyprojPutIt(double siteLat, double siteLon, double elevation, double azimuth, double range,
			double longitude, double latitude, double ground)
		{
			Assert.Equal(ground, RadarBeam.GroundMeters(range, elevation), 2);
			var grid = new RadarPolarGrid(siteLat, siteLon, elevation, 720, 0.25, 1832, 2125, 250);
			var (lon, lat) = grid.PlaceAt(azimuth, range);
			Assert.Equal(longitude, lon, 7);   // about a centimetre
			Assert.Equal(latitude, lat, 7);
		}

		[Theory]
		[InlineData(35.333, -97.278, 36.5, -95.1, 55.99224925481472, 235386.7765553776)]
		[InlineData(13.456, 144.811, 14.0, -179.0, 84.713876366925, 3910835.0994603904)]   // Guam, across the date line
		[InlineData(0.0, 10.0, 0.0, 12.0, 90.0, 222638.98158654713)]                       // along the equator
		public void DistanceAndDirection_MatchPyproj(double lat1, double lon1, double lat2, double lon2, double azimuth, double meters)
		{
			var between = Geodesic.Between(lat1, lon1, lat2, lon2);
			Assert.Equal(azimuth, between.Azimuth, 7);
			Assert.Equal(meters, between.Meters, 2);
		}

		[Fact]
		public void OddPlaces_HaveAnAnswerOrNone_NeverAWrongGate()
		{
			Assert.Equal((0, 0), Geodesic.Between(35, -97, 35, -97));
			var grid = new RadarPolarGrid(35, -97, 0.5, 720, 0.25, 1832, 2125, 250);
			Assert.Null(grid.CellAt(-97, 35));           // on the radar
			Assert.Null(grid.CellAt(83.0001, -35));      // the other side of the Earth
			Assert.Null(grid.CellAt(100, 20));
			Assert.Null(grid.CellAt(double.NaN, 35));
		}

		[Theory]
		[InlineData(0.5, 1832)]
		[InlineData(19.5, 240)]
		[InlineData(60, 80)]
		public void EveryGate_ReadsBackAsItself(double elevation, int gates)
		{
			var grid = new RadarPolarGrid(64.5, -165.3, elevation, 720, 0.25, gates, 2125, 250);   // Nome, far north
			for (var gate = 0; gate < gates; gate += 7)
			{
				var row = gate * 31 % 720;
				var (lon, lat) = grid.PlaceAt(0.25 + row * 0.5, 2125 + (gate + 0.5) * 250);
				Assert.Equal((row, gate), grid.CellAt(lon, lat));
			}
		}

		[Fact]
		public void FramesOfOneTilt_ShareAGrid()
		{
			Assert.Equal(RadarBeam.DrawnElevation(0.4834), RadarBeam.DrawnElevation(0.5273));
			Assert.Equal(0, RadarBeam.DrawnElevation(double.NaN));
		}

		[Theory]
		[InlineData(0.5)]
		[InlineData(19.5)]
		public void TheCoverageRing_MeetsTheEdgeOfTheGates(double elevation)
		{
			var grid = new RadarPolarGrid(35.333, -97.278, elevation, 360, 0, 280, 2000, 250);
			var reach = RadarBeam.GroundMeters(2000 + 280 * 250, elevation);
			foreach (var azimuth in Enumerable.Range(0, 24).Select(i => i * 15.0))
			{
				var edge = grid.PlaceAt(azimuth, 2000 + 280 * 250);
				var ring = RadarScope.SiteToLngLat(35.333, -97.278, reach, azimuth * Math.PI / 180);
				Assert.Equal(edge.Longitude, ring.Longitude, 9);
				Assert.Equal(edge.Latitude, ring.Latitude, 9);
			}
		}
	}
}
