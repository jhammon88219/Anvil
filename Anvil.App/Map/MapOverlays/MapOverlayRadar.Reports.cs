// ===== THE RADAR'S REPORTS (cutover phase 5, 2026-12-02; the only radar engine since V1's page was archived 2026-12-04) =====
//
// docs/radar-cutover-plan.md phase 5. V2 decodes alone and makes every report the radar loop (RadarViewModel, still V1's
// fenced loop code) runs on, through the same public RadarViewModel methods the page's messages used to call:
//
//     report           when                                                              to
//     frame ready      every decode V2 lands (as radar.js applyFrameResult, upgrades too)  RadarViewModel.OnRadarFrameReady
//     build progress   right after each frame ready, and on any loop / pane / decode change  RadarViewModel.SetBuildProgress
//     painted          the watched index, once a newer decode of it has been drawn         RadarViewModel.OnRadarPainted
//     reach            the shown frame's reflectivity and velocity reach; 0 on a new loop   MapScopeMirror.SetReach
//     legend table     once V2 takes over (the page's radarRamps passes too: the same one)  RadarViewModel.SetAllRamps
//     storm motion     MapOverlayRadar.StormMotion.cs
//     Inspect value    MapOverlayRadar.Inspect.cs
//
// Phase 2 built these as a shadow beside the page's reports; they have driven the loop since phase 5.

using System;
using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Styles;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	public sealed partial class MapOverlayRadar
	{
		// V2 reports: from StartAsync to Stop. Every report checks it, so one queued before the view went away never lands
		// after.
		private bool _drives;

		// Each decoded frame file's reach (reflectivity, velocity) in metres.
		private readonly Dictionary<string, (double Refl, double Vel)> _reach = new();

		// The paint report (radar.js PAINT REPORT): every decode V2 lands stamps its index with a rising version; a watch
		// remembers the version it was armed over and reports once a newer one at that index has been drawn.
		private readonly Dictionary<int, int> _frameVersion = new();
		private int _versionSeq;
		private (int Index, int Version)? _paintWatch;
		private NativeMapView? _renderedView;
		private bool _progressQueued;

		// From OnRadarChanged, before its own handling.
		private void OnReportsChanged(string? property)
		{
			if (_radar is not { } radar || !_drives) return;
			switch (property)
			{
				case nameof(MapRadarMirror.Loop):
					ResetReports();
					// A new loop (or none) takes the rings down until its first frame lands (radar-scope.js clear posts 0).
					_scope?.SetReach(0, 0, 0, 0);
					break;
				case nameof(MapRadarMirror.PaintWatch):
					// Armed over the version the index holds now (radar.js watchPaint). Cleared only with the loop.
					if (radar.PaintWatch is not { } watch) break;
					_paintWatch = (watch.Index, _frameVersion.GetValueOrDefault(watch.Index));
					break;
				case nameof(MapRadarMirror.ShownUrl):
					ReportReach();
					break;
			}
			QueueProgress();
		}

		// A new loop, or V2 stopped: the bookkeeping starts again.
		private void ResetReports()
		{
			_reach.Clear();
			_frameVersion.Clear();
			_paintWatch = null;
		}

		// From StartAsync: the native view is up, so V2 reports.
		private void StartReports(NativeMapView view)
		{
			StopReports();
			_drives = true;
			_renderedView = view;
			view.Rendered += OnRendered;
			if (_ramps.Value is { } colours)
				_viewModel.Radar.SetAllRamps(RadarRamps.Legend(colours.Ramps));
			QueueProgress();
		}

		// From Stop: the native view is going away, so the reports stop with it.
		private void StopReports()
		{
			if (_renderedView is { } old)
				old.Rendered -= OnRendered;
			_renderedView = null;
			_drives = false;
			ResetReports();
		}

		// From DecodeFrameAsync, once a decode is kept: its frame-ready report (then the progress, as radar.js posts the
		// pair), its version, its reach.
		private void OnFrameDecoded(string url, IReadOnlyDictionary<string, MapImage?> images, (double Refl, double Vel)? reach)
		{
			if (!_drives) return;
			if (reach is { } r) _reach[url] = r;
			var index = IndexOfFrame(url);
			if (index >= 0)
			{
				_frameVersion[index] = ++_versionSeq;
				_viewModel.Radar.OnRadarFrameReady(index, images.Values.Any(image => image is not null));
			}
			if (url == _radar?.ShownUrl) ReportReach();
			ReportProgress();
		}

		// The watched frame's newer decode is on screen once the view has drawn with it shown (an empty frame counts).
		private void OnRendered(object? sender, EventArgs e)
		{
			if (!_drives || _paintWatch is not { } watch || _radar is not { } radar) return;
			if (radar.ShownIndex != watch.Index || _frameVersion.GetValueOrDefault(watch.Index) <= watch.Version) return;
			_paintWatch = null;
			_viewModel.Radar.OnRadarPainted(watch.Index);
		}

		// The rings follow the shown frame once it is decoded; until then they stay where they are (radar.js syncScope).
		private void ReportReach()
		{
			if (_radar is { ShownUrl: { } url, Site: { } site } && _reach.TryGetValue(url, out var reach))
			{
				// radar-scope.js postReach: no reflectivity reach, no site.
				var (lat, lon) = reach.Refl > 0 ? site : (0d, 0d);
				_scope?.SetReach(reach.Refl, reach.Vel, lat, lon);
			}
		}

		// Many changes in one go (a remap, a decode and a product switch) make one report, worked out once they settle.
		private void QueueProgress()
		{
			if (_progressQueued || !_drives) return;
			_progressQueued = true;
			_dispatcher.TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				_progressQueued = false;
				ReportProgress();
			});
		}

		// V2's readiness by V1's definitions (RadarBuildProgress = radar.js postBuildProgress) over what V2 has built per
		// frame and the visible panes, plus which frames are decoding now (the loading screen's build cells).
		private void ReportProgress()
		{
			if (_radar is not { } radar || !_drives) return;
			var (built, stale) = BuiltByFrame();
			var (count, activeReady, fillBuilt) = RadarBuildProgress.Compute(built, stale, VisibleProducts(), radar.StormMotion is not null);
			// Playback waits for the base tilt's panes; one on a higher tilt catches up. With none on the base, the first pane's
			// tilt is the one waited for.
			if (TiltReady() is { } ready) activeReady = ready;
			var decoding = new bool[radar.Frames.Count];
			for (var i = 0; i < decoding.Length; i++)
				decoding[i] = radar.Frames[i] is { } url && _decoding.Contains(url);
			_viewModel.Radar.SetBuildProgress(count, radar.Frames.Count, activeReady, fillBuilt, decoding);
		}
	}
}
