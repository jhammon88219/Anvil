using System;
using System.Diagnostics;
using Windows.Foundation;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// DEV-ONLY: times a control's FIRST layout and logs it as radar diag "ui part.measure" (pane-build hunt,
	/// 2026-12-03). The pane-level "pane.build" and per-section "section.measure" lines left ~140 ms of the NowCast
	/// pane's first layout unaccounted for (the header, its tiles, the activity row); a control that overrides
	/// MeasureOverride hands its first pass through here so a run names the costly part. Times nest: a parent's
	/// figure includes its children's. Remove with the rest of the freeze-hunt timing.
	/// </summary>
	internal static class PartMeasureProbe
	{
		public static Size First(ref bool measured, string part, Func<Size> measure, (string Key, object? Value) extra = default)
		{
			if (measured) return measure();
			measured = true;
			var started = Stopwatch.GetTimestamp();
			var size = measure();
			var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
			if (extra.Key is null)
			{
				Anvil.Services.RadarDiagnostics.Log("ui", "part.measure", ("part", part), ("ms", Math.Round(ms, 1)));
			}
			else
			{
				Anvil.Services.RadarDiagnostics.Log("ui", "part.measure", ("part", part), ("ms", Math.Round(ms, 1)), extra);
			}
			return size;
		}

		/// <summary>Times a control's construction (its XAML parse, children included) as "ui part.build".</summary>
		public static void Built(string part, long startedTimestamp) =>
			Anvil.Services.RadarDiagnostics.Log("ui", "part.build", ("part", part),
				("ms", Math.Round(Stopwatch.GetElapsedTime(startedTimestamp).TotalMilliseconds, 1)));
	}
}
