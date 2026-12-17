using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Services
{
	/// <summary>
	/// How long the next NowCast site load should take, worked out from this PC's own recent ones
	/// (<see cref="AppSettings.RecentSiteLoadSeconds"/>): the time about 19 in 20 of them beat. The ring round a loading site
	/// key fills over it, so most pictures land before the ring is full, on a fast connection and a slow one alike.
	/// </summary>
	/// <remarks>Not the radar engine: nothing here changes what is downloaded or when.</remarks>
	public static class SiteLoadEstimate
	{
		/// <summary>The estimate until <see cref="NeededLoads"/> loads are known: what 19 in 20 of the first user's 121 logged
		/// live loads beat (2026-12-14 to 17).</summary>
		public const double DefaultSeconds = 4.6;

		/// <summary>How many loads are remembered, newest last, so the estimate follows a changed connection.</summary>
		public const int KeptLoads = 50;

		public const int NeededLoads = 10;

		private const double Share = 0.95;

		// Outside these a ring would be a blink, or stand nearly still.
		private const double ShortestSeconds = 1, LongestSeconds = 20;

		public static double SecondsFor(IReadOnlyList<double> recent)
		{
			if (recent.Count < NeededLoads) return DefaultSeconds;
			var sorted = recent.Order().ToList();
			return Math.Clamp(sorted[(int)Math.Ceiling(sorted.Count * Share) - 1], ShortestSeconds, LongestSeconds);
		}

		/// <summary>A new list with this load added and the oldest dropped. The same loads again for a time that makes no
		/// sense (the clock was changed during the load).</summary>
		public static List<double> Remember(IReadOnlyList<double> recent, double seconds)
		{
			var loads = recent.ToList();
			if (double.IsFinite(seconds) && seconds > 0) loads.Add(Math.Round(seconds, 2));
			return loads.TakeLast(KeptLoads).ToList();
		}
	}
}
