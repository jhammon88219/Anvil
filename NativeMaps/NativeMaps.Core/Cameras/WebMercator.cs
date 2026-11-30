using System;

namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// The Web Mercator projection every web map uses: longitude maps straight across, latitude is stretched more and
	/// more toward the poles so that shapes keep their angles. The world becomes a square by cutting it off at about
	/// 85.05 degrees north and south, where the stretch makes the map exactly as tall as it is wide.
	/// </summary>
	public static class WebMercator
	{
		/// <summary>The latitude where the square world ends: atan(sinh(pi)) in degrees.</summary>
		public const double MaxLatitude = 85.051128779806589;

		public static WorldPoint ToWorld(GeoPoint point)
		{
			var latitude = Math.Clamp(point.Latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180.0;
			var x = (point.Longitude + 180.0) / 360.0;
			var y = 0.5 - Math.Log(Math.Tan(Math.PI / 4.0 + latitude / 2.0)) / (2.0 * Math.PI);
			return new WorldPoint(x, y);
		}

		public static GeoPoint ToGeo(WorldPoint point)
		{
			var longitude = point.X * 360.0 - 180.0;
			var latitude = Math.Atan(Math.Sinh(Math.PI * (1.0 - 2.0 * point.Y))) * 180.0 / Math.PI;
			return new GeoPoint(longitude, latitude);
		}
	}
}
