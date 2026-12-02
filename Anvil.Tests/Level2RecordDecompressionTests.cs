using System;
using System.Buffers.Binary;
using System.Linq;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Level2Format.DecompressedRecords inflates a volume's bzip2 records several at once (speed work after the radar
	/// cutover, 2026-12-02). Whatever the threads do, the walk must see the same records, in the same order, and end at
	/// the same malformed record as the old one-at-a-time walk.
	/// </summary>
	public class Level2RecordDecompressionTests
	{
		// Distinct blocks, so any reorder or mix-up shows: each is a radial whose marker is its index.
		private static byte[][] Blocks(int count) =>
			Enumerable.Range(0, count).Select(i => SyntheticVolume.Radial(1, 0.5f, $"r{i:000}")).ToArray();

		[Fact]
		public void Records_come_back_whole_and_in_file_order()
		{
			var blocks = Blocks(Level2Format.RecordLookahead * 5 + 3);
			var records = Level2Format.DecompressedRecords(SyntheticVolume.Volume(blocks), 24).ToList();
			Assert.Equal(blocks.Length, records.Count);
			for (var i = 0; i < blocks.Length; i++) Assert.Equal(blocks[i], records[i]);
		}

		[Fact]
		public void A_record_that_will_not_inflate_ends_the_walk_there()
		{
			var before = Blocks(6);
			var after = Blocks(4);
			var good = SyntheticVolume.Volume(before);
			var rest = SyntheticVolume.Volume(after)[24..];
			var garbage = "not bzip2 at all"u8.ToArray();
			var control = new byte[4];
			BinaryPrimitives.WriteInt32BigEndian(control, garbage.Length);
			var raw = good.Concat(control).Concat(garbage).Concat(rest).ToArray();

			var records = Level2Format.DecompressedRecords(raw, 24).ToList();
			Assert.Equal(before.Length, records.Count);
			for (var i = 0; i < before.Length; i++) Assert.Equal(before[i], records[i]);
		}

		[Fact]
		public void A_record_cut_short_by_the_end_of_the_data_ends_the_walk()
		{
			var blocks = Blocks(5);
			var raw = SyntheticVolume.Volume(blocks);
			var cut = raw[..^3]; // a range read that stopped inside the last record
			Assert.Equal(blocks.Length - 1, Level2Format.DecompressedRecords(cut, 24).Count());
		}

		[Fact]
		public void A_caller_may_stop_early()
		{
			var blocks = Blocks(40);
			var first = Level2Format.DecompressedRecords(SyntheticVolume.Volume(blocks), 24).Take(3).ToList();
			Assert.Equal(blocks.Take(3), first);
		}

		[Fact]
		public void The_lowest_tilt_walk_is_unchanged_by_the_parallel_records()
		{
			// The base tilt (elevation 1 at 0.5) then a higher tilt: the walk keeps the first and stops at the second.
			var raw = SyntheticVolume.Volume(
				SyntheticVolume.Metadata("meta"),
				SyntheticVolume.Radial(1, 0.5f, "a001"),
				SyntheticVolume.Radial(1, 0.5f, "a002"),
				SyntheticVolume.Radial(2, 1.5f, "b001"),
				SyntheticVolume.Radial(2, 1.5f, "b002"));
			var tilt = Level2Format.TryExtractLowestTilt(raw, SyntheticVolume.DefaultIcao, out var completed);
			Assert.NotNull(tilt);
			Assert.True(completed);
			Assert.Equal(1, SyntheticVolume.CountMarker(tilt!, "meta"));
			Assert.Equal(1, SyntheticVolume.CountMarker(tilt!, "a002"));
			Assert.Equal(0, SyntheticVolume.CountMarker(tilt!, "b001"));
		}
	}
}
