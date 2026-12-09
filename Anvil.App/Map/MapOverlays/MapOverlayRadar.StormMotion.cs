// ===== THE RADAR'S STORM MOTION (engine V2; cutover phase 1 built it, phase 5 uses it) =====
//
// docs/radar-cutover-plan.md. While V2 is the radar engine it does the page's storm-motion jobs (radar.js
// computeStormMotionForVolume, applyExternalMotion, publishAutoMotion):
//
// - LOCAL: when V1 asks for the loop's own motion (MapService.ComputeStormMotionAsync, mirrored as
//   MapRadarMirror.StormMotionTilts), V2 computes it from the same cached tilt files with RadarStormMotion (decodeVwp
//   ported line for line). Once per volume: a repeat ask for the same volume only republishes; a result for a loop that
//   has since moved on is dropped, as radar.js drops by vwpGen.
// - EXTERNAL: a motion V1 hands over (MapService.SetStormMotionAsync: NVW, tracked cells; MapRadarMirror.ExternalStormMotion)
//   is taken as it is and echoed.
// - Either way the answer becomes the loop's motion (MapRadarMirror.SetStormMotion, which SRV subtracts) and goes to V1
//   (RadarViewModel.SetAutoStormMotion, the Settings readout), exactly as the page's radarStormMotion did. The last one
//   ASKED FOR wins: an external motion handed over while a local one is still being worked out drops that result (V1
//   never asks for both in one loop; radar.js would let the late local result win, which this does not copy).
//
// Each local result also writes `v2` / `vwp` to the radar diagnostics: the motion, its tier, depth, cuts and per-cut
// detail, and how long it took.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;

namespace Anvil.Map.MapOverlays
{
	public sealed partial class MapOverlayRadar
	{
		// The volume (its first tilt URL) V2 computed or is computing the motion for, in this loop ("external" once an
		// external motion was taken, so the next ask computes again, as radar.js stamps _autoMotionKey).
		private string? _stormMotionKey;
		private (int Loop, RadarStormMotionResult Result)? _stormMotion;

		private void ResetStormMotion()
		{
			_stormMotionKey = null;
			_stormMotion = null;
		}

		private async Task ComputeStormMotionAsync()
		{
			if (_radar is not { } radar || !_drives) return;
			var urls = radar.StormMotionTilts;
			if (urls.Count == 0) return;
			if (urls[0] == _stormMotionKey)
			{
				// Asked again for the same volume: republish once it is in (radar.js "vwp cached (republish)"); while it is
				// still being worked out, the answer will publish itself.
				if (_stormMotion is { } done && done.Loop == radar.Loop) PublishStormMotion(done.Result);
				return;
			}
			_stormMotionKey = urls[0];
			_stormMotion = null;
			var loop = radar.Loop;
			try
			{
				var paths = urls.Select(RadarPath).ToList();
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
				if (radar.Loop != loop || !_drives || _stormMotionKey != urls[0]) return;
				_stormMotion = (loop, result);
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
				PublishStormMotion(result);
			}
			catch (Exception ex)
			{
				// Fire-and-forget: anything left uncaught here would vanish unseen. The key is let go so a repeat ask tries
				// again (radar.js onVwpError clears its in-flight mark).
				if (_stormMotionKey == urls[0]) _stormMotionKey = null;
				_logger.LogWarning(ex, "Radar V2 could not compute the storm motion");
			}
		}

		// The loop's own motion (or that there is none to trust) becomes SRV's, and V1's readout (radar.js publishAutoMotion).
		private void PublishStormMotion(RadarStormMotionResult result)
		{
			if (_radar is not { } radar) return;
			radar.SetStormMotion(result.SpeedMs, result.DirectionDeg, result.Insufficient);
			_viewModel.Radar.SetAutoStormMotion(result.SpeedMs, result.DirectionDeg, result.Source, result.Insufficient, result.Why, tier: null);
		}

		// V1 handed over a motion from outside the radar (radar.js setStormMotion, then applyExternalMotion): taken and echoed.
		private void ApplyExternalStormMotion()
		{
			if (_radar is not { ExternalStormMotion: { } m } radar || !_drives) return;
			_stormMotionKey = "external";
			_stormMotion = null;
			var source = string.IsNullOrEmpty(m.Source) ? "NVW" : m.Source;
			radar.SetStormMotion(m.SpeedMs, m.DirectionDeg, insufficient: false);
			_viewModel.Radar.SetAutoStormMotion(m.SpeedMs, m.DirectionDeg, source, insufficient: false, why: null, tier: m.Tier);
		}
	}
}
