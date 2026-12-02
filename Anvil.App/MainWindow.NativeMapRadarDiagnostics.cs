// ===== NATIVE-MAP (bolt-on) radar, RADAR ENGINE V2 cutover phase 7, 2026-12-02: V2's DIAGNOSTICS LINES =====
//
// docs/radar-cutover-plan.md phase 7. While V2 is the radar engine the page decodes nothing, so its radarFrame and
// radarMemory messages stop. V2 writes their counterparts to the same radar diagnostics file, so the months-long data
// collection and everything that reads it (the run's .md report, the Dev site sweep, tools/perf_compare.py) carry on:
//
//     line                     when                                         read by
//     sub v2, cat frame        every decode V2 finishes (or fails)          RadarDiagnostics.V2Frame: the same suspect
//                                                                           checks, quarantine, report table and run numbers
//                                                                           as the page's frame line; perf_compare's decode
//                                                                           stats (its detail sits under "v2", V1's under "js")
//     sub v2, cat memory       after each decode lands and when frames go,  perf_compare's memory stats (V1's field names)
//                              only when a count or size moved
//
// The page's radarRender (WebGL errors, blank frames, lost contexts) has no V2 counterpart: NativeMaps draws through
// Direct3D, and its failures reach the app log. radarLog (radar.js's free-form lines) is replaced by V2's own `v2` lines
// (stage, vwp) beside V1's C# lines, which never stopped.

using System;
using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Anvil.Services;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// What one V2 decode measured, for its frame line. WaitMs: queued before a thread took it; ReadMs: the file read;
		// DecodeMs: parse and every product (ProductMs, each product's share).
		private sealed record NativeRadarDecodeMeasure(long Bytes, double WaitMs, double ReadMs, double DecodeMs,
			IReadOnlyDictionary<string, int> ProductMs, RadarSweepStats Reflectivity, RadarSweepStats? Velocity, string? Dealias,
			double? VelocityNyquist, IReadOnlyList<int> Elevations, int? DopplerCut);

		// Each decoded file's reflectivity stats, so a later decode without reflectivity still reports them.
		private readonly Dictionary<string, RadarSweepStats> _nativeRadarReflStats = new();

		// The last memory line's counts and sizes: a line is written only when one of them moved (radar.js sampleMemory).
		private string? _nativeRadarMemoryKey;

		// From DecodeNativeRadarFrameAsync, on the UI thread, whether or not the decode worked. RoundMs: asked to landed.
		private void LogNativeRadarFrame(string url, List<RadarProduct> products, NativeRadarDecodeMeasure? measure,
			Exception? failure, double roundMs)
		{
			if (!_nativeRadarDrives) return;
			var index = IndexOfNativeRadarFrame(url);
			if (index < 0) return; // the loop has moved on; radar.js drops such a result before it posts
			if (measure is not null) _nativeRadarReflStats[url] = measure.Reflectivity;
			var detail = new Dictionary<string, object?>
			{
				["file"] = System.IO.Path.GetFileName(url),
				["products"] = string.Join(",", products.Select(p => p.Id)),
				["roundMs"] = Math.Round(roundMs),
				["decoded"] = _nativeRadarFrames.Count,
				["total"] = _nativeRadarMirror?.Frames.Count,
				["cf"] = _nativeRadarMirror?.ShownIndex,
			};
			if (failure is not null || measure is null)
			{
				detail["error"] = failure is null ? "no result" : failure.GetType().Name + ": " + failure.Message;
				RadarDiagnostics.V2Frame(index, empty: true, RadarSweepStats.None, null, null, 0, detail);
				return;
			}
			detail["bytes"] = measure.Bytes;
			detail["waitMs"] = Math.Round(measure.WaitMs);
			detail["fetchMs"] = Math.Round(measure.ReadMs); // perf_compare's name for the volume read (V1: fetchMs)
			detail["decodeMs"] = Math.Round(measure.DecodeMs);
			detail["productMs"] = measure.ProductMs;
			detail["elevList"] = string.Join(",", measure.Elevations);
			detail["velElev"] = measure.DopplerCut ?? -1;
			detail["reflStats"] = NativeRadarSweepDetail(measure.Reflectivity);
			if (measure.Velocity is { } velocity) detail["velStats"] = NativeRadarSweepDetail(velocity);
			if (measure.VelocityNyquist is { } nyquist) detail["velNyq"] = Math.Round(nyquist, 1);
			if (measure.Dealias is { } dealias) detail["dealias"] = dealias;
			// Empty as V1 means it: the file held no reflectivity at all.
			var empty = measure.Reflectivity.Radials == 0;
			RadarDiagnostics.V2Frame(index, empty, measure.Reflectivity, measure.Velocity, measure.Dealias, Math.Round(measure.DecodeMs), detail);
		}

		// V1's reflStats / velStats shape (radar-decode.js sweepStats), plus the echo gate count.
		private static Dictionary<string, int> NativeRadarSweepDetail(RadarSweepStats s) => new()
		{
			["rad"] = s.Radials,
			["azLo"] = s.AzimuthLow,
			["azHi"] = s.AzimuthHigh,
			["span"] = s.Span,
			["gates"] = s.Gates,
			["echo"] = s.Echo,
		};

		// What V2 holds for the loop, as the page's radarMemory reports its own: frames in the loop, frames decoded, images
		// and Inspect grids held, their megabytes, and the .NET heap (the page reported the JavaScript heap).
		private void LogNativeRadarMemory()
		{
			const double Mb = 1024 * 1024;
			var images = _nativeRadarFrames.Values.SelectMany(f => f.Values).OfType<NativeMaps.Core.Styles.MapImage>().ToList();
			var grids = _nativeRadarValues.Values.SelectMany(f => f.Values).OfType<RadarInspectGrid>().ToList();
			// Image codes are a byte a cell; a mesh (shared by every image on the same polar grid) holds a point (two
			// doubles), an image coordinate (two floats) per point and a uint per index.
			long imageBytes = images.Sum(i => (long)i.Codes.Length);
			long meshBytes = _nativeRadarMeshes.Values.Where(m => m.IsValueCreated)
				.Sum(m => (long)m.Value.Points.Count * 24 + (long)m.Value.Indices.Count * 4);
			long gridBytes = grids.Sum(g => (long)g.Values.Length * sizeof(short));
			var geomMb = (int)Math.Round((imageBytes + meshBytes) / Mb);
			var gridMb = (int)Math.Round(gridBytes / Mb);
			var retainedMb = (int)Math.Round((imageBytes + meshBytes + gridBytes) / Mb);
			var frames = _nativeRadarMirror?.Frames.Count ?? 0;
			var key = $"{frames}/{_nativeRadarFrames.Count}/{images.Count}/{grids.Count}/{retainedMb}";
			if (key == _nativeRadarMemoryKey) return;
			_nativeRadarMemoryKey = key;
			var heap = GC.GetGCMemoryInfo();
			RadarDiagnostics.Log("v2", "memory",
				("frames", frames), ("cached", _nativeRadarFrames.Count),
				("geoms", images.Count), ("grids", grids.Count),
				("geomMb", geomMb), ("gridMb", gridMb), ("retainedMb", retainedMb),
				("meshes", _nativeRadarMeshes.Count),
				("heapMb", (int)Math.Round(heap.HeapSizeBytes / Mb)),
				("heapTotalMb", (int)Math.Round(heap.TotalCommittedBytes / Mb)),
				("heapLimitMb", (int)Math.Round(heap.TotalAvailableMemoryBytes / Mb)));
		}
	}
}
