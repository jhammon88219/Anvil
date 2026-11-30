using System;

namespace NativeMaps.Core.Mvt
{
	/// <summary>A point in tile geometry units: 0 to the layer's extent across the tile, y growing downward.</summary>
	public readonly record struct MvtPoint(int X, int Y);

	/// <summary>
	/// A reusable home for decoded feature geometry: one flat list of points, split into parts.
	/// </summary>
	/// <remarks>
	/// A part is one line of a (multi)line, or one ring of a polygon. All points of a (multi)point feature form a
	/// single part. Polygon rings are not repeated at the end: the last point joins back to the first. Decoding many
	/// features into the same buffer reuses its arrays, so after the first few features there are no allocations.
	/// </remarks>
	public sealed class MvtGeometryBuffer
	{
		private MvtPoint[] _points = new MvtPoint[256];
		private int[] _partStarts = new int[16];

		public MvtGeometryType GeometryType { get; private set; }

		public int PointCount { get; private set; }

		public int PartCount { get; private set; }

		/// <summary>Every point of every part, in order.</summary>
		public ReadOnlySpan<MvtPoint> Points => _points.AsSpan(0, PointCount);

		public ReadOnlySpan<MvtPoint> GetPart(int index)
		{
			if ((uint)index >= (uint)PartCount)
				throw new ArgumentOutOfRangeException(nameof(index), index, $"The geometry has {PartCount} parts.");
			var start = _partStarts[index];
			var end = index + 1 < PartCount ? _partStarts[index + 1] : PointCount;
			return _points.AsSpan(start, end - start);
		}

		public void Clear() => Reset(MvtGeometryType.Unknown);

		/// <summary>
		/// Twice the signed area of a closed ring, by the shoelace formula. In tile coordinates (y down) a positive
		/// value is clockwise on screen. The vector tile spec makes outer rings positive and holes negative, so the
		/// sign says which is which; a positive ring starts a new polygon.
		/// </summary>
		public static long TwiceSignedArea(ReadOnlySpan<MvtPoint> ring)
		{
			long sum = 0;
			for (var i = 0; i < ring.Length; i++)
			{
				var a = ring[i];
				var b = ring[i + 1 == ring.Length ? 0 : i + 1];
				sum += (long)a.X * b.Y - (long)b.X * a.Y;
			}
			return sum;
		}

		internal void Reset(MvtGeometryType geometryType)
		{
			GeometryType = geometryType;
			PointCount = 0;
			PartCount = 0;
		}

		internal void BeginPart()
		{
			if (PartCount == _partStarts.Length)
				Array.Resize(ref _partStarts, _partStarts.Length * 2);
			_partStarts[PartCount++] = PointCount;
		}

		internal void Add(MvtPoint point)
		{
			if (PointCount == _points.Length)
				Array.Resize(ref _points, _points.Length * 2);
			_points[PointCount++] = point;
		}
	}
}
