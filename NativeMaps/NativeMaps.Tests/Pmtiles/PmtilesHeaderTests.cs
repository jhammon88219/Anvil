using NativeMaps.Core.Pmtiles;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Pmtiles
{
	public class PmtilesHeaderTests
	{
		[Fact]
		public void ReadsEveryField()
		{
			var builder = new PmtilesArchiveBuilder { TileCompression = PmtilesCompression.Brotli, InternalCompression = PmtilesCompression.Gzip };
			builder.AddTile(3, 1, 2, [1, 2, 3]).AddTile(5, 7, 9, [4, 5, 6]).AddTile(5, 7, 10, [4, 5, 6]);
			var archive = builder.Build();

			var header = PmtilesHeader.Parse(archive);

			Assert.Equal(3, header.Version);
			Assert.Equal((ulong)PmtilesHeader.Length, header.RootDirectoryOffset);
			Assert.True(header.RootDirectoryLength > 0);
			Assert.Equal(header.RootDirectoryOffset + header.RootDirectoryLength, header.MetadataOffset);
			Assert.Equal(header.MetadataOffset + header.MetadataLength, header.LeafDirectoriesOffset);
			Assert.Equal(0UL, header.LeafDirectoriesLength);
			Assert.Equal((ulong)archive.Length, header.TileDataOffset + header.TileDataLength);
			Assert.Equal(3UL, header.AddressedTilesCount);
			Assert.Equal(2UL, header.TileContentsCount);
			Assert.True(header.IsClustered);
			Assert.Equal(PmtilesCompression.Gzip, header.InternalCompression);
			Assert.Equal(PmtilesCompression.Brotli, header.TileCompression);
			Assert.Equal(PmtilesTileType.Mvt, header.TileType);
			Assert.Equal(3, header.MinZoom);
			Assert.Equal(5, header.MaxZoom);
			Assert.Equal(-124.5, header.MinLongitude, 7);
			Assert.Equal(24.5, header.MinLatitude, 7);
			Assert.Equal(-66.9, header.MaxLongitude, 7);
			Assert.Equal(49.4, header.MaxLatitude, 7);
			Assert.Equal(PmtilesArchiveBuilder.CenterZoom, header.CenterZoom);
			Assert.Equal(-98.5, header.CenterLongitude, 7);
			Assert.Equal(39.8, header.CenterLatitude, 7);
		}

		[Fact]
		public void RejectsDataThatIsNotPmtiles()
		{
			var data = new byte[PmtilesHeader.Length];
			"NotPMTi"u8.CopyTo(data);

			Assert.Throws<InvalidDataException>(() => PmtilesHeader.Parse(data));
		}

		[Fact]
		public void RejectsAShortHeader()
		{
			var archive = new PmtilesArchiveBuilder().Build();

			Assert.Throws<InvalidDataException>(() => PmtilesHeader.Parse(archive.AsSpan(0, PmtilesHeader.Length - 1)));
		}

		[Theory]
		[InlineData(1)]
		[InlineData(2)]
		[InlineData(4)]
		public void RejectsOtherVersions(byte version)
		{
			var archive = new PmtilesArchiveBuilder().Build();
			archive[7] = version;

			Assert.Throws<NotSupportedException>(() => PmtilesHeader.Parse(archive));
		}
	}
}
