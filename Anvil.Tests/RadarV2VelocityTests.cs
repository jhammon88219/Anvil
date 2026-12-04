using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Anvil.Models;
using Xunit;
using Xunit.Abstractions;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar engine V2 phase 3: velocity must be GATE-FOR-GATE IDENTICAL to V1's (the user's bar, 2026-12-01). The answer
	/// key is V1's own JavaScript (radar-decode.js velocityDealiased) run under Node.js on each corpus file; each case
	/// here holds the SHA-256 of V1's result (values with NaN written one way, then range-folded flags), so the repo
	/// needs no large key files.
	/// </summary>
	/// <remarks>
	/// To see WHERE a mismatch is, regenerate the key with the Node harness (Archive/RadarEngineV1/tools/radar-v2-key/make-key.ps1)
	/// and point ANVIL_V1_VELOCITY_KEYS at its output folder: the test then compares gate by gate and reports the first
	/// differences instead of only a hash.
	/// </remarks>
	public class RadarV2VelocityTests(ITestOutputHelper output)
	{
		private static string Corpus(string file) => Path.Combine(RepoRoot(), "Anvil.App", "Assets", "RadarCorpus", file);

		private static string RepoRoot()
		{
			for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
			{
				if (File.Exists(Path.Combine(dir.FullName, "Anvil.slnx"))) { return dir.FullName; }
			}
			throw new InvalidOperationException("Anvil.slnx not found above the test output folder");
		}

		// The key's byte layout: int32 N, int32 G, N*G float64 (NaN written as JavaScript's), N*G range-folded bytes.
		private static byte[] KeyBytes(RadarVelocityField field)
		{
			var n = field.Sweep.Radials;
			var g = field.Sweep.Gates;
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write(n);
			writer.Write(g);
			foreach (var v in field.Values)
				writer.Write(double.IsNaN(v) ? BitConverter.Int64BitsToDouble(0x7FF8000000000000) : v);
			writer.Write(field.RangeFolded);
			writer.Flush();
			return stream.ToArray();
		}

		private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

		[Theory]
		[InlineData("KBUF_20260720_134625", null)]
		[InlineData("KBUF_20260720_140342", null)]
		[InlineData("KCBX_20260720_145302", null)]
		[InlineData("KCYS_20261010_212604", null)]
		[InlineData("KCYS_20261010_213103_p2_213328", null)]
		[InlineData("KGRB_20260720_153535", null)]
		[InlineData("KILX_20260812_010848", null)]
		[InlineData("KIWA_20260720_145829", null)]
		[InlineData("KMLB_20260905_200222", null)]
		[InlineData("KBUF_20260720_140342", "KBUF_20260720_134625")]
		[InlineData("KCYS_20261010_213103_p2_213328", "KCYS_20261010_212604")]
		public void Velocity_IsIdenticalToV1s(string file, string? seedFrom)
		{
			IReadOnlyList<RadarWindPoint>? seed = null;
			if (seedFrom is not null)
				seed = RadarVelocity.Decode(RadarTilt.Parse(File.ReadAllBytes(Corpus(seedFrom + ".V06"))), null)!.WindProfile;
			var field = RadarVelocity.Decode(RadarTilt.Parse(File.ReadAllBytes(Corpus(file + ".V06"))), seed);
			Assert.NotNull(field);
			output.WriteLine(field!.Info);
			var mine = KeyBytes(field);

			var keyDir = Environment.GetEnvironmentVariable("ANVIL_V1_VELOCITY_KEYS");
			var name = file + (seedFrom is not null ? ".seeded" : "");
			if (keyDir is not null && File.Exists(Path.Combine(keyDir, name + ".vel.bin")))
			{
				var key = File.ReadAllBytes(Path.Combine(keyDir, name + ".vel.bin"));
				var info = JsonDocument.Parse(File.ReadAllText(Path.Combine(keyDir, name + ".json"))).RootElement.GetProperty("info").GetString();
				output.WriteLine("V1: " + info);
				output.WriteLine("hash " + Hash(key));
				Compare(key, mine);
				// The wind profile (the seed V1 hands later decodes): same points, equal to a billionth (sines and cosines
				// may differ from V8's in the last bit).
				var vad = JsonDocument.Parse(File.ReadAllText(Path.Combine(keyDir, name + ".json"))).RootElement.GetProperty("vad");
				Assert.Equal(vad.GetArrayLength(), field.WindProfile.Count);
				for (var i = 0; i < field.WindProfile.Count; i++)
				{
					var p = vad[i];
					Assert.Equal(p.GetProperty("h").GetDouble(), field.WindProfile[i].Height, 1e-9);
					Assert.Equal(p.GetProperty("u").GetDouble(), field.WindProfile[i].U, 1e-9);
					Assert.Equal(p.GetProperty("v").GetDouble(), field.WindProfile[i].V, 1e-9);
				}
			}
			Assert.Equal(ExpectedHashes[name], Hash(mine));
			Assert.Equal(ExpectedWindPoints[file], field.WindProfile.Count);
		}

		// How many points V1's wind profile has for each file (radar-decode.js vadFitFromRadials, from the Node harness).
		private static readonly Dictionary<string, int> ExpectedWindPoints = new()
		{
			["KBUF_20260720_134625"] = 50,
			["KBUF_20260720_140342"] = 50,
			["KCBX_20260720_145302"] = 49,
			["KCYS_20261010_212604"] = 21,
			["KCYS_20261010_213103_p2_213328"] = 19,
			["KGRB_20260720_153535"] = 25,
			["KILX_20260812_010848"] = 50,
			["KIWA_20260720_145829"] = 50,
			["KMLB_20260905_200222"] = 42,
		};

		/// <summary>
		/// SRV at a fixed storm motion (15 m/s toward 230 deg), as V1's buildSrv makes it. The key is V1's value grid (the
		/// Inspector's Int16 grid, round(SRV x 10), built from the very array buildSrv draws), from Archive/RadarEngineV1/tools/radar-v2-key/srv.mjs.
		/// </summary>
		[Theory]
		[InlineData("KMLB_20260905_200222", "39B57E2BD4B7B4D3EB3420AC567581392A1C2D5CCF4537117C7CFDE29599694C")]
		[InlineData("KCYS_20261010_212604", "D0A7C7446C912BB88FF941829B629A3D446400F2FF8CEDD54204C1BD2BBF945E")]
		[InlineData("KGRB_20260720_153535", "AD001CDF2290FBBE17599C02F5A5470B64624BE9DC6CBE720FBE822D129CA822")]
		public void StormRelativeVelocity_IsIdenticalToV1s(string file, string expectedHash)
		{
			var field = RadarVelocity.Decode(RadarTilt.Parse(File.ReadAllBytes(Corpus(file + ".V06"))), null)!;
			var srv = RadarVelocity.StormRelative(field, 15, 230);

			// radar-decode.js buildGrid: round(v x 10) clamped to Int16, -32768 where there is no value.
			var n = field.Sweep.Radials;
			var g = field.Sweep.Gates;
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write(n);
			writer.Write(g);
			for (var i = 0; i < n * g; i++)
			{
				var v = srv[i];
				short q = -32768;
				if (field.Sweep.HasData[i / g] && double.IsFinite(v))
				{
					var rounded = RadarVelocity.JsRound(v * 10);
					q = rounded <= -32768 ? (short)-32767 : rounded > 32767 ? (short)32767 : (short)rounded;
				}
				writer.Write(q);
			}
			writer.Flush();
			Assert.Equal(expectedHash, Hash(stream.ToArray()));

			// And SRV at no motion is velocity itself.
			Assert.Equal(field.Values, RadarVelocity.StormRelative(field, 0, 230));
		}

		/// <summary>
		/// The dual-PRF pair unfold (VCP 112), on a SYNTHETIC pair: no VCP 112 volume is in the corpus or the local cache, so
		/// a corpus file's Doppler cut is copied as a second cut (elevation number + 1) at three quarters of the Nyquist,
		/// its velocities re-folded into that, its azimuths turned 0.13 deg. V1 and V2 both see the same bytes; the hash is
		/// V1's (the Node harness on the file this writes when ANVIL_V1_SYNTHETIC_OUT names a folder).
		/// </summary>
		[Fact]
		public void PairUnfold_IsIdenticalToV1s_OnASyntheticDualPrfCut()
		{
			var bytes = SyntheticDualPrf(File.ReadAllBytes(Corpus("KMLB_20260905_200222.V06")));
			if (Environment.GetEnvironmentVariable("ANVIL_V1_SYNTHETIC_OUT") is { } dir)
				File.WriteAllBytes(Path.Combine(dir, "KMLB_dualprf_synthetic.V06"), bytes);

			var field = RadarVelocity.Decode(RadarTilt.Parse(bytes), null);
			Assert.NotNull(field);
			output.WriteLine(field!.Info);
			Assert.Contains(" pair N", field.Info);
			var mine = KeyBytes(field);
			var keyDir = Environment.GetEnvironmentVariable("ANVIL_V1_VELOCITY_KEYS");
			if (keyDir is not null && File.Exists(Path.Combine(keyDir, "KMLB_dualprf_synthetic.vel.bin")))
			{
				output.WriteLine("V1: " + JsonDocument.Parse(File.ReadAllText(Path.Combine(keyDir, "KMLB_dualprf_synthetic.json"))).RootElement.GetProperty("info").GetString());
				Compare(File.ReadAllBytes(Path.Combine(keyDir, "KMLB_dualprf_synthetic.vel.bin")), mine);
			}
			Assert.Equal(SyntheticPairHash, Hash(mine));
		}

		private const string SyntheticPairHash = "0D3A5ADBB7E05AB569BB3173507F7351FC1452951B028EE725E1A77E2AB2916B";

		// A second Doppler cut made from the file's first one (see the test above). Appended after the file's radials.
		private static byte[] SyntheticDualPrf(byte[] file)
		{
			var tilt = RadarTilt.Parse(file);
			var doppler = tilt.DopplerCut!.Value;
			var extra = new List<byte>();
			var pos = 24;
			while (pos + 28 <= file.Length)
			{
				var halfwords = (file[pos + 12] << 8) | file[pos + 13];
				var type = file[pos + 15];
				if (type != 31) { pos += 2432; continue; }
				var end = pos + 12 + halfwords * 2;
				var m = pos + 28;
				if (file[m + 22] == doppler)
				{
					var copy = file[pos..end];
					var b = m - pos;
					copy[b + 22] = (byte)(doppler + 1);
					var azimuth = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(copy.AsSpan(b + 12));
					System.Buffers.Binary.BinaryPrimitives.WriteSingleBigEndian(copy.AsSpan(b + 12), (azimuth + 0.13f) % 360f);
					var blocks = (copy[b + 30] << 8) | copy[b + 31];
					var nyquist2 = 0.0;
					for (var k = 0; k < blocks; k++)
					{
						var ptr = b + (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(copy.AsSpan(b + 32 + k * 4));
						if (copy[ptr] == 'R' && copy[ptr + 1] == 'R' && copy[ptr + 2] == 'A' && copy[ptr + 3] == 'D')
						{
							var raw = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(copy.AsSpan(ptr + 16));
							var lower = (ushort)(raw * 3 / 4);
							System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(copy.AsSpan(ptr + 16), lower);
							nyquist2 = lower / 100.0;
						}
					}
					for (var k = 0; k < blocks; k++)
					{
						var ptr = b + (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(copy.AsSpan(b + 32 + k * 4));
						if (!(copy[ptr] == 'D' && copy[ptr + 1] == 'V' && copy[ptr + 2] == 'E' && copy[ptr + 3] == 'L'))
							continue;
						var gates = (copy[ptr + 8] << 8) | copy[ptr + 9];
						var scale = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(copy.AsSpan(ptr + 20));
						var offset = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(copy.AsSpan(ptr + 24));
						for (var gate = 0; gate < gates; gate++)
						{
							var code = copy[ptr + 28 + gate];
							if (code < 2) continue;
							var v = (code - offset) / scale;
							var folded = (((v + nyquist2) % (2 * nyquist2)) + 2 * nyquist2) % (2 * nyquist2) - nyquist2;
							copy[ptr + 28 + gate] = (byte)Math.Clamp((int)Math.Round(folded * scale + offset), 2, 255);
						}
					}
					extra.AddRange(copy);
				}
				pos = end;
			}
			return [.. file, .. extra];
		}

		// Gate by gate, the first differences, for when a key folder is given.
		private void Compare(byte[] key, byte[] mine)
		{
			var n = BitConverter.ToInt32(key, 0);
			var g = BitConverter.ToInt32(key, 4);
			Assert.Equal(n, BitConverter.ToInt32(mine, 0));
			Assert.Equal(g, BitConverter.ToInt32(mine, 4));
			var differences = 0;
			for (var i = 0; i < n * g; i++)
			{
				var a = BitConverter.ToDouble(key, 8 + i * 8);
				var b = BitConverter.ToDouble(mine, 8 + i * 8);
				var foldedA = key[8 + n * g * 8 + i];
				var foldedB = mine[8 + n * g * 8 + i];
				var same = (double.IsNaN(a) && double.IsNaN(b)) || a == b;
				if (same && foldedA == foldedB) continue;
				if (differences++ < 10)
					output.WriteLine($"gate {i / g},{i % g}: V1 {a} (folded {foldedA}) V2 {b} (folded {foldedB})");
			}
			output.WriteLine($"{differences} differing gates of {n * g}");
			Assert.Equal(0, differences);
		}

		// SHA-256 of V1's own result for each case (the Node harness's .vel.bin files).
		private static readonly Dictionary<string, string> ExpectedHashes = new()
		{
			["KBUF_20260720_134625"] = "E1D6DC6E7BA19E50E360FD40ADE4CAE355D048CB0BB8FAF92A245F4E14C3FC6F",
			["KBUF_20260720_140342.seeded"] = "FAFCF289042A6C632AE7B3D47A7C8CEFCA1D58FFBBC41379784B0E87B61DA332",
			["KBUF_20260720_140342"] = "FAFCF289042A6C632AE7B3D47A7C8CEFCA1D58FFBBC41379784B0E87B61DA332",
			["KCBX_20260720_145302"] = "414C2658C7860F9E1C34008C157356FA28B3D1FB5CA57E726A75AABF91D40062",
			["KCYS_20261010_212604"] = "BBE3F5B4BF0D9D22E436AB88A51FB48666B0DD6BDFEB25787FA8D53D4AB2D425",
			["KCYS_20261010_213103_p2_213328.seeded"] = "7E06FBF2D901E3F44A8703F08DB57B41C660CA0A6FB43BD18AECAF0ABD61B6DE",
			["KCYS_20261010_213103_p2_213328"] = "7E06FBF2D901E3F44A8703F08DB57B41C660CA0A6FB43BD18AECAF0ABD61B6DE",
			["KGRB_20260720_153535"] = "8EE7823970E011246A7743936B00371E45474C5F576D017BD49A05A1FD6166F7",
			["KILX_20260812_010848"] = "8C00BE8D6AABE98B80D3C903EBEB64F8323E7699696A764A49A8E78A024A3410",
			["KIWA_20260720_145829"] = "28BD43E94A36FF884DE82163A538058EF0C5F39FC66F29A7D77571F05A2BA468",
			["KMLB_20260905_200222"] = "68CF5AF36D4857B51D9337BBA1CD3431426E5AA405CB615208D20FD0310EFA54",
		};
	}
}
