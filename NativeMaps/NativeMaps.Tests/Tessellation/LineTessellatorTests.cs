using System.Numerics;
using NativeMaps.Core.Tessellation;

namespace NativeMaps.Tests.Tessellation
{
	public class LineTessellatorTests
	{
		private readonly LineTessellator _tessellator = new();
		private readonly List<LineVertex> _vertices = new();
		private readonly List<uint> _indices = new();

		private void Tessellate(bool closed, params (float X, float Y)[] points) =>
			_tessellator.Tessellate(points.Select(p => new Vector2(p.X, p.Y)).ToArray(), closed, _vertices, _indices);

		private static void AssertVector(Vector2 expected, Vector2 actual)
		{
			Assert.Equal(expected.X, actual.X, 5);
			Assert.Equal(expected.Y, actual.Y, 5);
		}

		[Fact]
		public void AStraightSegmentIsOneQuad()
		{
			Tessellate(false, (0, 0), (10, 0));

			Assert.Equal(4, _vertices.Count);
			Assert.Equal(6, _indices.Count);
			// Both sides pushed straight out, one unit each way.
			AssertVector(new Vector2(0, 1), _vertices[0].Extrusion);
			AssertVector(new Vector2(0, -1), _vertices[1].Extrusion);
			Assert.Equal(new Vector2(0, 0), _vertices[0].Position);
			Assert.Equal(new Vector2(10, 0), _vertices[2].Position);
		}

		[Fact]
		public void EveryVertexKnowsHowFarAlongTheLineItIs_ForDashes()
		{
			Tessellate(false, (0, 0), (10, 0), (10, 5));

			// Start, the corner's miter pair, the end: 0, 10, 15 along.
			Assert.Equal(new[] { 0f, 0f, 10f, 10f, 15f, 15f }, _vertices.Select(v => v.Distance));
		}

		[Fact]
		public void ARightAngleGetsAMiterRootTwoLong()
		{
			Tessellate(false, (0, 0), (10, 0), (10, 10));

			Assert.Equal(6, _vertices.Count);
			Assert.Equal(12, _indices.Count);
			var corner = _vertices[2].Extrusion;
			Assert.Equal(MathF.Sqrt(2), corner.Length(), 4);
		}

		[Fact]
		public void ASharpCornerIsBevelled()
		{
			// Turning back by about 170 degrees: a miter would be about 11 widths long.
			Tessellate(false, (0, 0), (100, 0), (0, 18));

			// Start pair, end pair, start pair, centre, last pair = 9 vertices; two quads and one bevel triangle.
			Assert.Equal(9, _vertices.Count);
			Assert.Equal(15, _indices.Count);
			Assert.All(_vertices, v => Assert.True(v.Extrusion.Length() <= LineTessellator.MiterLimit + 1e-4));
		}

		[Fact]
		public void TheBevelTriangleSitsOnTheOutsideOfTheTurn()
		{
			Tessellate(false, (0, 0), (100, 0), (0, 18));

			var bevel = _indices.Skip(6).Take(3).Select(i => _vertices[(int)i]).ToArray();
			// The line runs east then doubles back west-south-west (y down): the outside of that turn is the -y side.
			Assert.Equal(Vector2.Zero, bevel[0].Extrusion);
			Assert.True(bevel[1].Extrusion.Y < 0 || bevel[2].Extrusion.Y < 0);
		}

		[Fact]
		public void RepeatedPointsAreDropped()
		{
			Tessellate(false, (0, 0), (0, 0), (10, 0), (10, 0));

			Assert.Equal(4, _vertices.Count);
		}

		[Fact]
		public void TooFewPointsDrawNothing()
		{
			Tessellate(false, (5, 5));
			Tessellate(false, (5, 5), (5, 5));

			Assert.Empty(_vertices);
			Assert.Empty(_indices);
		}

		[Fact]
		public void AClosedRingReturnsToItsStart()
		{
			Tessellate(true, (0, 0), (10, 0), (10, 10), (0, 10));

			// Four sides: back to (0, 0) at the end.
			Assert.Equal(new Vector2(0, 0), _vertices[^1].Position);
			Assert.Equal(4 * 6, _indices.Count);
		}

		[Fact]
		public void IndexesFollowOnFromExistingVertices()
		{
			Tessellate(false, (0, 0), (10, 0));
			Tessellate(false, (0, 5), (10, 5));

			Assert.All(_indices.Skip(6), i => Assert.InRange(i, 4u, 7u));
		}
	}
}
