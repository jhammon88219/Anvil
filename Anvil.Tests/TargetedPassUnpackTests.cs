using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Anvil.Services;
using Xunit;
using Xunit.Abstractions;

namespace Anvil.Tests
{
	/// <summary>
	/// The targeted pass unpack (Level2Format.TryDecompressBasePassRecords, 2026-12-06) unpacks only the records the plan says
	/// hold the base passes. Its cuts must be BYTE-IDENTICAL to the whole-volume walk's, for every pass and for each pass
	/// asked alone (the first-paint frame). Real data: the volumes this machine's app has cached (skipped when none are),
	/// as LegacyVolumeExtractionTests does. Synthetic volumes don't pack 120 radials a record, so they prove the fallback:
	/// BasePassTests runs them through TryExtractBasePasses unchanged.
	/// </summary>
	public class TargetedPassUnpackTests(ITestOutputHelper output)
	{
		private static IEnumerable<string> CachedRawVolumes()
		{
			var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
				@"Packages\Anvil_c78sma71wz9qr\LocalCache\Local\Anvil\RadarLevel2\Volumes");
			return Directory.Exists(dir)
				? Directory.GetFiles(dir, "*.raw").OrderByDescending(File.GetLastWriteTime).Take(30)
				: Enumerable.Empty<string>();
		}

		[Fact]
		public void TargetedCuts_AreByteIdenticalToTheWholeVolumeWalk()
		{
			var targetedVolumes = 0;
			foreach (var file in CachedRawVolumes())
			{
				var raw = File.ReadAllBytes(file);
				var site = Path.GetFileName(file)[..4];
				var reference = Level2Format.TryExtractBasePasses(raw, site, allowTargeted: false);
				var sparse = Level2Format.TryDecompressBasePassRecords(raw, site, null, out _, out var records);
				if (sparse is not null) targetedVolumes++;
				output.WriteLine($"{Path.GetFileName(file)}: {reference.Count} passes, targeted {(sparse is null ? "no" : $"{sparse.Count}/{records} records")}");

				var all = Level2Format.TryExtractBasePasses(raw, site);
				AssertSame(reference, all, file);
				foreach (var pass in reference)
				{
					var alone = Level2Format.TryExtractBasePasses(raw, site, onlyPass: pass.Pass);
					AssertSame(new[] { pass }.ToList(), alone, $"{file} #{pass.Pass}");
				}
			}
			output.WriteLine($"targeted on {targetedVolumes} volumes");
		}

		private static void AssertSame(List<(byte[] Data, DateTimeOffset? Time, int Pass)> expected,
			List<(byte[] Data, DateTimeOffset? Time, int Pass)> actual, string what)
		{
			Assert.True(expected.Count == actual.Count, $"{what}: {actual.Count} passes, expected {expected.Count}");
			for (var i = 0; i < expected.Count; i++)
			{
				Assert.Equal(expected[i].Pass, actual[i].Pass);
				Assert.Equal(expected[i].Time, actual[i].Time);
				Assert.True(expected[i].Data.AsSpan().SequenceEqual(actual[i].Data), $"{what}: pass {expected[i].Pass} bytes differ");
			}
		}
	}
}
