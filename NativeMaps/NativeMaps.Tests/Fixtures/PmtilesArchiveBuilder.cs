using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.Fixtures
{
	/// <summary>
	/// Writes small PMTiles v3 archives in memory, following the spec's layout: header, root directory, metadata, leaf
	/// directories, tile data. Identical tile contents are stored once, and consecutive identical tiles share one
	/// run-length entry, as real writers do.
	/// </summary>
	internal sealed class PmtilesArchiveBuilder
	{
		// Header values the tests check after parsing (degrees times 10,000,000, as stored).
		public const int MinLonE7 = -1245000000;
		public const int MinLatE7 = 245000000;
		public const int MaxLonE7 = -669000000;
		public const int MaxLatE7 = 494000000;
		public const int CenterLonE7 = -985000000;
		public const int CenterLatE7 = 398000000;
		public const byte CenterZoom = 4;

		private readonly SortedDictionary<ulong, byte[]> _tiles = new();

		public PmtilesCompression InternalCompression { get; set; } = PmtilesCompression.Gzip;

		public PmtilesCompression TileCompression { get; set; } = PmtilesCompression.Gzip;

		public PmtilesTileType TileType { get; set; } = PmtilesTileType.Mvt;

		/// <summary>When set, entries go into leaf directories of this many entries, and the root only points at them.</summary>
		public int? EntriesPerLeaf { get; set; }

		public string Metadata { get; set; } = "{\"name\":\"test\"}";

		public PmtilesArchiveBuilder AddTile(int z, int x, int y, byte[] content) => AddTile(PmtilesTileId.FromTile(new TileCoord(z, x, y)), content);

		public PmtilesArchiveBuilder AddTile(ulong tileId, byte[] content)
		{
			_tiles[tileId] = content;
			return this;
		}

		public byte[] Build()
		{
			var tileData = new List<byte>();
			var stored = new Dictionary<string, (ulong Offset, uint Length)>();
			var entries = new List<Entry>();
			ulong addressed = 0;

			foreach (var (tileId, content) in _tiles)
			{
				addressed++;
				var key = Convert.ToBase64String(content);
				if (!stored.TryGetValue(key, out var location))
				{
					var compressed = Compress(content, TileCompression);
					location = ((ulong)tileData.Count, (uint)compressed.Length);
					tileData.AddRange(compressed);
					stored[key] = location;
				}
				var last = entries.Count > 0 ? entries[^1] : null;
				if (last != null && last.Offset == location.Offset && last.TileId + last.RunLength == tileId)
					last.RunLength++;
				else
					entries.Add(new Entry(tileId, location.Offset, location.Length, 1));
			}

			var leaves = new List<byte>();
			byte[] root;
			if (EntriesPerLeaf is int perLeaf)
			{
				var rootEntries = new List<Entry>();
				for (var i = 0; i < entries.Count; i += perLeaf)
				{
					var chunk = entries.Skip(i).Take(perLeaf).ToList();
					var leaf = Compress(SerializeDirectory(chunk), InternalCompression);
					rootEntries.Add(new Entry(chunk[0].TileId, (ulong)leaves.Count, (uint)leaf.Length, 0));
					leaves.AddRange(leaf);
				}
				root = Compress(SerializeDirectory(rootEntries), InternalCompression);
			}
			else
			{
				root = Compress(SerializeDirectory(entries), InternalCompression);
			}
			var metadata = Compress(Encoding.UTF8.GetBytes(Metadata), InternalCompression);

			ulong rootOffset = PmtilesHeader.Length;
			var metadataOffset = rootOffset + (ulong)root.Length;
			var leavesOffset = metadataOffset + (ulong)metadata.Length;
			var tileDataOffset = leavesOffset + (ulong)leaves.Count;

			var zooms = _tiles.Keys.Select(id => PmtilesTileId.ToTile(id).Z).DefaultIfEmpty(0).ToArray();
			var header = new byte[PmtilesHeader.Length];
			"PMTiles"u8.CopyTo(header);
			header[7] = 3;
			PutUInt64(header, 8, rootOffset);
			PutUInt64(header, 16, (ulong)root.Length);
			PutUInt64(header, 24, metadataOffset);
			PutUInt64(header, 32, (ulong)metadata.Length);
			PutUInt64(header, 40, leavesOffset);
			PutUInt64(header, 48, (ulong)leaves.Count);
			PutUInt64(header, 56, tileDataOffset);
			PutUInt64(header, 64, (ulong)tileData.Count);
			PutUInt64(header, 72, addressed);
			PutUInt64(header, 80, (ulong)entries.Count);
			PutUInt64(header, 88, (ulong)stored.Count);
			header[96] = 1;
			header[97] = (byte)InternalCompression;
			header[98] = (byte)TileCompression;
			header[99] = (byte)TileType;
			header[100] = (byte)zooms.Min();
			header[101] = (byte)zooms.Max();
			PutInt32(header, 102, MinLonE7);
			PutInt32(header, 106, MinLatE7);
			PutInt32(header, 110, MaxLonE7);
			PutInt32(header, 114, MaxLatE7);
			header[118] = CenterZoom;
			PutInt32(header, 119, CenterLonE7);
			PutInt32(header, 123, CenterLatE7);

			return [.. header, .. root, .. metadata, .. leaves, .. tileData];
		}

		public static byte[] Compress(byte[] data, PmtilesCompression compression)
		{
			switch (compression)
			{
				case PmtilesCompression.Gzip:
				{
					using var output = new MemoryStream();
					using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
						gzip.Write(data);
					return output.ToArray();
				}
				case PmtilesCompression.Brotli:
				{
					using var output = new MemoryStream();
					using (var brotli = new BrotliStream(output, CompressionLevel.Optimal, leaveOpen: true))
						brotli.Write(data);
					return output.ToArray();
				}
				default:
					// None and Unknown store as-is. Zstd is written raw too: the reader must refuse it, not decode it.
					return data;
			}
		}

		private static byte[] SerializeDirectory(List<Entry> entries)
		{
			var writer = new ProtobufWriter();
			writer.Varint((ulong)entries.Count);
			ulong lastId = 0;
			foreach (var entry in entries)
			{
				writer.Varint(entry.TileId - lastId);
				lastId = entry.TileId;
			}
			foreach (var entry in entries)
				writer.Varint(entry.RunLength);
			foreach (var entry in entries)
				writer.Varint(entry.Length);
			for (var i = 0; i < entries.Count; i++)
			{
				var follows = i > 0 && entries[i].Offset == entries[i - 1].Offset + entries[i - 1].Length;
				writer.Varint(follows ? 0 : entries[i].Offset + 1);
			}
			return writer.ToArray();
		}

		private static void PutUInt64(byte[] buffer, int at, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(at), value);

		private static void PutInt32(byte[] buffer, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(at), value);

		private sealed class Entry(ulong tileId, ulong offset, uint length, uint runLength)
		{
			public ulong TileId { get; } = tileId;
			public ulong Offset { get; } = offset;
			public uint Length { get; } = length;
			public uint RunLength { get; set; } = runLength;
		}
	}
}
