using NativeMaps.Core.Mvt;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Mvt
{
	/// <summary>The command arrays are the worked examples in section 4.3.5 of the vector tile spec 2.1.</summary>
	public class MvtGeometryDecoderTests
	{
		private readonly MvtGeometryBuffer _buffer = new();

		private void Decode(MvtGeometryType type, params uint[] commands)
		{
			var bytes = new ProtobufWriter();
			foreach (var command in commands)
				bytes.Varint(command);
			MvtGeometryDecoder.Decode(bytes.ToArray(), type, _buffer);
		}

		private static MvtPoint[] Points(params (int X, int Y)[] points) => points.Select(p => new MvtPoint(p.X, p.Y)).ToArray();

		[Fact]
		public void Point()
		{
			Decode(MvtGeometryType.Point, 9, 50, 34);

			Assert.Equal(MvtGeometryType.Point, _buffer.GeometryType);
			Assert.Equal(1, _buffer.PartCount);
			Assert.Equal(Points((25, 17)), _buffer.GetPart(0).ToArray());
		}

		[Fact]
		public void MultiPoint_IsOnePart()
		{
			Decode(MvtGeometryType.Point, 17, 10, 14, 3, 9);

			Assert.Equal(1, _buffer.PartCount);
			Assert.Equal(Points((5, 7), (3, 2)), _buffer.GetPart(0).ToArray());
		}

		[Fact]
		public void LineString()
		{
			Decode(MvtGeometryType.LineString, 9, 4, 4, 18, 0, 16, 16, 0);

			Assert.Equal(1, _buffer.PartCount);
			Assert.Equal(Points((2, 2), (2, 10), (10, 10)), _buffer.GetPart(0).ToArray());
		}

		[Fact]
		public void MultiLineString_CarriesThePenAcrossParts()
		{
			Decode(MvtGeometryType.LineString, 9, 4, 4, 18, 0, 16, 16, 0, 9, 17, 17, 10, 4, 8);

			Assert.Equal(2, _buffer.PartCount);
			Assert.Equal(Points((2, 2), (2, 10), (10, 10)), _buffer.GetPart(0).ToArray());
			Assert.Equal(Points((1, 1), (3, 5)), _buffer.GetPart(1).ToArray());
			Assert.Equal(5, _buffer.PointCount);
		}

		[Fact]
		public void Polygon_IsAnOuterRing()
		{
			Decode(MvtGeometryType.Polygon, 9, 6, 12, 18, 10, 12, 24, 44, 15);

			Assert.Equal(1, _buffer.PartCount);
			Assert.Equal(Points((3, 6), (8, 12), (20, 34)), _buffer.GetPart(0).ToArray());
			Assert.True(MvtGeometryBuffer.TwiceSignedArea(_buffer.GetPart(0)) > 0);
		}

		[Fact]
		public void MultiPolygon_RingSignsTellOuterRingsFromHoles()
		{
			Decode(MvtGeometryType.Polygon,
				9, 0, 0, 26, 20, 0, 0, 20, 19, 0, 15,
				9, 22, 2, 26, 18, 0, 0, 18, 17, 0, 15,
				9, 4, 13, 26, 0, 8, 8, 0, 0, 7, 15);

			Assert.Equal(3, _buffer.PartCount);
			Assert.Equal(Points((0, 0), (10, 0), (10, 10), (0, 10)), _buffer.GetPart(0).ToArray());
			Assert.Equal(Points((11, 11), (20, 11), (20, 20), (11, 20)), _buffer.GetPart(1).ToArray());
			Assert.Equal(Points((13, 13), (13, 17), (17, 17), (17, 13)), _buffer.GetPart(2).ToArray());
			Assert.Equal(200, MvtGeometryBuffer.TwiceSignedArea(_buffer.GetPart(0)));
			Assert.Equal(162, MvtGeometryBuffer.TwiceSignedArea(_buffer.GetPart(1)));
			Assert.Equal(-32, MvtGeometryBuffer.TwiceSignedArea(_buffer.GetPart(2)));
		}

		[Fact]
		public void NegativeCoordinatesOutsideTheTileDecode()
		{
			Decode(MvtGeometryType.LineString, GeometryCommands.Line((-64, -10), (4160, 4100)));

			Assert.Equal(Points((-64, -10), (4160, 4100)), _buffer.GetPart(0).ToArray());
		}

		[Fact]
		public void ReusingTheBufferReplacesTheOldGeometry()
		{
			Decode(MvtGeometryType.LineString, 9, 4, 4, 18, 0, 16, 16, 0, 9, 17, 17, 10, 4, 8);
			Decode(MvtGeometryType.Point, 9, 50, 34);

			Assert.Equal(1, _buffer.PartCount);
			Assert.Equal(Points((25, 17)), _buffer.Points.ToArray());
		}

		[Fact]
		public void GrowsPastItsStartingSize()
		{
			var ring = Enumerable.Range(0, 1000).Select(i => (i, i % 2 == 0 ? 0 : 10)).ToArray();
			Decode(MvtGeometryType.LineString, GeometryCommands.Line(ring));

			Assert.Equal(1000, _buffer.PointCount);
			Assert.Equal(new MvtPoint(999, 10), _buffer.Points[^1]);
		}

		[Fact]
		public void EmptyGeometryHasNoParts()
		{
			Decode(MvtGeometryType.Polygon);

			Assert.Equal(0, _buffer.PartCount);
			Assert.Throws<ArgumentOutOfRangeException>(() => _buffer.GetPart(0).Length);
		}

		[Theory]
		[InlineData(MvtGeometryType.LineString, new uint[] { 18, 0, 16 })]             // LineTo before MoveTo
		[InlineData(MvtGeometryType.Polygon, new uint[] { 15 })]                       // ClosePath before MoveTo
		[InlineData(MvtGeometryType.LineString, new uint[] { 9, 4, 4, 19, 0, 16 })]    // command 3 does not exist
		[InlineData(MvtGeometryType.LineString, new uint[] { 9, 4, 4, 26, 0, 16 })]    // LineTo of 3 with 1 point given
		[InlineData(MvtGeometryType.LineString, new uint[] { 17, 4, 4, 2, 2 })]        // a line MoveTo of 2
		[InlineData(MvtGeometryType.Polygon, new uint[] { 9, 4, 4, 18, 0, 16, 23 })]   // ClosePath of 2
		[InlineData(MvtGeometryType.Point, new uint[] { 9, 4, 4, 10, 2, 2 })]          // a point with a LineTo
		[InlineData(MvtGeometryType.LineString, new uint[] { 9, 4, 4, 18, 0, 16, 15 })] // a line with a ClosePath
		[InlineData(MvtGeometryType.Point, new uint[] { 1 })]                          // MoveTo of 0
		public void RejectsMalformedCommands(MvtGeometryType type, uint[] commands)
		{
			Assert.Throws<InvalidDataException>(() => Decode(type, commands));
		}
	}
}
