using System;
using System.Buffers.Binary;
using System.IO;

namespace NativeMaps.Core.Pmtiles
{
	/// <summary>
	/// The fixed 127-byte header at the start of every PMTiles v3 archive. It says where the root directory, metadata,
	/// leaf directories and tile data sit in the file, how each is compressed, and what area and zooms the archive
	/// covers. Numbers are little-endian; positions are stored as whole numbers of 1/10,000,000 degree.
	/// </summary>
	public sealed record PmtilesHeader
	{
		public const int Length = 127;
		public const byte SupportedVersion = 3;

		public byte Version { get; init; }

		/// <summary>Where the root directory starts, from the start of the file.</summary>
		public ulong RootDirectoryOffset { get; init; }
		public ulong RootDirectoryLength { get; init; }

		/// <summary>Where the JSON metadata starts, from the start of the file.</summary>
		public ulong MetadataOffset { get; init; }
		public ulong MetadataLength { get; init; }

		/// <summary>Where the leaf directories section starts. Leaf entries' offsets count from here.</summary>
		public ulong LeafDirectoriesOffset { get; init; }
		public ulong LeafDirectoriesLength { get; init; }

		/// <summary>Where the tile data section starts. Tile entries' offsets count from here.</summary>
		public ulong TileDataOffset { get; init; }
		public ulong TileDataLength { get; init; }

		/// <summary>How many tile ids have data (0 = not stated).</summary>
		public ulong AddressedTilesCount { get; init; }

		/// <summary>How many directory entries point at tile data (0 = not stated).</summary>
		public ulong TileEntriesCount { get; init; }

		/// <summary>How many distinct tile contents are stored (0 = not stated).</summary>
		public ulong TileContentsCount { get; init; }

		/// <summary>True when tile data is stored in tile-id order, which keeps nearby tiles close in the file.</summary>
		public bool IsClustered { get; init; }

		/// <summary>Compression of the directories and metadata.</summary>
		public PmtilesCompression InternalCompression { get; init; }

		/// <summary>Compression of each tile.</summary>
		public PmtilesCompression TileCompression { get; init; }

		public PmtilesTileType TileType { get; init; }
		public byte MinZoom { get; init; }
		public byte MaxZoom { get; init; }
		public double MinLongitude { get; init; }
		public double MinLatitude { get; init; }
		public double MaxLongitude { get; init; }
		public double MaxLatitude { get; init; }
		public byte CenterZoom { get; init; }
		public double CenterLongitude { get; init; }
		public double CenterLatitude { get; init; }

		/// <summary>Reads a header from the first <see cref="Length"/> bytes of <paramref name="data"/>.</summary>
		/// <exception cref="InvalidDataException">The bytes are not a PMTiles header.</exception>
		/// <exception cref="NotSupportedException">The archive is a PMTiles version other than 3.</exception>
		public static PmtilesHeader Parse(ReadOnlySpan<byte> data)
		{
			if (data.Length < Length)
				throw new InvalidDataException($"A PMTiles header is {Length} bytes, but only {data.Length} were available.");
			if (!data[..7].SequenceEqual("PMTiles"u8))
				throw new InvalidDataException("Not a PMTiles archive: the data does not start with \"PMTiles\".");
			var version = data[7];
			if (version != SupportedVersion)
				throw new NotSupportedException($"PMTiles version {version} is not supported; only version {SupportedVersion} is.");

			return new PmtilesHeader
			{
				Version = version,
				RootDirectoryOffset = UInt64(data, 8),
				RootDirectoryLength = UInt64(data, 16),
				MetadataOffset = UInt64(data, 24),
				MetadataLength = UInt64(data, 32),
				LeafDirectoriesOffset = UInt64(data, 40),
				LeafDirectoriesLength = UInt64(data, 48),
				TileDataOffset = UInt64(data, 56),
				TileDataLength = UInt64(data, 64),
				AddressedTilesCount = UInt64(data, 72),
				TileEntriesCount = UInt64(data, 80),
				TileContentsCount = UInt64(data, 88),
				IsClustered = data[96] == 1,
				InternalCompression = (PmtilesCompression)data[97],
				TileCompression = (PmtilesCompression)data[98],
				TileType = (PmtilesTileType)data[99],
				MinZoom = data[100],
				MaxZoom = data[101],
				MinLongitude = Degrees(data, 102),
				MinLatitude = Degrees(data, 106),
				MaxLongitude = Degrees(data, 110),
				MaxLatitude = Degrees(data, 114),
				CenterZoom = data[118],
				CenterLongitude = Degrees(data, 119),
				CenterLatitude = Degrees(data, 123),
			};
		}

		private static ulong UInt64(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt64LittleEndian(data[at..]);

		private static double Degrees(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadInt32LittleEndian(data[at..]) / 10_000_000.0;
	}
}
