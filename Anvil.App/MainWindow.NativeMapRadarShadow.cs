// ===== NATIVE-MAP (bolt-on) radar, RADAR ENGINE V2 cutover phase 2, 2026-12-02: V2's reports in SHADOW =====
//
// docs/radar-cutover-plan.md phase 2. Before V2's reports drive V1's loop (phase 5), V2 works out each one the page sends
// today and RadarReportShadow writes where the two disagree to the radar diagnostics (sub "v2"):
//
//     report           V2's side                                                         log line
//     frame ready      each decode V2 lands: does any product have data                   frame.disagree, frames.compare
//     build progress   RadarBuildProgress (radar.js postBuildProgress) over V2's builds     progress.compare
//     painted          the watched index, once a newer decode of it has been drawn          painted.compare
//     reach            the shown frame's reflectivity and velocity reach                    reach.compare
//     ramps            the legend table, from radar-ramp-tables.js                          ramps.compare
//
// Nothing here reaches RadarViewModel: the page's reports still drive V1. Only while the native map is showing (V2
// decodes nothing otherwise); the ramps are compared once either way.

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using NativeMaps.Core.Styles;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private RadarReportShadow? _nativeRadarShadow;

		// Each decoded frame file's reach (reflectivity, velocity) in metres.
		private readonly Dictionary<string, (double Refl, double Vel)> _nativeRadarReach = new();

		// The paint report (radar.js PAINT REPORT): every decode V2 lands stamps its index with a rising version; a watch
		// remembers the version it was armed over and reports once a newer one at that index has been drawn.
		private readonly Dictionary<int, int> _nativeRadarFrameVersion = new();
		private int _nativeRadarVersionSeq;
		private (int Index, int Version)? _nativeRadarPaintWatch;
		private NativeMapView? _nativeRadarRenderedView;
		private bool _nativeRadarProgressQueued;

		// From InitNativeRadar.
		private void InitNativeRadarShadow(MapRadarMirror radar)
		{
			var clock = Stopwatch.StartNew();
			var shadow = new RadarReportShadow((category, fields) => RadarDiagnostics.Log("v2", category, fields),
				() => clock.Elapsed.TotalMilliseconds);
			_nativeRadarShadow = shadow;
			_router.RadarFrameReadyReported += (index, hasData) =>
			{
				if (NativeMapHost.View is null) return;
				shadow.PageFrameReady(index >= 0 && index < radar.Frames.Count ? radar.Frames[index] : null, hasData);
			};
			_router.BuildProgressReported += (activeReady, fillBuilt) =>
			{
				if (NativeMapHost.View is not null) shadow.PageProgress(activeReady, fillBuilt);
			};
			_router.RadarPaintedReported += index =>
			{
				if (NativeMapHost.View is not null) shadow.PagePainted(index);
			};
			_router.ScopeReachReported += (refl, vel, _, _) =>
			{
				if (NativeMapHost.View is not null) shadow.PageReach(refl, vel);
			};
			_router.RampsReported += ramps =>
			{
				shadow.PageRamps(ramps);
				shadow.V2Ramps(_nativeRadarRamps?.Value is { } colours ? RadarRamps.Legend(colours.Ramps) : null);
			};
		}

		// From OnNativeRadarChanged, before its own handling.
		private void OnNativeRadarShadowChanged(string? property)
		{
			if (_nativeRadarMirror is not { } radar) return;
			switch (property)
			{
				case nameof(MapRadarMirror.Loop):
					ResetNativeRadarShadow();
					break;
				case nameof(MapRadarMirror.PaintWatch):
					// Armed over the version the index holds now (radar.js watchPaint). Cleared only with the loop.
					if (radar.PaintWatch is not { } watch || NativeMapHost.View is null) break;
					_nativeRadarShadow?.Watch(watch.Index);
					_nativeRadarPaintWatch = (watch.Index, _nativeRadarFrameVersion.GetValueOrDefault(watch.Index));
					break;
				case nameof(MapRadarMirror.ShownUrl):
					ReportNativeRadarReach();
					break;
			}
			QueueNativeRadarProgress();
		}

		// A new loop, or the native map went away: the last loop's summary is written and the bookkeeping starts again.
		private void ResetNativeRadarShadow()
		{
			_nativeRadarShadow?.BeginLoop();
			_nativeRadarReach.Clear();
			_nativeRadarFrameVersion.Clear();
			_nativeRadarPaintWatch = null;
		}

		// From StartNativeRadar / StopNativeRadar.
		private void StartNativeRadarShadow(NativeMapView view)
		{
			StopNativeRadarShadow();
			_nativeRadarRenderedView = view;
			view.Rendered += OnNativeRadarRendered;
			QueueNativeRadarProgress();
		}

		private void StopNativeRadarShadow()
		{
			if (_nativeRadarRenderedView is { } old)
				old.Rendered -= OnNativeRadarRendered;
			_nativeRadarRenderedView = null;
			ResetNativeRadarShadow();
		}

		// From DecodeNativeRadarFrameAsync, once a decode is kept: its frame-ready report, its version, its reach.
		private void OnNativeRadarFrameDecoded(string url, IReadOnlyDictionary<string, MapImage?> images, (double Refl, double Vel)? reach)
		{
			if (reach is { } r) _nativeRadarReach[url] = r;
			var index = IndexOfNativeRadarFrame(url);
			if (index >= 0) _nativeRadarFrameVersion[index] = ++_nativeRadarVersionSeq;
			_nativeRadarShadow?.V2FrameReady(url, images.Values.Any(image => image is not null));
			if (url == _nativeRadarMirror?.ShownUrl) ReportNativeRadarReach();
			QueueNativeRadarProgress();
		}

		// The watched frame's newer decode is on screen once the view has drawn with it shown (an empty frame counts).
		private void OnNativeRadarRendered(object? sender, System.EventArgs e)
		{
			if (_nativeRadarPaintWatch is not { } watch || _nativeRadarMirror is not { } radar) return;
			if (radar.ShownIndex != watch.Index || _nativeRadarFrameVersion.GetValueOrDefault(watch.Index) <= watch.Version) return;
			_nativeRadarPaintWatch = null;
			_nativeRadarShadow?.V2Painted(watch.Index);
		}

		private void ReportNativeRadarReach()
		{
			if (_nativeRadarMirror?.ShownUrl is { } url && _nativeRadarReach.TryGetValue(url, out var reach))
				_nativeRadarShadow?.V2Reach(reach.Refl, reach.Vel);
		}

		// Many changes in one go (a remap, a decode and a product switch) make one report, worked out once they settle.
		private void QueueNativeRadarProgress()
		{
			if (_nativeRadarProgressQueued || NativeMapHost.View is null) return;
			_nativeRadarProgressQueued = true;
			DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
			{
				_nativeRadarProgressQueued = false;
				ReportNativeRadarProgress();
			});
		}

		// V2's readiness by V1's definitions: per frame what V2 has built (an SRV built at an older storm motion does not
		// count, as radar.js dropAllSrv forgets it), whether a tilt change has re-cut it, and the visible panes' products.
		private void ReportNativeRadarProgress()
		{
			if (_nativeRadarMirror is not { } radar || _nativeRadarShadow is not { } shadow || NativeMapHost.View is null) return;
			var frames = radar.Frames;
			var built = new IReadOnlyCollection<string>?[frames.Count];
			var stale = new bool[frames.Count];
			var srv = RadarProducts.StormRelativeVelocity.Id;
			for (var i = 0; i < frames.Count; i++)
			{
				if (frames[i] is { } url && _nativeRadarFrames.TryGetValue(url, out var images))
				{
					var staleSrv = images.GetValueOrDefault(srv) is not null
						&& (!_nativeRadarSrvMotion.TryGetValue(url, out var at) || at != radar.StormMotion);
					built[i] = images.Keys.Where(id => !(staleSrv && id == srv)).ToList();
				}
				else
				{
					stale[i] = radar.Retiled.Contains(i);
				}
			}
			var panes = ViewModel.Radar.PaneLayout.PaneCount();
			var visible = radar.PaneProducts.Take(panes).ToList();
			var (_, activeReady, fillBuilt) = RadarBuildProgress.Compute(built, stale, visible, radar.StormMotion is not null);
			shadow.V2Progress(activeReady, fillBuilt);
		}
	}
}
