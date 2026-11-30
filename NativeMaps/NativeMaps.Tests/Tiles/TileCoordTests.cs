using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.Tiles
{
	public class TileCoordTests
	{
		[Fact]
		public void HoldsItsParts_AndPrintsAsZxy()
		{
			var tile = new TileCoord(12, 3423, 1763);

			Assert.Equal(12, tile.Z);
			Assert.Equal(3423, tile.X);
			Assert.Equal(1763, tile.Y);
			Assert.Equal(4096, tile.TilesPerSide);
			Assert.Equal("12/3423/1763", tile.ToString());
		}

		[Fact]
		public void EqualTilesAreEqual()
		{
			Assert.Equal(new TileCoord(3, 1, 2), new TileCoord(3, 1, 2));
			Assert.NotEqual(new TileCoord(3, 1, 2), new TileCoord(3, 2, 1));
		}

		[Fact]
		public void AcceptsTheLastTileOfTheDeepestZoom()
		{
			var tile = new TileCoord(31, int.MaxValue, int.MaxValue);

			Assert.Equal(1L << 31, tile.TilesPerSide);
		}

		[Theory]
		[InlineData(-1, 0, 0)]
		[InlineData(32, 0, 0)]
		[InlineData(0, 1, 0)]
		[InlineData(0, 0, 1)]
		[InlineData(2, 4, 0)]
		[InlineData(2, 0, -1)]
		public void RejectsTilesOffTheGrid(int z, int x, int y)
		{
			Assert.Throws<ArgumentOutOfRangeException>(() => new TileCoord(z, x, y));
		}
	}
}
