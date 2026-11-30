using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace NativeMaps.Core.Pmtiles
{
	/// <summary>Undoes the compression of directories, metadata and tiles. Gzip and Brotli are built into .NET on every OS.</summary>
	internal static class PmtilesDecompression
	{
		// A gzip stream ends with its uncompressed size. Past this, the size is treated as corrupt and not trusted
		// for one large allocation.
		private const int MaxTrustedSizeHint = 64 * 1024 * 1024;

		public static byte[] Decompress(ArraySegment<byte> data, PmtilesCompression compression)
		{
			switch (compression)
			{
				case PmtilesCompression.None:
				case PmtilesCompression.Unknown:
					return data.Offset == 0 && data.Count == data.Array!.Length ? data.Array : data.ToArray();

				case PmtilesCompression.Gzip:
					using (var input = new MemoryStream(data.Array!, data.Offset, data.Count, writable: false))
					using (var gzip = new GZipStream(input, CompressionMode.Decompress))
						return ReadToEnd(gzip, GzipSizeHint(data));

				case PmtilesCompression.Brotli:
					using (var input = new MemoryStream(data.Array!, data.Offset, data.Count, writable: false))
					using (var brotli = new BrotliStream(input, CompressionMode.Decompress))
						return ReadToEnd(brotli, data.Count * 4);

				case PmtilesCompression.Zstd:
					throw new NotSupportedException("Zstandard-compressed PMTiles archives are not supported.");

				default:
					throw new InvalidDataException($"Unknown PMTiles compression type {(byte)compression}.");
			}
		}

		private static int GzipSizeHint(ArraySegment<byte> data)
		{
			// The smallest gzip stream is a 10-byte header plus an 8-byte trailer (checksum, then size).
			if (data.Count >= 18)
			{
				var size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(data.Count - 4));
				if (size <= MaxTrustedSizeHint)
					return (int)size;
			}
			return data.Count * 4;
		}

		// Reads into one array sized by the hint, so an exact hint means a single allocation and no copy.
		private static byte[] ReadToEnd(Stream stream, int sizeHint)
		{
			var buffer = new byte[Math.Max(sizeHint, 64)];
			var total = 0;
			while (true)
			{
				if (total == buffer.Length)
				{
					// Full: one more byte tells whether the hint was exact or the output keeps going.
					var next = stream.ReadByte();
					if (next < 0)
						return buffer;
					Array.Resize(ref buffer, checked(buffer.Length * 2));
					buffer[total++] = (byte)next;
				}
				var read = stream.Read(buffer, total, buffer.Length - total);
				if (read == 0)
					break;
				total += read;
			}
			if (total != buffer.Length)
				Array.Resize(ref buffer, total);
			return buffer;
		}
	}
}
