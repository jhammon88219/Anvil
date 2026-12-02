using System;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2, diagnostics (docs/radar-cutover-plan.md phase 7): how much of the circle a sweep covers, ported
	/// from radar-decode.js sweepStats so V2's frame lines read like V1's. A full sweep spans about 360 degrees; a partial
	/// or in-progress cut shows a small span (the "quarter circle" wedge), the quickest way to spot a broken frame.
	/// </summary>
	/// <param name="Radials">Radials that carry the moment.</param>
	/// <param name="AzimuthLow">The smallest of their azimuths, rounded.</param>
	/// <param name="AzimuthHigh">The largest, rounded.</param>
	/// <param name="Span">Largest minus smallest, rounded (V1 rounds the difference, not the two ends).</param>
	/// <param name="Gates">Gates per radial (V1: the first radial with data's length).</param>
	/// <param name="Echo">
	/// Gates with a value (code 2 and up: not below threshold, not range folded). V2's stand-in for V1's triangle counts
	/// (tris / velTris), which only ever say whether there is echo and roughly how much.
	/// </param>
	public sealed record RadarSweepStats(int Radials, int AzimuthLow, int AzimuthHigh, int Span, int Gates, int Echo)
	{
		/// <summary>No sweep, or one with no radial carrying the moment (V1's all-zero stats).</summary>
		public static readonly RadarSweepStats None = new(0, 0, 0, 0, 0, 0);

		public static RadarSweepStats Of(RadarSweep? sweep)
		{
			if (sweep is null) return None;
			int radials = 0, echo = 0;
			var low = double.PositiveInfinity;
			var high = double.NegativeInfinity;
			for (var r = 0; r < sweep.Radials; r++)
			{
				if (!sweep.HasData[r]) continue;
				radials++;
				var azimuth = sweep.Azimuths[r];
				if (azimuth < low) low = azimuth;
				if (azimuth > high) high = azimuth;
				var start = r * sweep.Gates;
				for (var g = 0; g < sweep.Gates; g++)
				{
					if (sweep.Codes[start + g] >= 2) echo++;
				}
			}
			if (radials == 0) return None;
			return new RadarSweepStats(radials, JsRound(low), JsRound(high), JsRound(high - low), sweep.Gates, echo);
		}

		// JavaScript's Math.round: halves go up (C#'s Math.Round sends them to the even number).
		private static int JsRound(double value) => (int)Math.Floor(value + 0.5);
	}
}
