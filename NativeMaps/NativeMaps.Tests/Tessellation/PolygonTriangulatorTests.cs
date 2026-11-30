using System.Numerics;
using NativeMaps.Core.Tessellation;

namespace NativeMaps.Tests.Tessellation
{
	public class PolygonTriangulatorTests
	{
		private static Vector2[] Ring(params (float X, float Y)[] points) => points.Select(p => new Vector2(p.X, p.Y)).ToArray();

		// Twice the area of a ring, unsigned.
		private static double RingArea(ReadOnlySpan<Vector2> ring)
		{
			double sum = 0;
			for (var i = 0; i < ring.Length; i++)
			{
				var a = ring[i];
				var b = ring[(i + 1) % ring.Length];
				sum += (double)a.X * b.Y - (double)b.X * a.Y;
			}
			return Math.Abs(sum);
		}

		private static double TrianglesArea(Vector2[] points, List<uint> indices)
		{
			double sum = 0;
			for (var i = 0; i < indices.Count; i += 3)
				sum += RingArea([points[indices[i]], points[indices[i + 1]], points[indices[i + 2]]]);
			return sum;
		}

		// The triangles must cover exactly the polygon: outer area minus holes.
		private static List<uint> AssertCovers(Vector2[] points, int[] holeStarts)
		{
			var indices = new List<uint>();
			PolygonTriangulator.Triangulate(points, holeStarts, indices);

			Assert.Equal(0, indices.Count % 3);
			Assert.All(indices, i => Assert.InRange(i, 0u, (uint)points.Length - 1));

			var starts = new[] { 0 }.Concat(holeStarts).Append(points.Length).ToArray();
			var expected = RingArea(points.AsSpan(starts[0], starts[1]));
			for (var h = 1; h < starts.Length - 1; h++)
				expected -= RingArea(points.AsSpan(starts[h], starts[h + 1] - starts[h]));
			Assert.Equal(expected, TrianglesArea(points, indices), 3);
			return indices;
		}

		[Fact]
		public void ASquareIsTwoTriangles()
		{
			var indices = AssertCovers(Ring((0, 0), (10, 0), (10, 10), (0, 10)), []);

			Assert.Equal(6, indices.Count);
		}

		[Fact]
		public void EitherWindingWorks()
		{
			AssertCovers(Ring((0, 10), (10, 10), (10, 0), (0, 0)), []);
		}

		[Fact]
		public void AConcaveShape()
		{
			// An L shape: n points give n - 2 triangles.
			var indices = AssertCovers(Ring((0, 0), (30, 0), (30, 10), (10, 10), (10, 30), (0, 30)), []);

			Assert.Equal(4 * 3, indices.Count);
		}

		[Fact]
		public void ASquareWithAHole()
		{
			var points = Ring((0, 0), (100, 0), (100, 100), (0, 100), (20, 20), (20, 80), (80, 80), (80, 20));

			var indices = AssertCovers(points, [4]);

			// A hole adds two triangles: 8 points + 2 * 1 hole - 2 = 8 triangles.
			Assert.Equal(8 * 3, indices.Count);
		}

		[Fact]
		public void SeveralHoles()
		{
			var points = Ring(
				(0, 0), (100, 0), (100, 100), (0, 100),
				(10, 10), (10, 30), (30, 30), (30, 10),
				(60, 60), (60, 90), (90, 90), (90, 60),
				(60, 10), (90, 10), (75, 40));

			AssertCovers(points, [4, 8, 12]);
		}

		[Fact]
		public void CollinearAndRepeatedPointsAreHandled()
		{
			AssertCovers(Ring((0, 0), (5, 0), (5, 0), (10, 0), (10, 5), (10, 10), (0, 10), (0, 5)), []);
		}

		[Fact]
		public void ABigRingUsesTheZOrderIndex()
		{
			// A 400-point star: concave all round, and past the 80-point threshold that switches on hashing.
			var points = Enumerable.Range(0, 400).Select(i =>
			{
				var angle = i * Math.PI * 2 / 400;
				var radius = i % 2 == 0 ? 1000 : 700;
				return new Vector2((float)Math.Round(Math.Cos(angle) * radius), (float)Math.Round(Math.Sin(angle) * radius));
			}).ToArray();

			var indices = AssertCovers(points, []);

			Assert.Equal(398 * 3, indices.Count);
		}

		[Fact]
		public void ANotchCutIntoOneSide()
		{
			// A V-shaped notch reaching halfway in from the left edge: the triangles must not cover the notch.
			AssertCovers(Ring((0, 0), (40, 0), (40, 40), (0, 40), (0, 30), (20, 20), (0, 10)), []);
		}

		[Fact]
		public void AHoleWhoseCornerTouchesTheOuterRing()
		{
			// Map data does this often: a lake touching the edge of the land polygon it sits in.
			var points = Ring((0, 0), (100, 0), (100, 100), (0, 100), (0, 50), (30, 30), (30, 70));

			var indices = new List<uint>();
			PolygonTriangulator.Triangulate(points, [4], indices);

			Assert.NotEmpty(indices);
			Assert.Equal(100 * 100 * 2 - 30 * 40, TrianglesArea(points, indices), 3);
		}

		[Fact]
		public void DegenerateInputGivesNoTriangles()
		{
			var indices = new List<uint>();
			PolygonTriangulator.Triangulate(Ring((0, 0), (10, 10)), [], indices);
			PolygonTriangulator.Triangulate(Ring((0, 0), (5, 0), (10, 0)), [], indices);
			PolygonTriangulator.Triangulate([], [], indices);

			Assert.Empty(indices);
		}

		[Fact]
		public void IndexBaseOffsetsEveryIndex()
		{
			var indices = new List<uint>();
			PolygonTriangulator.Triangulate(Ring((0, 0), (10, 0), (10, 10), (0, 10)), [], indices, 100);

			Assert.All(indices, i => Assert.InRange(i, 100u, 103u));
		}
	}
}
