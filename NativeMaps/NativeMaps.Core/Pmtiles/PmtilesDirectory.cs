using System;
using System.IO;

namespace NativeMaps.Core.Pmtiles
{
	/// <summary>
	/// Decodes and searches PMTiles v3 directories.
	/// </summary>
	/// <remarks>
	/// A directory (after decompression) is a list of unsigned varints: the entry count, then four columns, each
	/// holding one number per entry. A varint stores 7 bits per byte, low bits first, with the top bit set on every
	/// byte but the last, so small numbers take one byte. The columns are:
	/// tile ids as the difference from the previous id; run lengths; byte lengths; and offsets stored plus one, where
	/// 0 means "right after the previous entry's bytes". Storing columns instead of whole entries puts similar numbers
	/// next to each other, which compresses far better.
	/// </remarks>
	public static class PmtilesDirectory
	{
		public static PmtilesEntry[] Decode(ReadOnlySpan<byte> data)
		{
			var at = 0;
			var count = ReadVarint(data, ref at);
			// Each entry takes at least one byte in each of the four columns, so a larger count is corrupt data,
			// not a reason to allocate a huge array.
			if (count > (ulong)data.Length / 4)
				throw new InvalidDataException($"A PMTiles directory claims {count} entries but holds only {data.Length} bytes.");

			var entries = new PmtilesEntry[(int)count];

			ulong tileId = 0;
			for (var i = 0; i < entries.Length; i++)
			{
				var delta = ReadVarint(data, ref at);
				if (delta > ulong.MaxValue - tileId)
					throw new InvalidDataException("A PMTiles directory's tile ids overflow.");
				tileId += delta;
				entries[i] = new PmtilesEntry(tileId, 0, 0, 0);
			}
			for (var i = 0; i < entries.Length; i++)
				entries[i] = entries[i] with { RunLength = ReadUInt32(data, ref at) };
			for (var i = 0; i < entries.Length; i++)
				entries[i] = entries[i] with { Length = ReadUInt32(data, ref at) };
			for (var i = 0; i < entries.Length; i++)
			{
				var stored = ReadVarint(data, ref at);
				ulong offset;
				if (stored != 0)
				{
					offset = stored - 1;
				}
				else if (i > 0)
				{
					offset = entries[i - 1].Offset + entries[i - 1].Length;
				}
				else
				{
					throw new InvalidDataException("A PMTiles directory's first entry says \"right after the previous entry\", but has none.");
				}
				entries[i] = entries[i] with { Offset = offset };
			}
			return entries;
		}

		/// <summary>
		/// The index of the entry that holds <paramref name="tileId"/>: a tile entry whose run covers it, or the leaf
		/// pointer whose range it falls in. -1 when the directory has nothing for it.
		/// </summary>
		public static int FindEntry(ReadOnlySpan<PmtilesEntry> entries, ulong tileId)
		{
			var low = 0;
			var high = entries.Length - 1;
			while (low <= high)
			{
				var middle = (low + high) >>> 1;
				var middleId = entries[middle].TileId;
				if (tileId > middleId)
					low = middle + 1;
				else if (tileId < middleId)
					high = middle - 1;
				else
					return middle;
			}

			// Not an exact start: "high" is now the last entry that starts before the id, if any.
			if (high >= 0)
			{
				var entry = entries[high];
				if (entry.IsLeafPointer || tileId - entry.TileId < entry.RunLength)
					return high;
			}
			return -1;
		}

		private static uint ReadUInt32(ReadOnlySpan<byte> data, ref int at)
		{
			var value = ReadVarint(data, ref at);
			if (value > uint.MaxValue)
				throw new InvalidDataException("A PMTiles directory length or run length does not fit 32 bits.");
			return (uint)value;
		}

		private static ulong ReadVarint(ReadOnlySpan<byte> data, ref int at)
		{
			ulong value = 0;
			for (var shift = 0; shift < 64; shift += 7)
			{
				if (at >= data.Length)
					throw new InvalidDataException("A PMTiles directory ends in the middle of a number.");
				var b = data[at++];
				value |= (ulong)(b & 0x7F) << shift;
				if (b < 0x80)
					return value;
			}
			throw new InvalidDataException("A PMTiles directory number is longer than 10 bytes.");
		}
	}
}
