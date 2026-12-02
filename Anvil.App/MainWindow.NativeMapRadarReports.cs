// ===== NATIVE-MAP (bolt-on) radar, RADAR ENGINE V2 cutover phase 5, 2026-12-02: V2 REPORTS to V1 =====
//
// docs/radar-cutover-plan.md phase 5. While the native map shows, the page is no radar engine (MapService.RadarOnPage is
// false, WebMessageRouter.RadarFromPage is false): V2 decodes alone and makes every report V1's loop runs on, through the
// same public RadarViewModel methods the page's messages call:
//
//     report           when                                                              to
//     frame ready      every decode V2 lands (as radar.js applyFrameResult, upgrades too)  RadarViewModel.OnRadarFrameReady
//     build progress   right after each frame ready, and on any loop / pane / decode change  RadarViewModel.SetBuildProgress
//     painted          the watched index, once a newer decode of it has been drawn         RadarViewModel.OnRadarPainted
//     reach            the shown frame's reflectivity and velocity reach; 0 on a new loop   MapScopeMirror.SetReach
//     legend table     once V2 takes over (the page's radarRamps passes too: the same one)  RadarViewModel.SetAllRamps
//     storm motion     MainWindow.NativeMapStormMotion.cs
//     Inspect value    MainWindow.NativeMapInspect.cs
//
// Phase 2 built these as a SHADOW beside the page's (RadarReportShadow, which logged where they differed); they now drive.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Styles;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// V2 is the radar engine: from StartNativeRadar to StopNativeRadar. Every report checks it, so one queued before
		// the switch back never lands after the page has taken over.
		private bool _nativeRadarDrives;

		// Each decoded frame file's reach (reflectivity, velocity) in metres.
		private readonly Dictionary<string, (double Refl, double Vel)> _nativeRadarReach = new();

		// The paint report (radar.js PAINT REPORT): every decode V2 lands stamps its index with a rising version; a watch
		// remembers the version it was armed over and reports once a newer one at that index has been drawn.
		private readonly Dictionary<int, int> _nativeRadarFrameVersion = new();
		private int _nativeRadarVersionSeq;
		private (int Index, int Version)? _nativeRadarPaintWatch;
		private NativeMapView? _nativeRadarRenderedView;
		private bool _nativeRadarProgressQueued;

		// From OnNativeRadarChanged, before its own handling.
		private void OnNativeRadarReportsChanged(string? property)
		{
			if (_nativeRadarMirror is not { } radar || !_nativeRadarDrives) return;
			switch (property)
			{
				case nameof(MapRadarMirror.Loop):
					ResetNativeRadarReports();
					// A new loop (or none) takes the rings down until its first frame lands (radar-scope.js clear posts 0).
					_nativeScopeMirror?.SetReach(0, 0, 0, 0);
					break;
				case nameof(MapRadarMirror.PaintWatch):
					// Armed over the version the index holds now (radar.js watchPaint). Cleared only with the loop.
					if (radar.PaintWatch is not { } watch) break;
					_nativeRadarPaintWatch = (watch.Index, _nativeRadarFrameVersion.GetValueOrDefault(watch.Index));
					break;
				case nameof(MapRadarMirror.ShownUrl):
					ReportNativeRadarReach();
					break;
			}
			QueueNativeRadarProgress();
		}

		// A new loop, or V2 stopped: the bookkeeping starts again.
		private void ResetNativeRadarReports()
		{
			_nativeRadarReach.Clear();
			_nativeRadarFrameVersion.Clear();
			_nativeRadarPaintWatch = null;
		}

		// From StartNativeRadar: V2 takes the radar over from the page.
		private void StartNativeRadarReports(NativeMapView view)
		{
			StopNativeRadarReports();
			_nativeRadarDrives = true;
			_router.RadarFromPage = false;
			if (_mapService is MapService service) _ = SetNativeRadarOnPageAsync(service, onPage: false, paintWatch: null);
			_nativeRadarRenderedView = view;
			view.Rendered += OnNativeRadarRendered;
			if (_nativeRadarRamps?.Value is { } colours)
				ViewModel.Radar.SetAllRamps(RadarRamps.Legend(colours.Ramps));
			QueueNativeRadarProgress();
		}

		// From StopNativeRadar: the page takes the radar back, told the whole loop again (with the paint watch V2 had armed
		// and not yet reported, so a live frame arriving across the switch still completes).
		private void StopNativeRadarReports()
		{
			if (_nativeRadarRenderedView is { } old)
				old.Rendered -= OnNativeRadarRendered;
			_nativeRadarRenderedView = null;
			if (_nativeRadarDrives)
			{
				var watch = _nativeRadarPaintWatch?.Index;
				_nativeRadarDrives = false;
				_router.RadarFromPage = true;
				if (_mapService is MapService service) _ = SetNativeRadarOnPageAsync(service, onPage: true, watch);
			}
			ResetNativeRadarReports();
		}

		private async Task SetNativeRadarOnPageAsync(MapService service, bool onPage, int? paintWatch)
		{
			try
			{
				await service.SetRadarOnPageAsync(onPage, paintWatch);
				_logger.LogInformation("Radar engine: {Engine}", onPage ? "the page (V1 decode)" : "V2 (native map)");
			}
			catch (Exception ex)
			{
				// Fire-and-forget (and possible while the window closes): anything left uncaught here would vanish unseen.
				_logger.LogWarning(ex, "Radar engine switch: could not hand the radar {Direction} the page", onPage ? "to" : "from");
			}
		}

		// From DecodeNativeRadarFrameAsync, once a decode is kept: its frame-ready report (then the progress, as radar.js
		// posts the pair), its version, its reach.
		private void OnNativeRadarFrameDecoded(string url, IReadOnlyDictionary<string, MapImage?> images, (double Refl, double Vel)? reach)
		{
			if (!_nativeRadarDrives) return;
			if (reach is { } r) _nativeRadarReach[url] = r;
			var index = IndexOfNativeRadarFrame(url);
			if (index >= 0)
			{
				_nativeRadarFrameVersion[index] = ++_nativeRadarVersionSeq;
				ViewModel.Radar.OnRadarFrameReady(index, images.Values.Any(image => image is not null));
			}
			if (url == _nativeRadarMirror?.ShownUrl) ReportNativeRadarReach();
			ReportNativeRadarProgress();
		}

		// The watched frame's newer decode is on screen once the view has drawn with it shown (an empty frame counts).
		private void OnNativeRadarRendered(object? sender, EventArgs e)
		{
			if (!_nativeRadarDrives || _nativeRadarPaintWatch is not { } watch || _nativeRadarMirror is not { } radar) return;
			if (radar.ShownIndex != watch.Index || _nativeRadarFrameVersion.GetValueOrDefault(watch.Index) <= watch.Version) return;
			_nativeRadarPaintWatch = null;
			ViewModel.Radar.OnRadarPainted(watch.Index);
		}

		// The rings follow the shown frame once it is decoded; until then they stay where they are (radar.js syncScope).
		private void ReportNativeRadarReach()
		{
			if (_nativeRadarMirror is { ShownUrl: { } url, Site: { } site } && _nativeRadarReach.TryGetValue(url, out var reach))
			{
				// radar-scope.js postReach: no reflectivity reach, no site.
				var (lat, lon) = reach.Refl > 0 ? site : (0d, 0d);
				_nativeScopeMirror?.SetReach(reach.Refl, reach.Vel, lat, lon);
			}
		}

		// Many changes in one go (a remap, a decode and a product switch) make one report, worked out once they settle.
		private void QueueNativeRadarProgress()
		{
			if (_nativeRadarProgressQueued || !_nativeRadarDrives) return;
			_nativeRadarProgressQueued = true;
			DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
			{
				_nativeRadarProgressQueued = false;
				ReportNativeRadarProgress();
			});
		}

		// V2's readiness by V1's definitions (RadarBuildProgress = radar.js postBuildProgress) over what V2 has built per
		// frame and the visible panes, plus which frames are decoding now (the loading screen's build cells).
		private void ReportNativeRadarProgress()
		{
			if (_nativeRadarMirror is not { } radar || !_nativeRadarDrives) return;
			var (built, stale) = NativeRadarBuiltByFrame();
			var (count, activeReady, fillBuilt) = RadarBuildProgress.Compute(built, stale, VisibleNativeRadarProducts(), radar.StormMotion is not null);
			var decoding = new bool[radar.Frames.Count];
			for (var i = 0; i < decoding.Length; i++)
				decoding[i] = radar.Frames[i] is { } url && _nativeRadarDecoding.Contains(url);
			ViewModel.Radar.SetBuildProgress(count, radar.Frames.Count, activeReady, fillBuilt, decoding);
		}
	}
}
