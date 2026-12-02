using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2: the fixed polar grid a site's sweeps are drawn on: azimuth bins of one radial's width (0.5 deg
	/// super-resolution, or 1 deg) round the site, by the sweep's gates out from it. Every frame of a loop at one site and
	/// tilt lands on the same grid, so the map mesh is built once and each frame is only its codes.
	/// </summary>
	/// <remarks>
	/// <code>
	///          bin 0 (centred on AzimuthOrigin)
	///             ╲ │ ╱         row = azimuth bin, column = gate: the image is Rows x Gates codes, one byte a gate,
	///         ─────site─────    draped over a mesh whose points sit on the bins' edges and every Nth gate's edge.
	///             ╱ │ ╲
	/// </code>
	/// Positions use V1's projection (radar-decode.js buildGates, geo.js metersPerDeg): a flat-earth offset from the
	/// site, 111 320 m a degree of latitude and that times cos(site latitude) a degree of longitude, the gate's range
	/// along the ground. Each radial owns its whole bin, so neighbouring radials meet edge to edge (V1 drew each one a
	/// degree wide, overlapping the next; the difference is at most a quarter of a degree).
	/// </remarks>
	public sealed record RadarPolarGrid(double SiteLatitude, double SiteLongitude, int Rows, double AzimuthOrigin, int Gates,
		double FirstGateMeters, double GateSpacingMeters)
	{
		private const double MetresPerDegree = 111320;

		/// <summary>The width of one azimuth bin, in degrees.</summary>
		public double AzimuthStep => 360.0 / Rows;

		/// <summary>The map place at an azimuth (degrees) and ground range (metres) from the site.</summary>
		public (double Longitude, double Latitude) PlaceAt(double azimuth, double rangeMeters)
		{
			var radians = azimuth * Math.PI / 180;
			var metresPerDegreeLon = MetresPerDegree * Math.Cos(SiteLatitude * Math.PI / 180);
			return (SiteLongitude + rangeMeters * Math.Sin(radians) / metresPerDegreeLon,
				SiteLatitude + rangeMeters * Math.Cos(radians) / MetresPerDegree);
		}

		/// <summary>
		/// The grid cell a map place falls in (the inverse of <see cref="PlaceAt"/>): its azimuth bin and gate, or null
		/// inside the first gate or past the last. Used by Inspect to read the value under the pointer.
		/// </summary>
		public (int Row, int Gate)? CellAt(double longitude, double latitude)
		{
			var metresPerDegreeLon = MetresPerDegree * Math.Cos(SiteLatitude * Math.PI / 180);
			var east = (longitude - SiteLongitude) * metresPerDegreeLon;
			var north = (latitude - SiteLatitude) * MetresPerDegree;
			var range = Math.Sqrt(east * east + north * north);
			var gate = (int)Math.Floor((range - FirstGateMeters) / GateSpacingMeters);
			if (range < FirstGateMeters || gate >= Gates) return null;
			var azimuth = Math.Atan2(east, north) * 180 / Math.PI;
			if (azimuth < 0) azimuth += 360;
			return (RadarSweepImage.BinOf(azimuth, AzimuthOrigin, AzimuthStep, Rows), gate);
		}

		/// <summary>
		/// The mesh to drape the image over: points on every bin edge by every <paramref name="gateStep"/>th gate edge
		/// (and the last), row by row from the edge before bin 0; each point's place in the image (0 to 1 across the gates,
		/// down the bins); and the triangles, three indices each.
		/// </summary>
		public (List<(double Longitude, double Latitude)> Points, List<(float X, float Y)> Image, uint[] Indices) Mesh(int gateStep = 8)
		{
			var columns = new List<int>();
			for (var g = 0; g < Gates; g += Math.Max(1, gateStep))
				columns.Add(g);
			columns.Add(Gates);
			var points = new List<(double, double)>((Rows + 1) * columns.Count);
			var image = new List<(float, float)>(points.Capacity);
			for (var edge = 0; edge <= Rows; edge++)
			{
				var azimuth = AzimuthOrigin + (edge - 0.5) * AzimuthStep;
				foreach (var gate in columns)
				{
					points.Add(PlaceAt(azimuth, FirstGateMeters + gate * GateSpacingMeters));
					image.Add(((float)gate / Gates, (float)edge / Rows));
				}
			}
			var across = columns.Count;
			var indices = new uint[Rows * (across - 1) * 6];
			for (int r = 0, i = 0; r < Rows; r++)
			{
				for (var c = 0; c < across - 1; c++)
				{
					var a = (uint)(r * across + c);
					var b = a + 1;
					var d = a + (uint)across;
					var e = d + 1;
					indices[i++] = a; indices[i++] = b; indices[i++] = e;
					indices[i++] = a; indices[i++] = e; indices[i++] = d;
				}
			}
			return (points, image, indices);
		}
	}

	/// <summary>RADAR ENGINE V2: a sweep laid onto its <see cref="RadarPolarGrid"/> as one byte code per gate.</summary>
	public static class RadarSweepImage
	{
		/// <summary>
		/// Bins <paramref name="sweep"/>'s radials by azimuth onto a polar grid round the site and turns each gate's raw code
		/// into an image code with <paramref name="toImageCode"/> (0 = not drawn). A bin no radial falls in stays 0; where
		/// two radials share a bin the later one wins, as the later one drew on top in V1.
		/// </summary>
		public static (RadarPolarGrid Grid, byte[] Codes) Bin(RadarSweep sweep, double siteLatitude, double siteLongitude,
			Func<ushort, byte> toImageCode)
		{
			ArgumentNullException.ThrowIfNull(toImageCode);
			return BinByIndex(sweep, siteLatitude, siteLongitude, gate => toImageCode(sweep.Codes[gate]));
		}

		/// <summary>
		/// The same, with each image code made from a gate's INDEX in the sweep (radial x gates + gate), for products whose
		/// values are not the raw codes (dealiased velocity).
		/// </summary>
		public static (RadarPolarGrid Grid, byte[] Codes) BinByIndex(RadarSweep sweep, double siteLatitude, double siteLongitude,
			Func<int, byte> toImageCode)
		{
			ArgumentNullException.ThrowIfNull(sweep);
			ArgumentNullException.ThrowIfNull(toImageCode);
			var step = AzimuthStep(sweep.Azimuths);
			var rows = (int)Math.Round(360 / step);
			var origin = AzimuthOrigin(sweep.Azimuths, step);
			var grid = new RadarPolarGrid(siteLatitude, siteLongitude, rows, origin, sweep.Gates, sweep.FirstGateMeters,
				sweep.GateSpacingMeters);
			var codes = new byte[rows * sweep.Gates];
			for (var radial = 0; radial < sweep.Radials; radial++)
			{
				var row = BinOf(sweep.Azimuths[radial], origin, step, rows);
				var from = radial * sweep.Gates;
				var to = row * sweep.Gates;
				for (var gate = 0; gate < sweep.Gates; gate++)
					codes[to + gate] = toImageCode(from + gate);
			}
			return (grid, codes);
		}

		/// <summary>The bin an azimuth falls in.</summary>
		public static int BinOf(double azimuth, double origin, double step, int rows)
		{
			var bin = (int)Math.Round((azimuth - origin) / step) % rows;
			return bin < 0 ? bin + rows : bin;
		}

		// The radials' spacing: half a degree (super-resolution) or one. Read from the typical gap between neighbours.
		internal static double AzimuthStep(IReadOnlyList<float> azimuths)
		{
			if (azimuths.Count < 2)
				return 1;
			var sorted = azimuths.Select(a => (double)a).OrderBy(a => a).ToList();
			var gaps = new List<double>(sorted.Count);
			for (var i = 1; i < sorted.Count; i++)
			{
				var gap = sorted[i] - sorted[i - 1];
				if (gap > 0.05)
					gaps.Add(gap);
			}
			if (gaps.Count == 0)
				return 1;
			gaps.Sort();
			return gaps[gaps.Count / 2] < 0.75 ? 0.5 : 1;
		}

		// Where the bins are centred: the radials' common place within a step (super-resolution radials sit at 0.25, 0.75,
		// ...), averaged round the circle so 0.49 and 0.01 agree, then rounded to 0.05 deg so frames share a grid.
		internal static double AzimuthOrigin(IReadOnlyList<float> azimuths, double step)
		{
			double sin = 0, cos = 0;
			foreach (var azimuth in azimuths)
			{
				var phase = 2 * Math.PI * azimuth / step;
				sin += Math.Sin(phase);
				cos += Math.Cos(phase);
			}
			if (sin == 0 && cos == 0)
				return 0;
			var origin = Math.Atan2(sin, cos) / (2 * Math.PI) * step;
			if (origin < 0)
				origin += step;
			origin = Math.Round(origin / 0.05) * 0.05;
			return origin >= step - 1e-9 ? 0 : origin;
		}
	}
}
