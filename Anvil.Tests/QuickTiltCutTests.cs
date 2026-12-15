using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The fast cut of one tilt out of a whole volume must give the SAME BYTES as the walk it stands in for. The volume here
	/// is synthetic radials behind a real Message 5 (VCP 212), because the fast cut finds its way by the radar's own plan.
	/// </summary>
	public class QuickTiltCutTests
	{
		private const string Site = SyntheticVolume.DefaultIcao;

		private static byte[] Metadata() =>
			File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "level2-msg5-vcp212.bin"))[24..];

		private static List<(double angle, int waveform)> Cuts()
		{
			Assert.True(Level2Format.TryReadElevationTable(new List<(byte[], int)> { (Metadata(), 0) }, out var cuts));
			return cuts;
		}

		// `upTo` cuts of the plan. A split pair is a reflectivity cut, then a velocity cut at the same angle. `records` = how
		// many records a cut has: the fast cut guesses 6 below 1.7 degrees and 3 above, and must not depend on it.
		private static byte[] Volume(int upTo, Func<int, int>? records = null)
		{
			var cuts = Cuts();
			var blocks = new List<byte[]> { Metadata() };
			for (var c = 0; c < upTo; c++)
			{
				var isFirstOfPair = c + 1 < cuts.Count && cuts[c + 1].angle == cuts[c].angle;
				var isSecondOfPair = c > 0 && cuts[c - 1].angle == cuts[c].angle;
				for (var r = 0; r < (records?.Invoke(c) ?? (cuts[c].angle < 1.7 ? 6 : 3)); r++)
				{
					blocks.Add(SyntheticVolume.Radial(c + 1, (float)cuts[c].angle, $"{(char)('a' + c)}{(char)('a' + r)}zz",
						reflectivity: !isSecondOfPair, velocity: !isFirstOfPair, azimuth: r * 60));
				}
			}
			return SyntheticVolume.Volume(blocks.ToArray());
		}

		// What the fast cut itself answered: "Unsure" would be hidden by the fallback to the walk.
		private static string QuickAnswer(byte[] volume, float angle)
		{
			var method = typeof(Level2Format).GetMethod("TryQuickTiltCut", BindingFlags.NonPublic | BindingFlags.Static)!;
			return method.Invoke(null, new object?[] { volume, Site, angle, null, false })!.ToString()!;
		}

		public static IEnumerable<object[]> Shapes() => new[] { "as planned", "long cuts", "single records", "uneven" }.Select(s => new object[] { s });

		[Theory]
		[MemberData(nameof(Shapes))]
		public void Every_tilt_is_byte_identical_to_the_walks(string shape)
		{
			var volume = Volume(Cuts().Count, shape switch
			{
				"long cuts" => _ => 9,
				"single records" => _ => 1,
				"uneven" => c => 1 + c * 5 % 7,
				_ => null,
			});
			foreach (var angle in Cuts().Select(c => (float)c.angle).Distinct())
			{
				Assert.Equal("Found", QuickAnswer(volume, angle));
				var quick = Level2Format.TryExtractTiltByAngle(volume, Site, angle, out _);
				Assert.NotNull(quick);
				Assert.Equal(Level2Format.WalkForTiltByAngle(volume, Site, angle, out _), quick);
			}
		}

		[Fact]
		public void A_tilt_above_where_the_scan_ended_is_absent()
		{
			var volume = Volume(12); // AVSET: the plan goes on to 19.5 degrees
			Assert.Equal("NotScanned", QuickAnswer(volume, 19.51f));
			Assert.Null(Level2Format.TryExtractTiltByAngle(volume, Site, 19.51f, out _));
		}
	}
}
