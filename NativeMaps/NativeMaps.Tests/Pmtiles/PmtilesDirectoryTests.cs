using NativeMaps.Core.Pmtiles;

namespace NativeMaps.Tests.Pmtiles
{
	public class PmtilesDirectoryTests
	{
		[Fact]
		public void DecodesTheFourColumns()
		{
			// Count 2 | id deltas 5, 2 | run lengths 1, 3 | lengths 10, 20 | offsets stored +1: 1 (= 0), then 0 (= right after).
			byte[] data = [0x02, 0x05, 0x02, 0x01, 0x03, 0x0A, 0x14, 0x01, 0x00];

			var entries = PmtilesDirectory.Decode(data);

			Assert.Equal(new[] { new PmtilesEntry(5, 0, 10, 1), new PmtilesEntry(7, 10, 20, 3) }, entries);
		}

		[Fact]
		public void DecodesMultiByteNumbers_AndExplicitOffsets_AndLeafPointers()
		{
			// One entry: id 300 (0xAC 0x02), run 0 (a leaf pointer), length 1000 (0xE8 0x07), offset 70000 stored as 70001.
			byte[] data = [0x01, 0xAC, 0x02, 0x00, 0xE8, 0x07, 0xF1, 0xA2, 0x04];

			var entry = Assert.Single(PmtilesDirectory.Decode(data));

			Assert.Equal(new PmtilesEntry(300, 70000, 1000, 0), entry);
			Assert.True(entry.IsLeafPointer);
		}

		[Fact]
		public void DecodesAnEmptyDirectory()
		{
			Assert.Empty(PmtilesDirectory.Decode([0x00]));
		}

		[Theory]
		[InlineData(new byte[] { })]
		[InlineData(new byte[] { 0x02, 0x05, 0x02, 0x01, 0x03, 0x0A, 0x14, 0x01 })] // last offset missing
		[InlineData(new byte[] { 0x01, 0x05, 0x01, 0x0A, 0x00 })] // first offset says "after the previous entry"
		[InlineData(new byte[] { 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00 })] // 255 entries in 6 bytes
		[InlineData(new byte[] { 0x01, 0x01, 0x80, 0x80, 0x80, 0x80, 0x10, 0x01, 0x01 })] // run length 2^32
		[InlineData(new byte[] { 0x01, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01 })] // 11-byte number
		public void RejectsCorruptDirectories(byte[] data)
		{
			Assert.Throws<InvalidDataException>(() => PmtilesDirectory.Decode(data));
		}

		private static readonly PmtilesEntry[] Entries =
		[
			new(10, 0, 5, 1),   // tile 10
			new(20, 5, 5, 4),   // tiles 20..23
			new(30, 0, 99, 0),  // leaf covering 30..39
			new(40, 10, 5, 1),  // tile 40
		];

		[Theory]
		[InlineData(10UL, 0)]
		[InlineData(20UL, 1)]
		[InlineData(23UL, 1)]
		[InlineData(30UL, 2)]
		[InlineData(39UL, 2)]
		[InlineData(40UL, 3)]
		public void FindsTheEntryHoldingATile(ulong tileId, int expectedIndex)
		{
			Assert.Equal(expectedIndex, PmtilesDirectory.FindEntry(Entries, tileId));
		}

		[Theory]
		[InlineData(0UL)]
		[InlineData(9UL)]
		[InlineData(11UL)]
		[InlineData(24UL)]
		[InlineData(41UL)]
		public void FindsNothingForMissingTiles(ulong tileId)
		{
			Assert.Equal(-1, PmtilesDirectory.FindEntry(Entries, tileId));
		}

		[Fact]
		public void FindsNothingInAnEmptyDirectory()
		{
			Assert.Equal(-1, PmtilesDirectory.FindEntry([], 0));
		}
	}
}
