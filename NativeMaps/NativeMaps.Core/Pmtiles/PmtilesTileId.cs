using System;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Pmtiles
{
	/// <summary>
	/// Converts between <see cref="TileCoord"/> and the single number PMTiles v3 uses to index a tile.
	/// </summary>
	/// <remarks>
	/// Every zoom gets its own block of ids: zoom 0 is id 0, zoom 1 is ids 1 to 4, zoom 2 is ids 5 to 20, and so on
	/// (zoom z starts at 4^0 + ... + 4^(z-1)). Inside a zoom, tiles are numbered along a Hilbert curve, a path that
	/// visits every tile of the grid without jumping. Tiles that are near each other on the map therefore get nearby
	/// ids, so a map view's tiles sit close together in the file and in the directories. The curve code is the
	/// standard xy-to-distance conversion (Wikipedia, "Hilbert curve"), which is what the PMTiles spec specifies.
	/// </remarks>
	public static class PmtilesTileId
	{
		/// <summary>The deepest zoom an id can address; matches <see cref="TileCoord.MaxZoom"/>.</summary>
		public const int MaxZoom = TileCoord.MaxZoom;

		/// <summary>The first id of zoom <paramref name="z"/>: (4^z - 1) / 3.</summary>
		public static ulong ZoomBase(int z)
		{
			if (z < 0 || z > MaxZoom)
				throw new ArgumentOutOfRangeException(nameof(z), z, $"Zoom must be between 0 and {MaxZoom}.");
			return ZoomBaseUnchecked(z);
		}

		/// <summary>The PMTiles id of <paramref name="tile"/>.</summary>
		public static ulong FromTile(TileCoord tile)
		{
			var side = 1UL << tile.Z;
			var x = (ulong)tile.X;
			var y = (ulong)tile.Y;
			ulong distance = 0;
			for (var s = side >> 1; s > 0; s >>= 1)
			{
				var rx = (x & s) != 0 ? 1UL : 0UL;
				var ry = (y & s) != 0 ? 1UL : 0UL;
				distance += s * s * ((3 * rx) ^ ry);
				Rotate(side, ref x, ref y, rx, ry);
			}
			return ZoomBaseUnchecked(tile.Z) + distance;
		}

		/// <summary>The PMTiles id of tile (<paramref name="z"/>, <paramref name="x"/>, <paramref name="y"/>).</summary>
		public static ulong FromZxy(int z, int x, int y) => FromTile(new TileCoord(z, x, y));

		/// <summary>The tile a PMTiles id stands for.</summary>
		public static TileCoord ToTile(ulong id)
		{
			if (id >= ZoomBaseUnchecked(MaxZoom + 1))
				throw new ArgumentOutOfRangeException(nameof(id), id, $"Tile id is beyond zoom {MaxZoom}.");

			var z = 0;
			while (id >= ZoomBaseUnchecked(z + 1))
				z++;

			var side = 1UL << z;
			var t = id - ZoomBaseUnchecked(z);
			ulong x = 0, y = 0;
			for (ulong s = 1; s < side; s <<= 1)
			{
				var rx = 1 & (t / 2);
				var ry = 1 & (t ^ rx);
				Rotate(s, ref x, ref y, rx, ry);
				x += s * rx;
				y += s * ry;
				t /= 4;
			}
			return new TileCoord(z, (int)x, (int)y);
		}

		// Zoom 32 is only ever asked for as the end of zoom 31; 4^32 overflows a ulong, but (4^32 - 1) / 3 does not.
		private static ulong ZoomBaseUnchecked(int z) => z == 32 ? ulong.MaxValue / 3 : ((1UL << (2 * z)) - 1) / 3;

		// Turns a quadrant so the curve inside it lines up with the curve's overall direction.
		private static void Rotate(ulong n, ref ulong x, ref ulong y, ulong rx, ulong ry)
		{
			if (ry != 0)
				return;
			if (rx == 1)
			{
				x = n - 1 - x;
				y = n - 1 - y;
			}
			(x, y) = (y, x);
		}
	}
}
