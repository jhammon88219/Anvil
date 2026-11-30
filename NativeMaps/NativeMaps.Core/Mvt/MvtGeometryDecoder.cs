using System;
using System.IO;

namespace NativeMaps.Core.Mvt
{
	/// <summary>
	/// Turns a feature's packed geometry commands into points.
	/// </summary>
	/// <remarks>
	/// Geometry is a list of commands for an imaginary pen that starts at (0, 0) for each feature. Each command integer
	/// holds an id in its low 3 bits and a repeat count above them. MoveTo (1) lifts the pen and starts a new line or
	/// ring; LineTo (2) draws to each next point; ClosePath (7) joins a ring back to its start and takes no points.
	/// Each point is stored as a move from the previous one (dx, dy), zigzag-encoded so small negative moves stay short.
	/// </remarks>
	internal static class MvtGeometryDecoder
	{
		private const uint MoveTo = 1;
		private const uint LineTo = 2;
		private const uint ClosePath = 7;

		public static void Decode(ReadOnlySpan<byte> geometry, MvtGeometryType geometryType, MvtGeometryBuffer into)
		{
			into.Reset(geometryType);
			var reader = new ProtobufReader(geometry);
			int x = 0, y = 0;
			var penDown = false;

			while (!reader.IsAtEnd)
			{
				var command = reader.ReadUInt32();
				var id = command & 0x7;
				var count = command >> 3;
				switch (id)
				{
					case MoveTo:
						if (count == 0)
							throw Invalid("A MoveTo command has a count of 0.");
						if (geometryType != MvtGeometryType.Point && count != 1)
							throw Invalid("A line or polygon MoveTo must move to exactly one point.");
						// Points share one part; every MoveTo of a line or polygon starts a new one.
						if (geometryType != MvtGeometryType.Point || !penDown)
							into.BeginPart();
						penDown = true;
						ReadPoints(ref reader, count, ref x, ref y, into);
						break;

					case LineTo:
						if (geometryType == MvtGeometryType.Point)
							throw Invalid("A point feature has a LineTo command.");
						if (!penDown)
							throw Invalid("A LineTo command comes before any MoveTo.");
						if (count == 0)
							throw Invalid("A LineTo command has a count of 0.");
						ReadPoints(ref reader, count, ref x, ref y, into);
						break;

					case ClosePath:
						if (geometryType is MvtGeometryType.Point or MvtGeometryType.LineString)
							throw Invalid("A point or line feature has a ClosePath command.");
						if (!penDown)
							throw Invalid("A ClosePath command comes before any MoveTo.");
						if (count != 1)
							throw Invalid("A ClosePath command must have a count of 1.");
						break;

					default:
						throw Invalid($"Unknown geometry command {id}.");
				}
			}
		}

		private static void ReadPoints(ref ProtobufReader reader, uint count, ref int x, ref int y, MvtGeometryBuffer into)
		{
			for (var i = 0u; i < count; i++)
			{
				x += ReadZigZag(ref reader);
				y += ReadZigZag(ref reader);
				into.Add(new MvtPoint(x, y));
			}
		}

		private static int ReadZigZag(ref ProtobufReader reader)
		{
			if (reader.IsAtEnd)
				throw Invalid("A geometry command has fewer coordinates than its count says.");
			var value = reader.ReadUInt32();
			return (int)(value >> 1) ^ -(int)(value & 1);
		}

		private static InvalidDataException Invalid(string message) => new($"Invalid vector tile geometry: {message}");
	}
}
