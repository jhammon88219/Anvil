using System.Text;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Pmtiles.RangeSources;
using NativeMaps.Core.Tiles;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Pmtiles
{
	public class PmtilesArchiveTests
	{
		private static byte[] Content(string text) => Encoding.UTF8.GetBytes(text);

		private static Task<PmtilesArchive> Open(byte[] archive) => PmtilesArchive.OpenAsync(new MemoryRangeSource(archive));

		[Theory]
		[InlineData(PmtilesCompression.Gzip, PmtilesCompression.Gzip)]
		[InlineData(PmtilesCompression.None, PmtilesCompression.None)]
		[InlineData(PmtilesCompression.Brotli, PmtilesCompression.Brotli)]
		[InlineData(PmtilesCompression.Gzip, PmtilesCompression.None)]
		[InlineData(PmtilesCompression.Unknown, PmtilesCompression.Unknown)]
		public async Task ReturnsEachTileDecompressed(PmtilesCompression internalCompression, PmtilesCompression tileCompression)
		{
			var builder = new PmtilesArchiveBuilder { InternalCompression = internalCompression, TileCompression = tileCompression };
			builder.AddTile(0, 0, 0, Content("world")).AddTile(1, 1, 0, Content("north-east")).AddTile(4, 3, 5, Content("deeper"));
			using var archive = await Open(builder.Build());

			Assert.Equal("world", Encoding.UTF8.GetString((await archive.GetTileAsync(new TileCoord(0, 0, 0)))!));
			Assert.Equal("north-east", Encoding.UTF8.GetString((await archive.GetTileAsync(new TileCoord(1, 1, 0)))!));
			Assert.Equal("deeper", Encoding.UTF8.GetString((await archive.GetTileAsync(new TileCoord(4, 3, 5)))!));
		}

		[Fact]
		public async Task IsATileSourceWithTheHeadersZoomRange()
		{
			var builder = new PmtilesArchiveBuilder();
			builder.AddTile(2, 1, 1, Content("a")).AddTile(6, 10, 10, Content("b"));
			using var archive = await Open(builder.Build());
			NativeMaps.Core.Sources.ITileSource source = archive;

			Assert.Equal(2, source.MinZoom);
			Assert.Equal(6, source.MaxZoom);
			Assert.Equal(Content("b"), await source.GetTileAsync(new TileCoord(6, 10, 10)));
		}

		[Fact]
		public async Task ReturnsNullForTilesItDoesNotHave()
		{
			var builder = new PmtilesArchiveBuilder();
			builder.AddTile(1, 0, 0, Content("a")).AddTile(1, 1, 1, Content("b"));
			using var archive = await Open(builder.Build());

			Assert.Null(await archive.GetTileAsync(new TileCoord(0, 0, 0)));
			Assert.Null(await archive.GetTileAsync(new TileCoord(1, 0, 1)));
			Assert.Null(await archive.GetTileAsync(new TileCoord(2, 0, 0)));
			Assert.Null(await archive.GetTileAsync(new TileCoord(14, 100, 100)));
		}

		[Fact]
		public async Task ARunOfIdenticalTilesIsOneEntry_AndEveryTileInItReadsBack()
		{
			var ocean = Content("ocean");
			var builder = new PmtilesArchiveBuilder();
			var zoomBase = PmtilesTileId.ZoomBase(3);
			for (ulong i = 0; i < 10; i++)
				builder.AddTile(zoomBase + i, ocean);
			builder.AddTile(zoomBase + 10, Content("land"));
			using var archive = await Open(builder.Build());

			Assert.Equal(11UL, archive.Header.AddressedTilesCount);
			Assert.Equal(2UL, archive.Header.TileEntriesCount);
			for (ulong i = 0; i < 10; i++)
				Assert.Equal(ocean, await archive.GetTileAsync(zoomBase + i));
			Assert.Equal(Content("land"), await archive.GetTileAsync(zoomBase + 10));
		}

		[Fact]
		public async Task RepeatedContentElsewhereIsStoredOnce()
		{
			var builder = new PmtilesArchiveBuilder();
			builder.AddTile(2, 0, 0, Content("same")).AddTile(2, 3, 3, Content("other")).AddTile(2, 0, 3, Content("same"));
			using var archive = await Open(builder.Build());

			Assert.Equal(2UL, archive.Header.TileContentsCount);
			Assert.Equal(Content("same"), await archive.GetTileAsync(new TileCoord(2, 0, 0)));
			Assert.Equal(Content("same"), await archive.GetTileAsync(new TileCoord(2, 0, 3)));
		}

		[Fact]
		public async Task FollowsLeafDirectories()
		{
			var builder = new PmtilesArchiveBuilder { EntriesPerLeaf = 3 };
			var tiles = new List<TileCoord>();
			for (var x = 0; x < 8; x += 2)
			{
				for (var y = 0; y < 8; y += 3)
					tiles.Add(new TileCoord(3, x, y));
			}
			foreach (var tile in tiles)
				builder.AddTile(tile.Z, tile.X, tile.Y, Content(tile.ToString()));
			using var archive = await Open(builder.Build());

			Assert.True(archive.Header.LeafDirectoriesLength > 0);
			foreach (var tile in tiles)
				Assert.Equal(tile.ToString(), Encoding.UTF8.GetString((await archive.GetTileAsync(tile))!));
			Assert.Null(await archive.GetTileAsync(new TileCoord(3, 1, 1)));
			Assert.Null(await archive.GetTileAsync(new TileCoord(4, 15, 15)));

			// Second time round the leaves come from the cache; the answers must not change.
			foreach (var tile in tiles)
				Assert.Equal(tile.ToString(), Encoding.UTF8.GetString((await archive.GetTileAsync(tile))!));
		}

		[Fact]
		public async Task ReadsARootDirectoryBeyondTheFirstRead()
		{
			// 5000 uncompressed entries make a root directory larger than the 16 KiB read at open.
			var builder = new PmtilesArchiveBuilder { InternalCompression = PmtilesCompression.None, TileCompression = PmtilesCompression.None };
			var zoomBase = PmtilesTileId.ZoomBase(7);
			for (var i = 0; i < 5000; i++)
				builder.AddTile(zoomBase + (ulong)i * 2, BitConverter.GetBytes(i));
			using var archive = await Open(builder.Build());

			Assert.True(archive.Header.RootDirectoryLength > 16 * 1024);
			Assert.Equal(BitConverter.GetBytes(4999), await archive.GetTileAsync(zoomBase + 4999 * 2));
			Assert.Null(await archive.GetTileAsync(zoomBase + 1));
		}

		[Fact]
		public async Task ReadsMetadata()
		{
			var builder = new PmtilesArchiveBuilder { Metadata = "{\"name\":\"Ünïcode map\",\"vector_layers\":[]}" };
			using var archive = await Open(builder.Build());

			Assert.Equal("{\"name\":\"Ünïcode map\",\"vector_layers\":[]}", await archive.ReadMetadataAsync());
		}

		[Fact]
		public async Task FindTileEntryReportsWhereATileLives()
		{
			var builder = new PmtilesArchiveBuilder { TileCompression = PmtilesCompression.None };
			builder.AddTile(0, 0, 0, Content("abc"));
			using var archive = await Open(builder.Build());

			var entry = await archive.FindTileEntryAsync(0);

			Assert.Equal(new PmtilesEntry(0, 0, 3, 1), entry);
			Assert.Null(await archive.FindTileEntryAsync(1));
		}

		[Fact]
		public async Task RefusesZstandardTiles()
		{
			var builder = new PmtilesArchiveBuilder { TileCompression = PmtilesCompression.Zstd };
			builder.AddTile(0, 0, 0, Content("zstd"));
			using var archive = await Open(builder.Build());

			await Assert.ThrowsAsync<NotSupportedException>(async () => await archive.GetTileAsync(0));
		}

		[Fact]
		public async Task RejectsDataThatIsNotPmtiles()
		{
			await Assert.ThrowsAsync<InvalidDataException>(() => Open(Content("{\"type\":\"FeatureCollection\"}")));
		}

		[Fact]
		public async Task ReportsATruncatedArchive()
		{
			var builder = new PmtilesArchiveBuilder { TileCompression = PmtilesCompression.None };
			builder.AddTile(0, 0, 0, Content("first")).AddTile(1, 0, 0, Content("last tile in the file"));
			var bytes = builder.Build();
			using var archive = await Open(bytes[..^5]);

			Assert.Equal(Content("first"), await archive.GetTileAsync(0));
			await Assert.ThrowsAsync<InvalidDataException>(async () => await archive.GetTileAsync(new TileCoord(1, 0, 0)));
		}

		[Fact]
		public async Task OpensAFileOnDisk_AndServesConcurrentReads()
		{
			var builder = new PmtilesArchiveBuilder { EntriesPerLeaf = 16 };
			var tiles = new List<TileCoord>();
			for (var x = 0; x < 16; x++)
			{
				for (var y = 0; y < 16; y++)
					tiles.Add(new TileCoord(4, x, y));
			}
			foreach (var tile in tiles)
				builder.AddTile(tile.Z, tile.X, tile.Y, Content(tile.ToString()));
			var path = Path.Combine(Path.GetTempPath(), $"nativemaps-{Guid.NewGuid():N}.pmtiles");
			await File.WriteAllBytesAsync(path, builder.Build());
			try
			{
				using (var archive = await PmtilesArchive.OpenFileAsync(path))
				{
					var reads = tiles.Select(async tile => (tile, bytes: await archive.GetTileAsync(tile))).ToArray();
					foreach (var (tile, bytes) in await Task.WhenAll(reads))
						Assert.Equal(tile.ToString(), Encoding.UTF8.GetString(bytes!));
				}
			}
			finally
			{
				// Deleting only works if disposing the archive closed the file.
				File.Delete(path);
			}
		}
	}
}
