using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NativeMaps.Core.Pmtiles.RangeSources;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Pmtiles
{
	/// <summary>
	/// A PMTiles v3 archive open for reading: one file holding a whole tile pyramid plus the index to find any tile in it.
	/// </summary>
	/// <remarks>
	/// Finding a tile walks the root directory (kept in memory from opening) and, in large archives, a leaf directory
	/// (kept in a small cache), then reads only that tile's bytes. Safe to use from several threads at once.
	/// </remarks>
	public sealed class PmtilesArchive : ITileSource, IDisposable
	{
		// The spec guarantees the header and the root directory fit in the first 16 KiB, so one read gets both.
		private const int InitialReadLength = 16 * 1024;

		// Root, then leaves. Real archives use one leaf level; the limit only stops a corrupt file looping forever.
		private const int MaxDirectoryDepth = 4;

		private const int LeafCacheCapacity = 64;

		private readonly IRangeSource _source;
		private readonly bool _ownsSource;
		private readonly PmtilesEntry[] _rootDirectory;
		private readonly LeafDirectoryCache _leafDirectories = new(LeafCacheCapacity);

		private PmtilesArchive(IRangeSource source, bool ownsSource, PmtilesHeader header, PmtilesEntry[] rootDirectory)
		{
			_source = source;
			_ownsSource = ownsSource;
			Header = header;
			_rootDirectory = rootDirectory;
		}

		public PmtilesHeader Header { get; }

		public int MinZoom => Header.MinZoom;

		public int MaxZoom => Header.MaxZoom;

		/// <summary>Opens the archive in <paramref name="source"/>: reads the header and the root directory.</summary>
		/// <param name="ownsSource">True to dispose <paramref name="source"/> with the archive (or if opening fails).</param>
		/// <exception cref="InvalidDataException">The data is not a valid PMTiles archive.</exception>
		/// <exception cref="NotSupportedException">The archive uses a PMTiles version or compression this reader lacks.</exception>
		public static async Task<PmtilesArchive> OpenAsync(IRangeSource source, bool ownsSource = true, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(source);
			try
			{
				var initial = new byte[InitialReadLength];
				var read = await source.ReadAsync(0, initial, cancellationToken).ConfigureAwait(false);
				var header = PmtilesHeader.Parse(initial.AsSpan(0, read));

				ArraySegment<byte> rootBytes;
				if (header.RootDirectoryLength <= (ulong)read && header.RootDirectoryOffset <= (ulong)read - header.RootDirectoryLength)
					rootBytes = new ArraySegment<byte>(initial, (int)header.RootDirectoryOffset, (int)header.RootDirectoryLength);
				else
					rootBytes = await ReadExactlyAsync(source, header.RootDirectoryOffset, header.RootDirectoryLength, "root directory", cancellationToken).ConfigureAwait(false);

				var root = PmtilesDirectory.Decode(PmtilesDecompression.Decompress(rootBytes, header.InternalCompression));
				return new PmtilesArchive(source, ownsSource, header, root);
			}
			catch
			{
				if (ownsSource)
					source.Dispose();
				throw;
			}
		}

		/// <summary>Opens a PMTiles file on disk.</summary>
		public static Task<PmtilesArchive> OpenFileAsync(string path, CancellationToken cancellationToken = default) =>
			OpenAsync(new FileRangeSource(path), ownsSource: true, cancellationToken);

		/// <summary>The archive's JSON metadata (layer list, attribution, and so on), decompressed.</summary>
		public async Task<string> ReadMetadataAsync(CancellationToken cancellationToken = default)
		{
			if (Header.MetadataLength == 0)
				return "{}";
			var bytes = await ReadExactlyAsync(_source, Header.MetadataOffset, Header.MetadataLength, "metadata", cancellationToken).ConfigureAwait(false);
			return Encoding.UTF8.GetString(PmtilesDecompression.Decompress(bytes, Header.InternalCompression));
		}

		/// <summary>The tile's bytes, decompressed (for the Protomaps basemap, an MVT tile), or null if the archive has no such tile.</summary>
		public ValueTask<byte[]?> GetTileAsync(TileCoord tile, CancellationToken cancellationToken = default) =>
			GetTileAsync(PmtilesTileId.FromTile(tile), cancellationToken);

		/// <summary>The bytes of the tile with PMTiles id <paramref name="tileId"/>, decompressed, or null if there is no such tile.</summary>
		public async ValueTask<byte[]?> GetTileAsync(ulong tileId, CancellationToken cancellationToken = default)
		{
			var entry = await FindTileEntryAsync(tileId, cancellationToken).ConfigureAwait(false);
			if (entry is not { } found)
				return null;
			var offset = Add(Header.TileDataOffset, found.Offset);
			var bytes = await ReadExactlyAsync(_source, offset, found.Length, "tile", cancellationToken).ConfigureAwait(false);
			return PmtilesDecompression.Decompress(bytes, Header.TileCompression);
		}

		/// <summary>The directory entry holding tile <paramref name="tileId"/>, following leaf directories; null if there is none.</summary>
		public async ValueTask<PmtilesEntry?> FindTileEntryAsync(ulong tileId, CancellationToken cancellationToken = default)
		{
			var directory = _rootDirectory;
			for (var depth = 0; depth < MaxDirectoryDepth; depth++)
			{
				var index = PmtilesDirectory.FindEntry(directory, tileId);
				if (index < 0)
					return null;
				var entry = directory[index];
				if (!entry.IsLeafPointer)
					return entry;
				directory = await GetLeafDirectoryAsync(entry, cancellationToken).ConfigureAwait(false);
			}
			throw new InvalidDataException($"PMTiles leaf directories are nested deeper than {MaxDirectoryDepth} levels.");
		}

		public void Dispose()
		{
			if (_ownsSource)
				_source.Dispose();
		}

		private async ValueTask<PmtilesEntry[]> GetLeafDirectoryAsync(PmtilesEntry pointer, CancellationToken cancellationToken)
		{
			if (_leafDirectories.TryGet(pointer.Offset, out var cached))
				return cached;

			// Two threads asking for the same uncached leaf both read it; the result is identical, so no lock is held across the read.
			var offset = Add(Header.LeafDirectoriesOffset, pointer.Offset);
			var bytes = await ReadExactlyAsync(_source, offset, pointer.Length, "leaf directory", cancellationToken).ConfigureAwait(false);
			var leaf = PmtilesDirectory.Decode(PmtilesDecompression.Decompress(bytes, Header.InternalCompression));
			_leafDirectories.Add(pointer.Offset, leaf);
			return leaf;
		}

		private static async ValueTask<ArraySegment<byte>> ReadExactlyAsync(IRangeSource source, ulong offset, ulong length, string part, CancellationToken cancellationToken)
		{
			if (length > int.MaxValue || offset > long.MaxValue)
				throw new InvalidDataException($"The PMTiles {part} at {offset} ({length} bytes) is out of range.");
			var buffer = new byte[(int)length];
			var read = await source.ReadAsync((long)offset, buffer, cancellationToken).ConfigureAwait(false);
			if (read != buffer.Length)
				throw new InvalidDataException($"The PMTiles archive ends inside its {part}: wanted {length} bytes at {offset}, got {read}.");
			return buffer;
		}

		private static ulong Add(ulong sectionOffset, ulong offset) =>
			offset <= ulong.MaxValue - sectionOffset
				? sectionOffset + offset
				: throw new InvalidDataException("A PMTiles offset overflows.");

		/// <summary>Recently used leaf directories, keyed by their offset; the least recently used one is dropped when full.</summary>
		private sealed class LeafDirectoryCache
		{
			private readonly int _capacity;
			private readonly Dictionary<ulong, LinkedListNode<KeyValuePair<ulong, PmtilesEntry[]>>> _byOffset = new();
			private readonly LinkedList<KeyValuePair<ulong, PmtilesEntry[]>> _newestFirst = new();
			private readonly Lock _gate = new();

			public LeafDirectoryCache(int capacity) => _capacity = capacity;

			public bool TryGet(ulong offset, [NotNullWhen(true)] out PmtilesEntry[]? directory)
			{
				lock (_gate)
				{
					if (_byOffset.TryGetValue(offset, out var node))
					{
						_newestFirst.Remove(node);
						_newestFirst.AddFirst(node);
						directory = node.Value.Value;
						return true;
					}
				}
				directory = null;
				return false;
			}

			public void Add(ulong offset, PmtilesEntry[] directory)
			{
				lock (_gate)
				{
					if (_byOffset.ContainsKey(offset))
						return;
					_byOffset[offset] = _newestFirst.AddFirst(new KeyValuePair<ulong, PmtilesEntry[]>(offset, directory));
					if (_byOffset.Count > _capacity)
					{
						var oldest = _newestFirst.Last!;
						_newestFirst.RemoveLast();
						_byOffset.Remove(oldest.Value.Key);
					}
				}
			}
		}
	}
}
