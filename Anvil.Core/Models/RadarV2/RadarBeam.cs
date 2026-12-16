using System;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2: from range along the beam (what the radar measures) to distance along the ground (what a map shows),
	/// and back. The beam climbs as it goes out and bends down a little in the air: the standard model, a straight beam over
	/// an Earth 4/3 its real size. At half a degree the two ranges are 0.1 km apart at 230 km; at 19.5 degrees, 3 km at 50 km.
	/// </summary>
	/// <remarks>The radar's own height is left out: a radar 2 km up changes the ground range by 0.03 percent.</remarks>
	public static class RadarBeam
	{
		private const double BentEarthMeters = 6371000 * 4.0 / 3;

		/// <summary>
		/// The angle a cut is drawn at: its median elevation to a tenth of a degree (0 when it has none), so frames whose
		/// antenna settled a few hundredths apart share one grid. The rounding moves a gate by about 20 m at the most.
		/// </summary>
		public static double DrawnElevation(double elevation) => double.IsFinite(elevation) ? Math.Round(elevation, 1) : 0;

		/// <summary>The distance along the ground under a point <paramref name="slantMeters"/> along the beam.</summary>
		public static double GroundMeters(double slantMeters, double elevation)
		{
			var (sin, cos) = Math.SinCos(elevation * Math.PI / 180);
			return BentEarthMeters * Math.Atan2(slantMeters * cos, BentEarthMeters + slantMeters * sin);
		}

		/// <summary>The range along the beam to the point above a distance along the ground (the inverse of <see cref="GroundMeters"/>).</summary>
		public static double SlantMeters(double groundMeters, double elevation)
		{
			var angle = groundMeters / BentEarthMeters;
			return BentEarthMeters * Math.Sin(angle) / Math.Cos(elevation * Math.PI / 180 + angle);
		}
	}
}
