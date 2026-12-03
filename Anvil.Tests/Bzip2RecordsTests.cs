using System;
using System.IO;
using Anvil.Services;
using SharpCompress.Compressors;
using SharpCompress.Compressors.BZip2;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>Bzip2Records (the radar's own bzip2 decoder) gives back exactly what SharpCompress compressed, and
	/// refuses damaged or cut-off data. Checked by hand against SharpCompress's decoder on 85 real volumes (7,675
	/// records) and 810 truncations, 2026-12-03.</summary>
	public class Bzip2RecordsTests
	{
		private static byte[] Compress(byte[] data)
		{
			using var output = new MemoryStream();
			using (var bz = new BZip2Stream(output, CompressionMode.Compress, false))
			{
				bz.Write(data, 0, data.Length);
			}
			return output.ToArray();
		}

		private static void RoundTrips(byte[] data)
		{
			var packed = Compress(data);
			// Inside a larger buffer, as a record sits inside its volume.
			var volume = new byte[packed.Length + 37];
			packed.CopyTo(volume, 11);
			Assert.Equal(data, Bzip2Records.Decompress(volume, 11, packed.Length));
		}

		[Fact]
		public void RandomBytes_RoundTrip()
		{
			var data = new byte[200_000];
			new Random(1).NextBytes(data);
			RoundTrips(data);
		}

		[Fact]
		public void RunsAndRepeats_RoundTrip()
		{
			// Long runs (the run-length step and RUNA/RUNB), short runs of exactly 4 and 5, and a few byte values.
			var data = new byte[300_000];
			var rng = new Random(2);
			for (var i = 0; i < data.Length;)
			{
				var run = rng.Next(4) switch { 0 => 4, 1 => 5, 2 => rng.Next(1, 3), _ => rng.Next(200, 3000) };
				var value = (byte)rng.Next(6);
				for (var k = 0; k < run && i < data.Length; k++) data[i++] = value;
			}
			RoundTrips(data);
		}

		[Fact]
		public void TwoBlocks_RoundTrip()
		{
			// More than one 900k block.
			var data = new byte[1_500_000];
			var rng = new Random(3);
			for (var i = 0; i < data.Length; i++) data[i] = (byte)(rng.Next(16) + (i / 5000 % 7));
			RoundTrips(data);
		}

		[Fact]
		public void EmptyAndOneByte_RoundTrip()
		{
			RoundTrips(Array.Empty<byte>());
			RoundTrips(new byte[] { 42 });
		}

		[Fact]
		public void ReusedOnOneThread_GivesEachRecordItsOwnBytes()
		{
			var a = new byte[50_000]; new Random(4).NextBytes(a);
			var b = new byte[10_000]; Array.Fill(b, (byte)7);
			var pa = Compress(a); var pb = Compress(b);
			Assert.Equal(a, Bzip2Records.Decompress(pa, 0, pa.Length));
			Assert.Equal(b, Bzip2Records.Decompress(pb, 0, pb.Length));
			Assert.Equal(a, Bzip2Records.Decompress(pa, 0, pa.Length));
		}

		[Fact]
		public void DamagedOrCut_Throws()
		{
			var data = new byte[100_000];
			new Random(5).NextBytes(data);
			var packed = Compress(data);

			Assert.Throws<InvalidDataException>(() => Bzip2Records.Decompress(packed, 0, packed.Length / 2));
			Assert.Throws<InvalidDataException>(() => Bzip2Records.Decompress(packed, 0, packed.Length - 3));

			var damaged = (byte[])packed.Clone();
			damaged[packed.Length / 2] ^= 0x5A;
			Assert.Throws<InvalidDataException>(() => Bzip2Records.Decompress(damaged, 0, damaged.Length));

			var notBzip = new byte[64];
			Assert.Throws<InvalidDataException>(() => Bzip2Records.Decompress(notBzip, 0, notBzip.Length));
		}
	}
}
