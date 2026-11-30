using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.Pmtiles
{
	public class PmtilesTileIdTests
	{
		// Reference values from the PMTiles spec's own implementations (go-pmtiles and the JavaScript pmtiles tests).
		[Theory]
		[InlineData(0, 0, 0, 0UL)]
		[InlineData(1, 0, 0, 1UL)]
		[InlineData(1, 0, 1, 2UL)]
		[InlineData(1, 1, 1, 3UL)]
		[InlineData(1, 1, 0, 4UL)]
		[InlineData(2, 0, 0, 5UL)]
		[InlineData(12, 3423, 1763, 19078479UL)]
		public void MatchesTheReferenceIds(int z, int x, int y, ulong expected)
		{
			Assert.Equal(expected, PmtilesTileId.FromZxy(z, x, y));
			Assert.Equal(new TileCoord(z, x, y), PmtilesTileId.ToTile(expected));
		}

		[Theory]
		[InlineData(0, 0UL)]
		[InlineData(1, 1UL)]
		[InlineData(2, 5UL)]
		[InlineData(3, 21UL)]
		[InlineData(4, 85UL)]
		public void EachZoomStartsAfterAllShallowerZooms(int z, ulong expected)
		{
			Assert.Equal(expected, PmtilesTileId.ZoomBase(z));
		}

		[Fact]
		public void EveryTileOfZooms0To7RoundTrips_AndFillsItsZoomsIdBlockExactly()
		{
			for (var z = 0; z <= 7; z++)
			{
				var side = 1 << z;
				var seen = new HashSet<ulong>();
				for (var x = 0; x < side; x++)
				{
					for (var y = 0; y < side; y++)
					{
						var tile = new TileCoord(z, x, y);
						var id = PmtilesTileId.FromTile(tile);
						Assert.Equal(tile, PmtilesTileId.ToTile(id));
						Assert.True(seen.Add(id));
					}
				}
				Assert.Equal(PmtilesTileId.ZoomBase(z), seen.Min());
				Assert.Equal(PmtilesTileId.ZoomBase(z) + (ulong)side * (ulong)side - 1, seen.Max());
			}
		}

		[Fact]
		public void NeighbouringIdsAreNeighbouringTiles()
		{
			// The point of the Hilbert curve: each step along it moves exactly one tile, never a jump.
			const int z = 6;
			var first = PmtilesTileId.ZoomBase(z);
			for (var id = first; id < first + 4095; id++)
			{
				var a = PmtilesTileId.ToTile(id);
				var b = PmtilesTileId.ToTile(id + 1);
				Assert.Equal(1, Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y));
			}
		}

		[Theory]
		[InlineData(31, 0, 0)]
		[InlineData(31, int.MaxValue, int.MaxValue)]
		[InlineData(31, int.MaxValue, 0)]
		[InlineData(26, 12345678, 54321)]
		public void DeepZoomsRoundTrip(int z, int x, int y)
		{
			var tile = new TileCoord(z, x, y);

			Assert.Equal(tile, PmtilesTileId.ToTile(PmtilesTileId.FromTile(tile)));
		}

		[Fact]
		public void RejectsIdsBeyondTheDeepestZoom()
		{
			var lastId = PmtilesTileId.ZoomBase(31) + (1UL << 62) - 1;

			Assert.Equal(31, PmtilesTileId.ToTile(lastId).Z);
			Assert.Throws<ArgumentOutOfRangeException>(() => PmtilesTileId.ToTile(lastId + 1));
		}
	}
}
