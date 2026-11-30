using System;

namespace NativeMaps.Core.Tiles
{
	/// <summary>
	/// One tile of the Web Mercator tile pyramid, in XYZ order: zoom <see cref="Z"/> is a grid of 2^Z by 2^Z tiles,
	/// <see cref="X"/> grows east from the antimeridian and <see cref="Y"/> grows south from the top edge (row 0 is the
	/// northernmost). This is the addressing PMTiles, MVT and slippy-map URLs all use.
	/// </summary>
	public readonly record struct TileCoord
	{
		/// <summary>The deepest zoom this type holds. Columns and rows at zoom 31 still fit an <see cref="int"/>.</summary>
		public const int MaxZoom = 31;

		public TileCoord(int z, int x, int y)
		{
			if (z < 0 || z > MaxZoom)
				throw new ArgumentOutOfRangeException(nameof(z), z, $"Zoom must be between 0 and {MaxZoom}.");
			var tilesPerSide = 1L << z;
			if (x < 0 || x >= tilesPerSide)
				throw new ArgumentOutOfRangeException(nameof(x), x, $"Column must be between 0 and {tilesPerSide - 1} at zoom {z}.");
			if (y < 0 || y >= tilesPerSide)
				throw new ArgumentOutOfRangeException(nameof(y), y, $"Row must be between 0 and {tilesPerSide - 1} at zoom {z}.");
			Z = z;
			X = x;
			Y = y;
		}

		public int Z { get; }

		public int X { get; }

		public int Y { get; }

		/// <summary>How many tiles span the world at this zoom, in each direction.</summary>
		public long TilesPerSide => 1L << Z;

		public override string ToString() => $"{Z}/{X}/{Y}";
	}
}
