using System.Buffers.Binary;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Pmtiles
{
	public class PmtilesDecompressionTests
	{
		private static readonly byte[] Sample = Enumerable.Range(0, 50_000).Select(i => (byte)(i % 251)).ToArray();

		[Theory]
		[InlineData(PmtilesCompression.Gzip)]
		[InlineData(PmtilesCompression.Brotli)]
		[InlineData(PmtilesCompression.None)]
		public void RoundTrips(PmtilesCompression compression)
		{
			var compressed = PmtilesArchiveBuilder.Compress(Sample, compression);

			Assert.Equal(Sample, PmtilesDecompression.Decompress(compressed, compression));
		}

		[Fact]
		public void DecompressesOnlyTheGivenSlice()
		{
			var compressed = PmtilesArchiveBuilder.Compress(Sample, PmtilesCompression.Gzip);
			var padded = new byte[compressed.Length + 20];
			compressed.CopyTo(padded, 10);

			Assert.Equal(Sample, PmtilesDecompression.Decompress(new ArraySegment<byte>(padded, 10, compressed.Length), PmtilesCompression.Gzip));
		}

		[Fact]
		public void GrowsWhenTheSizeGuessIsTooSmall()
		{
			// Brotli stores no size, so the first buffer is a guess (4x the input); this sample shrinks far more than that.
			var compressed = PmtilesArchiveBuilder.Compress(Sample, PmtilesCompression.Brotli);
			Assert.True(compressed.Length * 4 < Sample.Length);

			Assert.Equal(Sample, PmtilesDecompression.Decompress(compressed, PmtilesCompression.Brotli));
		}

		[Fact]
		public void RejectsGzipWhoseStoredSizeIsWrong()
		{
			// The size in the gzip trailer sizes the output buffer, so it must not be able to sneak in: .NET checks it.
			var compressed = PmtilesArchiveBuilder.Compress(Sample, PmtilesCompression.Gzip);
			BinaryPrimitives.WriteUInt32LittleEndian(compressed.AsSpan(compressed.Length - 4), 10);

			Assert.Throws<InvalidDataException>(() => PmtilesDecompression.Decompress(compressed, PmtilesCompression.Gzip));
		}

		[Fact]
		public void DecompressesEmptyContent()
		{
			var compressed = PmtilesArchiveBuilder.Compress([], PmtilesCompression.Gzip);

			Assert.Empty(PmtilesDecompression.Decompress(compressed, PmtilesCompression.Gzip));
		}

		[Fact]
		public void RejectsAnUnknownCompressionByte()
		{
			Assert.Throws<InvalidDataException>(() => PmtilesDecompression.Decompress(new byte[4], (PmtilesCompression)9));
		}
	}
}
