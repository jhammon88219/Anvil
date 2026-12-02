using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2, cutover phase 2 (docs/radar-cutover-plan.md): V1's readiness report, radar.js postBuildProgress and
	/// isFillBuilt ported line for line, so V2 can say the same thing about what IT has built.
	/// </summary>
	/// <remarks>
	/// <para><b>activeReady</b> (playback holds at the built frontier): every visible pane's product is built on that frame.
	/// Reflectivity counts as always built, and an SRV pane counts as VELOCITY until the loop's storm motion is known (what
	/// is on screen meanwhile). So with only reflectivity showing, a frame not decoded yet still reads ready.</para>
	/// <para><b>fillBuilt</b> (the scrubber fill): reflectivity and velocity built, plus every visible product that is not
	/// one of the trio. SRV is never part of it.</para>
	/// <para>A STALE frame (a tilt change has re-cut it, and the new cut has not landed) reads not ready in both.</para>
	/// </remarks>
	public static class RadarBuildProgress
	{
		/// <summary>The report for every frame.</summary>
		/// <param name="builtByFrame">Per frame, the product ids built on it, or null when it is not decoded yet.</param>
		/// <param name="staleByFrame">Per frame, whether it is stale (shorter lists read as not stale).</param>
		/// <param name="visibleProducts">Each visible pane's product id (repeats are fine).</param>
		/// <param name="srvMotionReady">Whether the loop's storm motion is known (radar.js srvMotionReady).</param>
		public static (int Built, bool[] ActiveReady, bool[] FillBuilt) Compute(IReadOnlyList<IReadOnlyCollection<string>?> builtByFrame,
			IReadOnlyList<bool> staleByFrame, IReadOnlyList<string> visibleProducts, bool srvMotionReady)
		{
			var shown = visibleProducts.Distinct().ToList();
			if (shown.Count == 0)
				shown.Add("reflectivity");
			var gates = new List<string>();
			foreach (var product in shown)
			{
				var gate = product == "srv" && !srvMotionReady ? "velocity" : product;
				if (gate != "reflectivity" && !gates.Contains(gate))
					gates.Add(gate);
			}
			var fillExtra = shown.Where(p => p is not ("reflectivity" or "velocity" or "srv")).ToList();
			var total = builtByFrame.Count;
			var activeReady = new bool[total];
			var fillBuilt = new bool[total];
			var built = 0;
			for (var i = 0; i < total; i++)
			{
				var stale = i < staleByFrame.Count && staleByFrame[i];
				var b = stale ? null : builtByFrame[i];
				var ready = !stale;
				for (var g = 0; ready && g < gates.Count; g++)
					ready = b is not null && b.Contains(gates[g]);
				activeReady[i] = ready;
				if (ready)
					built++;
				fillBuilt[i] = b is not null && b.Contains("reflectivity") && b.Contains("velocity") && fillExtra.All(b.Contains);
			}
			return (built, activeReady, fillBuilt);
		}
	}
}
