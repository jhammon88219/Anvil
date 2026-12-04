using System;
using System.IO;
using System.Security.Cryptography;
using Anvil.Models;
using Xunit;
using Xunit.Abstractions;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar engine V2 phase 5: KDP must be IDENTICAL to V1's (radar-decode.js kdpFromPhi, run under Node.js by
	/// Archive/RadarEngineV1/tools/radar-v2-key/kdp.mjs). Each case holds the SHA-256 of V1's exact values (int32 radials, int32 gates, then
	/// float64 per gate, NaN written as JavaScript's). With ANVIL_V1_VELOCITY_KEYS pointing at the harness's output folder,
	/// the test compares gate by gate and reports the first differences.
	/// </summary>
	public class RadarV2KdpTests(ITestOutputHelper output)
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

		[Theory]
		[InlineData("KBUF_20260720_134625", "524F2A279F4C124ADF3C764A88120422B9EC7F16EF98E821D5E7ED2ACF1C6F97")]
		[InlineData("KBUF_20260720_140342", "A868CABE81E8D9394514709DF9E7A889249D52D2BAE2221A48042FB8E71F1B9D")]
		[InlineData("KCBX_20260720_145302", "6C815DE981D1F0AAF73DF8CAD34369050FE17012A4529266A120EE310CFA0F8F")]
		[InlineData("KCYS_20261010_212604", "09F2CA3B5D53ADF6E862AC3E5759122D4819D52B1853796EA49DBDABB129B67A")]
		[InlineData("KCYS_20261010_213103_p2_213328", "644F6B400121F9B75FF4291FE9A4317180AD343D5E5A800B16E966F2155F6CF1")]
		[InlineData("KGRB_20260720_153535", "725952B6AECED16A0EF65D302C28213FFB7C5F9C0D14D9179942C38652427CAD")]
		[InlineData("KILX_20260812_010848", "540F31A7351E9698C799FB213DB2DE55DCFE4490F117D10273C5DB8DA83C519E")]
		[InlineData("KIWA_20260720_145829", "C4D2C2D5D02311E564F7559BD26F8D21356BB70ACC75916CE85B6E7A670F0A5D")]
		[InlineData("KMLB_20260905_200222", "ED09DF7ED9A111CD3CAF48AA3B08B4278EA372408655C2BD12A7324460D554BF")]
		public void Kdp_IsIdenticalToV1s(string file, string expectedHash)
		{
			var field = RadarKdp.Decode(RadarTilt.Parse(File.ReadAllBytes(Corpus(file + ".V06"))));
			Assert.NotNull(field);
			var n = field!.Sweep.Radials;
			var g = field.Sweep.Gates;
			using var stream = new MemoryStream();
			using var writer = new BinaryWriter(stream);
			writer.Write(n);
			writer.Write(g);
			foreach (var v in field.Values)
				writer.Write(double.IsNaN(v) ? BitConverter.Int64BitsToDouble(0x7FF8000000000000) : v);
			writer.Flush();
			var mine = stream.ToArray();

			if (Environment.GetEnvironmentVariable("ANVIL_V1_VELOCITY_KEYS") is { } keyDir && File.Exists(Path.Combine(keyDir, file + ".kdp.bin")))
			{
				var key = File.ReadAllBytes(Path.Combine(keyDir, file + ".kdp.bin"));
				var differences = 0;
				for (var i = 0; i < n * g; i++)
				{
					var a = BitConverter.ToDouble(key, 8 + i * 8);
					var b = BitConverter.ToDouble(mine, 8 + i * 8);
					if ((double.IsNaN(a) && double.IsNaN(b)) || a == b) continue;
					if (differences++ < 10) output.WriteLine($"gate {i / g},{i % g}: V1 {a} V2 {b}");
				}
				output.WriteLine($"{differences} differing gates of {n * g}");
				Assert.Equal(0, differences);
			}
			Assert.Equal(expectedHash, Convert.ToHexString(SHA256.HashData(mine)));
		}
	}
}
