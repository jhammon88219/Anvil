using System;
using System.Collections.Generic;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Sources.GeoJson
{
	/// <summary>
	/// Cuts <see cref="GeoJsonShape"/>s into one vector tile: each shape is clipped to the tile's square plus a margin,
	/// rounded to the tile's whole-number grid, and written as a single-layer tile.
	/// </summary>
	/// <remarks>
	/// The margin (<see cref="Buffer"/>) is why a thick outline has no seam where two tiles meet: each tile draws the line a
	/// little past its own edge, and the renderer trims every tile to its square. A clipped polygon gets extra edges along
	/// the margin's border; they lie outside the square, so they are never seen, even when the polygon is outlined.
	/// Rounding to the grid also does the simplifying a zoomed-out view needs: points that land on the same grid spot merge.
	/// </remarks>
	internal static class GeoJsonTiler
	{
		/// <summary>The tile grid: 4096 steps across, the usual vector tile extent.</summary>
		public const int Extent = 4096;

		/// <summary>The margin around the square that shapes are kept in, in grid steps.</summary>
		public const int Buffer = 64;

		private const double Low = -Buffer;
		private const double High = Extent + Buffer;

		/// <summary>The tile's bytes, or null if no shape reaches it.</summary>
		public static byte[]? Build(IReadOnlyList<GeoJsonShape> shapes, TileCoord tile, string layerName)
		{
			var scale = (double)(1 << tile.Z);
			var margin = (double)Buffer / Extent / scale;
			var minX = tile.X / scale - margin;
			var maxX = (tile.X + 1) / scale + margin;
			var minY = tile.Y / scale - margin;
			var maxY = (tile.Y + 1) / scale + margin;

			var writer = new MvtWriter(layerName, Extent);
			var parts = new List<IReadOnlyList<(int X, int Y)>>();
			foreach (var shape in shapes)
			{
				if (shape.MaxX < minX || shape.MinX > maxX || shape.MaxY < minY || shape.MinY > maxY)
					continue;
				parts.Clear();
				switch (shape.Kind)
				{
					case MvtGeometryType.Point:
						AddPoints(shape, tile, scale, parts);
						break;
					case MvtGeometryType.LineString:
						foreach (var line in shape.Parts)
							AddLines(ToTile(line, tile, scale), parts);
						break;
					case MvtGeometryType.Polygon:
						AddPolygons(shape, tile, scale, parts);
						break;
				}
				if (parts.Count > 0)
					writer.AddFeature(shape.Kind, parts, shape.Properties);
			}
			return writer.ToTile();
		}

		private static List<(double X, double Y)> ToTile(double[] world, TileCoord tile, double scale)
		{
			var points = new List<(double X, double Y)>(world.Length / 2);
			for (var i = 0; i < world.Length; i += 2)
				points.Add(((world[i] * scale - tile.X) * Extent, (world[i + 1] * scale - tile.Y) * Extent));
			return points;
		}

		private static void AddPoints(GeoJsonShape shape, TileCoord tile, double scale, List<IReadOnlyList<(int X, int Y)>> parts)
		{
			var kept = new List<(int X, int Y)>();
			foreach (var (x, y) in ToTile(shape.Parts[0], tile, scale))
			{
				if (x >= Low && x <= High && y >= Low && y <= High)
					kept.Add(Round(x, y));
			}
			if (kept.Count > 0)
				parts.Add(kept);
		}

		// Each segment is clipped to the box on its own (Liang-Barsky); consecutive pieces join back into one line until
		// the line leaves the box, so a line that wanders out and back becomes several lines.
		private static void AddLines(List<(double X, double Y)> points, List<IReadOnlyList<(int X, int Y)>> parts)
		{
			List<(int X, int Y)>? current = null;
			for (var i = 0; i + 1 < points.Count; i++)
			{
				if (!ClipSegment(points[i], points[i + 1], out var start, out var end, out var cutAtStart, out var cutAtEnd))
				{
					Flush(ref current, parts);
					continue;
				}
				if (current == null || cutAtStart)
				{
					Flush(ref current, parts);
					current = [Round(start.X, start.Y)];
				}
				Append(current, Round(end.X, end.Y));
				if (cutAtEnd)
					Flush(ref current, parts);
			}
			Flush(ref current, parts);
		}

		private static void Flush(ref List<(int X, int Y)>? line, List<IReadOnlyList<(int X, int Y)>> parts)
		{
			if (line is { Count: >= 2 })
				parts.Add(line);
			line = null;
		}

		private static bool ClipSegment((double X, double Y) a, (double X, double Y) b,
			out (double X, double Y) start, out (double X, double Y) end, out bool cutAtStart, out bool cutAtEnd)
		{
			double t0 = 0, t1 = 1;
			var dx = b.X - a.X;
			var dy = b.Y - a.Y;
			start = end = default;
			cutAtStart = cutAtEnd = false;
			if (!Narrow(-dx, a.X - Low, ref t0, ref t1) || !Narrow(dx, High - a.X, ref t0, ref t1)
				|| !Narrow(-dy, a.Y - Low, ref t0, ref t1) || !Narrow(dy, High - a.Y, ref t0, ref t1))
				return false;
			start = (a.X + t0 * dx, a.Y + t0 * dy);
			end = (a.X + t1 * dx, a.Y + t1 * dy);
			cutAtStart = t0 > 0;
			cutAtEnd = t1 < 1;
			return true;
		}

		// One edge of the box: keeps the part of the segment (t0..t1) on the inside of p * t <= q.
		private static bool Narrow(double p, double q, ref double t0, ref double t1)
		{
			if (p == 0)
				return q >= 0;
			var t = q / p;
			if (p < 0)
			{
				if (t > t1)
					return false;
				if (t > t0)
					t0 = t;
			}
			else
			{
				if (t < t0)
					return false;
				if (t < t1)
					t1 = t;
			}
			return true;
		}

		// Rings are clipped one box edge at a time (Sutherland-Hodgman), rounded, and given the winding a vector tile
		// needs: outer rings positive area, holes negative. A hole whose outer ring vanished goes with it.
		private static void AddPolygons(GeoJsonShape shape, TileCoord tile, double scale, List<IReadOnlyList<(int X, int Y)>> parts)
		{
			var outerKept = false;
			for (var i = 0; i < shape.Parts.Length; i++)
			{
				var isOuter = shape.IsOuterRing![i];
				if (!isOuter && !outerKept)
					continue;
				var ring = ToTile(shape.Parts[i], tile, scale);
				ring = ClipRing(ring, p => p.X >= Low, (a, b) => Cross(a, b, Low, vertical: true));
				ring = ClipRing(ring, p => p.X <= High, (a, b) => Cross(a, b, High, vertical: true));
				ring = ClipRing(ring, p => p.Y >= Low, (a, b) => Cross(a, b, Low, vertical: false));
				ring = ClipRing(ring, p => p.Y <= High, (a, b) => Cross(a, b, High, vertical: false));

				var rounded = new List<(int X, int Y)>(ring.Count);
				foreach (var (x, y) in ring)
					Append(rounded, Round(x, y));
				if (rounded.Count > 1 && rounded[0] == rounded[^1])
					rounded.RemoveAt(rounded.Count - 1);

				var area = rounded.Count >= 3 ? TwiceSignedArea(rounded) : 0;
				if (area == 0)
				{
					if (isOuter)
						outerKept = false;
					continue;
				}
				if ((area > 0) != isOuter)
					rounded.Reverse();
				parts.Add(rounded);
				if (isOuter)
					outerKept = true;
			}
		}

		private static List<(double X, double Y)> ClipRing(List<(double X, double Y)> ring,
			Func<(double X, double Y), bool> inside, Func<(double X, double Y), (double X, double Y), (double X, double Y)> cross)
		{
			var result = new List<(double X, double Y)>(ring.Count + 4);
			for (var i = 0; i < ring.Count; i++)
			{
				var current = ring[i];
				var previous = ring[i == 0 ? ring.Count - 1 : i - 1];
				var currentIn = inside(current);
				var previousIn = inside(previous);
				if (currentIn)
				{
					if (!previousIn)
						result.Add(cross(previous, current));
					result.Add(current);
				}
				else if (previousIn)
				{
					result.Add(cross(previous, current));
				}
			}
			return result;
		}

		// Where segment a-b crosses the line x = at (vertical) or y = at.
		private static (double X, double Y) Cross((double X, double Y) a, (double X, double Y) b, double at, bool vertical)
		{
			if (vertical)
			{
				var t = (at - a.X) / (b.X - a.X);
				return (at, a.Y + t * (b.Y - a.Y));
			}
			else
			{
				var t = (at - a.Y) / (b.Y - a.Y);
				return (a.X + t * (b.X - a.X), at);
			}
		}

		// The same sum MvtGeometryBuffer.TwiceSignedArea makes, so the winding matches what the tile reader expects.
		private static long TwiceSignedArea(List<(int X, int Y)> ring)
		{
			long sum = 0;
			for (var i = 0; i < ring.Count; i++)
			{
				var a = ring[i];
				var b = ring[i + 1 == ring.Count ? 0 : i + 1];
				sum += (long)a.X * b.Y - (long)b.X * a.Y;
			}
			return sum;
		}

		private static (int X, int Y) Round(double x, double y) =>
			((int)Math.Round(x, MidpointRounding.AwayFromZero), (int)Math.Round(y, MidpointRounding.AwayFromZero));

		// Skips a point that rounds onto the one before it.
		private static void Append(List<(int X, int Y)> points, (int X, int Y) point)
		{
			if (points.Count == 0 || points[^1] != point)
				points.Add(point);
		}
	}
}
