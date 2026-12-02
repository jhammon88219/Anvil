// ===== NATIVE-MAP (bolt-on), RADAR CUTOVER phase 1, 2026-12-01: V2's own storm motion, in SHADOW =====
//
// docs/radar-cutover-plan.md. When V1 asks the page for the loop's local storm motion (MapService.ComputeStormMotionAsync,
// mirrored as MapRadarMirror.StormMotionTilts), V2 computes it too, from the same cached tilt files, with
// RadarStormMotion (decodeVwp ported line for line). NOTHING USES V2's ANSWER YET: SRV still subtracts the page's motion.
// Two diagnostics lines say how it went:
//
//     v2 / vwp          V2's result: the motion, its tier, depth, cuts and per-cut detail, and how long it took
//     v2 / vwp.compare  V2's result beside the page's for the same loop, and whether they agree
//
// The page computes once per volume (radar.js computeStormMotionForVolume: a repeat request for the same newest volume
// only republishes), and so does V2. A result for a loop that has since moved on is dropped, as radar.js drops by vwpGen.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// The volume (its first tilt URL) V2 computed or is computing the motion for, in this loop.
		private string? _nativeStormMotionKey;
		private (int Loop, RadarStormMotionResult Result)? _nativeStormMotionV2;
		private (int Loop, double SpeedMs, double DirectionDeg, bool Insufficient, string? Source)? _nativeStormMotionPage;

		private void ResetNativeStormMotion()
		{
			_nativeStormMotionKey = null;
			_nativeStormMotionV2 = null;
			_nativeStormMotionPage = null;
		}

		private async Task ComputeNativeStormMotionAsync()
		{
			if (_nativeRadarMirror is not { } radar || NativeMapHost.View is null) return;
			var urls = radar.StormMotionTilts;
			if (urls.Count == 0 || urls[0] == _nativeStormMotionKey) return;
			_nativeStormMotionKey = urls[0];
			var loop = radar.Loop;
			try
			{
				var paths = urls.Select(NativeRadarPath).ToList();
				var clock = Stopwatch.StartNew();
				var (result, unread) = await Task.Run(() =>
				{
					// A file that cannot be read is left out, as a tilt that will not decode is (decodeVwp's per-buffer catch).
					var files = new List<byte[]>();
					var missing = 0;
					foreach (var path in paths)
					{
						try { files.Add(File.ReadAllBytes(path)); }
						catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { missing++; }
					}
					return (RadarStormMotion.Compute(files), missing);
				});
				clock.Stop();
				if (radar.Loop != loop) return;
				_nativeStormMotionV2 = (loop, result);
				RadarDiagnostics.Log("v2", "vwp",
					("vol", Path.GetFileName(urls[0])),
					("tilts", urls.Count),
					("unread", unread),
					("ms", (int)clock.ElapsedMilliseconds),
					("insufficient", result.Insufficient),
					("speedMs", Math.Round(result.SpeedMs, 3)),
					("dirDeg", Math.Round(result.DirectionDeg, 2)),
					("source", result.Source),
					("why", result.Why),
					("layers", result.Layers),
					("topM", result.TopM),
					("cuts", result.Cuts),
					("rings", result.Rings),
					("detail", string.Join(" ", result.Detail)));
				CompareNativeStormMotion();
			}
			catch (Exception ex)
			{
				// Fire-and-forget: anything left uncaught here would vanish unseen.
				_logger.LogWarning(ex, "Radar V2 could not compute the storm motion");
			}
		}

		// The sources the page's own VAD names its answer by (radar-decode.js decodeVwp, RadarStormMotion.Source). Any other
		// source ("Tracked cells", "NVW", ...) is an external motion the host handed the page (radar.js applyExternalMotion),
		// which V2's VAD does not compute, so it is not compared. The host only hands one over when it has a motion, so an
		// insufficient report is always the page's own.
		private static readonly HashSet<string> PageVadSources = new(StringComparer.Ordinal) { "Bunkers R", "Mean wind" };

		// The page reported the loop's motion (its own VAD, or an external one it echoes). Only its own VAD is kept for the
		// comparison: an external motion arriving after it must not replace it.
		private void OnPageStormMotion(double speedMs, double directionDeg, bool insufficient, string? source)
		{
			if (_nativeRadarMirror is not { } radar) return;
			if (!insufficient && (source is null || !PageVadSources.Contains(source)))
			{
				RadarDiagnostics.Log("v2", "vwp.skip", ("source", source), ("why", "external motion, not the page's own VAD"));
				return;
			}
			_nativeStormMotionPage = (radar.Loop, speedMs, directionDeg, insufficient, source);
			CompareNativeStormMotion();
		}

		// Both answers in for the same loop: log them side by side. They should agree exactly (same files, same code); the
		// tolerance only allows for the last bits of a sine or an arctangent.
		private void CompareNativeStormMotion()
		{
			if (_nativeStormMotionV2 is not { } v2 || _nativeStormMotionPage is not { } page || v2.Loop != page.Loop) return;
			var r = v2.Result;
			var dirGap = Math.Abs(((r.DirectionDeg - page.DirectionDeg) % 360 + 540) % 360 - 180);
			var agree = r.Insufficient == page.Insufficient
				&& (r.Insufficient || (Math.Abs(r.SpeedMs - page.SpeedMs) < 1e-6 && dirGap < 1e-6 && r.Source == page.Source));
			RadarDiagnostics.Log("v2", "vwp.compare",
				("agree", agree),
				("v1", page.Insufficient ? "insufficient" : $"{page.SpeedMs:F3} m/s {page.DirectionDeg:F2} deg {page.Source}"),
				("v2", r.Insufficient ? "insufficient" : $"{r.SpeedMs:F3} m/s {r.DirectionDeg:F2} deg {r.Source}"));
		}
	}
}
