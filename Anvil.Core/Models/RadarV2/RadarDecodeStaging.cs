using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2, cutover phase 3 (docs/radar-cutover-plan.md): WHAT V2 decodes and WHEN, as V1 stages it. Ported
	/// line for line from radar.js (wantedProducts, upgradePriority, trioSettled, maybeArmFullPrefetch), so the scrubber
	/// fills and product switches behave the same once V2's reports drive the loop.
	/// </summary>
	/// <remarks>
	/// <code>
	///   load        reflectivity + the visible panes' products   (first paint: only what is on screen)
	///   prefetch    + velocity and SRV on EVERY frame             (armed by the host right after first paint, Rule 3;
	///                                                              SRV only once the storm motion is known)
	///   second wave + CC, KDP, ZDR, spectrum width                 (once the trio has settled; loops of 12 frames or fewer)
	/// </code>
	/// A frame decodes only what it is missing. Order: the shown frame and the ones after it in play order, then those
	/// behind it; any frame not yet FILLED (reflectivity, velocity and the visible dual-pol products) before all of them.
	/// </remarks>
	public static class RadarDecodeStaging
	{
		/// <summary>radar.js FULL_PREFETCH_MAX_FRAMES: above this many frames the second wave is skipped (memory).</summary>
		public const int FullPrefetchMaxFrames = 12;

		private static readonly string[] Trio = ["reflectivity", "velocity", "srv"];

		/// <summary>
		/// The products every frame should have (radar.js wantedProducts), reflectivity first. A visible SRV pane wants
		/// velocity until the storm motion is known; a visible velocity or SRV pane, or the prefetch, wants both companions.
		/// </summary>
		public static List<string> Wanted(IReadOnlyList<string> visibleProducts, IReadOnlyList<string> knownProducts,
			bool srvMotionReady, bool velocityPrefetch, bool fullPrefetch)
		{
			var shown = visibleProducts.Distinct().ToList();
			if (shown.Count == 0)
				shown.Add("reflectivity");
			var wanted = new List<string> { "reflectivity" };
			foreach (var id in shown)
			{
				if (id == "reflectivity" || !knownProducts.Contains(id))
					continue;
				if (id == "srv" && !srvMotionReady)
					AddOnce(wanted, "velocity");
				else
					AddOnce(wanted, id);
			}
			if (shown.Contains("velocity") || shown.Contains("srv") || velocityPrefetch)
			{
				AddOnce(wanted, "velocity");
				if (srvMotionReady)
					AddOnce(wanted, "srv");
			}
			if (fullPrefetch)
			{
				foreach (var id in knownProducts.Where(p => !Trio.Contains(p)))
					AddOnce(wanted, id);
			}
			return wanted;
		}

		/// <summary>
		/// A frame's place in the decode queue, lowest first (radar.js upgradePriority): the shown frame and those after it
		/// in play order, then those behind it; a frame not yet filled jumps all of them.
		/// </summary>
		public static int Priority(int index, int shownIndex, int frameCount, bool fillBuilt)
		{
			int priority;
			if (shownIndex < 0)
				priority = index;
			else if (index >= shownIndex)
				priority = index - shownIndex;
			else
				priority = shownIndex - index + frameCount;
			if (!fillBuilt)
				priority -= 2 * frameCount;
			return priority;
		}

		/// <summary>
		/// The decodes that may run at once for a higher tilt's frames BEHIND the one on screen. Until that one's file is
		/// here, one decoder is kept for it: the other frames' files can land a moment before it, and each decode takes up to
		/// a second (measured 2026-12-15: the picture waited 0.2 to 0.6 s on 4 of 6 tilt picks).
		/// </summary>
		public static int BehindShown(int decoders, bool isShownAwaited) =>
			isShownAwaited ? Math.Max(1, decoders - 1) : decoders;

		/// <summary>
		/// The trio has settled (radar.js trioSettled): the velocity prefetch is armed, no storm motion is still being worked
		/// out for a loop that has none yet, and every frame has reflectivity and velocity on its CURRENT cut.
		/// </summary>
		/// <param name="builtByFrame">Per frame, the products built on it, or null when it is not decoded yet.</param>
		/// <param name="staleByFrame">Per frame, whether a tilt change has re-cut it and the new cut has not landed.</param>
		public static bool TrioSettled(bool velocityPrefetch, bool motionPending, IReadOnlyList<IReadOnlyCollection<string>?> builtByFrame,
			IReadOnlyList<bool> staleByFrame)
		{
			if (!velocityPrefetch || builtByFrame.Count == 0 || motionPending)
				return false;
			for (var i = 0; i < builtByFrame.Count; i++)
			{
				var stale = i < staleByFrame.Count && staleByFrame[i];
				if (stale || builtByFrame[i] is not { } b || !b.Contains("reflectivity") || !b.Contains("velocity"))
					return false;
			}
			return true;
		}

		private static void AddOnce(List<string> list, string id)
		{
			if (!list.Contains(id))
				list.Add(id);
		}
	}
}
