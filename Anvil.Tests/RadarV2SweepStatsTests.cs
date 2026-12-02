using System.Linq;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar cutover phase 7 (docs/radar-cutover-plan.md): RadarSweepStats, the port of radar-decode.js sweepStats that
	/// V2's frame lines carry, so the diagnostics' partial-sweep and velocity-wedge checks read V2 as they read V1.
	/// </summary>
	public class RadarV2SweepStatsTests
	{
		// A sweep of the given radials (azimuth, carries data), three gates each, every gate holding the given code.
		private static RadarSweep Sweep((float Azimuth, bool HasData)[] radials, ushort code)
		{
			var n = radials.Length;
			const int gates = 3;
			var codes = new ushort[n * gates];
			for (var r = 0; r < n; r++)
			{
				if (!radials[r].HasData) continue;
				for (var g = 0; g < gates; g++) codes[r * gates + g] = code;
			}
			return new RadarSweep("REF", 1, gates, 2125, 250, 2, 66,
				radials.Select(r => r.Azimuth).ToArray(), Enumerable.Repeat(0.5f, n).ToArray(),
				radials.Select(r => r.HasData).ToArray(), Enumerable.Repeat(double.NaN, n).ToArray(),
				Enumerable.Repeat(double.NaN, n).ToArray(), codes);
		}

		[Fact]
		public void A_full_sweep_spans_the_circle_and_counts_its_echo()
		{
			var radials = Enumerable.Range(0, 720).Select(i => (i * 0.5f, true)).ToArray();
			// The last radial is at 359.5: V1's Math.round sends a half up, so the high end and the span both read 360.
			Assert.Equal(new RadarSweepStats(720, 0, 360, 360, 3, 720 * 3), RadarSweepStats.Of(Sweep(radials, 100)));
		}

		[Fact]
		public void Only_radials_with_data_count_so_a_wedge_shows_its_real_span()
		{
			var radials = Enumerable.Range(0, 720).Select(i => (i * 0.5f, i >= 100 && i < 280)).ToArray();
			var stats = RadarSweepStats.Of(Sweep(radials, 100));
			Assert.Equal(180, stats.Radials);
			Assert.Equal(50, stats.AzimuthLow);
			Assert.Equal(140, stats.AzimuthHigh); // 139.5 rounds up
			Assert.Equal(90, stats.Span);         // 139.5 - 50 = 89.5, rounds up
		}

		[Fact]
		public void Below_threshold_and_range_folded_gates_are_not_echo()
		{
			var radials = new[] { (10f, true), (20f, true) };
			Assert.Equal(0, RadarSweepStats.Of(Sweep(radials, 0)).Echo);
			Assert.Equal(0, RadarSweepStats.Of(Sweep(radials, 1)).Echo);
			Assert.Equal(6, RadarSweepStats.Of(Sweep(radials, 2)).Echo);
		}

		[Fact]
		public void No_sweep_or_no_radial_with_data_is_all_zero_as_in_V1()
		{
			Assert.Equal(RadarSweepStats.None, RadarSweepStats.Of(null));
			Assert.Equal(RadarSweepStats.None, RadarSweepStats.Of(Sweep(new[] { (10f, false) }, 100)));
		}
	}
}
