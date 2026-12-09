// ===== NATIVE-MAP (bolt-on) radar, RADAR ENGINE V2 phases 1-2, 2026-12-01 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the radar loop with V2's C# decode (docs/radar-engine-v2-plan.md), following V1, which stays sealed:
//
//     V1 RadarLoopEngine ──► MapService radar calls ──╳ the page (no radar engine while the native map shows: cutover phase 5)
//                                    └──► MapService.Radar (MapRadarMirror): site, frame URLs by index, shown index, products
//                                               ▼
//     cached tilt file ──► RadarProduct.Read (its moment, its cut) ──► RadarSweepImage.Bin + RadarCodeTable (a byte a gate)
//                                               ▼
//     NativeMaps: one ImageStyleLayer per product ("anvil-radar-<id>"), the shown frame's MapImage, the site's polar mesh
//
// • PRODUCTS (RadarProducts.All): every product V1 draws: reflectivity, velocity, SRV, CC, KDP, ZDR, spectrum width.
//   Each pane shows only its own product's layer (NativeMaps SetHiddenLayers). KDP is derived from ΦDP (RadarKdp).
// • SRV = velocity minus the loop's storm motion (MapRadarMirror.StormMotion: V2's own VAD or the host's external one,
//   MainWindow.NativeMapStormMotion.cs; the page's, if V2 took over mid-loop after the page had it).
//   Never built before that motion is known; meanwhile, and on any shown frame without SRV, the pane shows VELOCITY
//   (radar.js's stand-in). A new motion rebuilds every frame's SRV, the old one shown until its rebuild lands.
// • VELOCITY is V1's dealias ported line for line (RadarVelocity; identical gate for gate, RadarV2VelocityTests), seeded
//   with the wind profile of the latest frame by index decoded so far (radar.js _loopSeedProfile), reset per loop.
// • WHAT IS DECODED, staged as V1 stages it (RadarDecodeStaging, cutover phase 3): reflectivity plus the visible panes'
//   products at first; velocity and SRV on every frame once the host arms the prefetch (SRV once the storm motion is
//   known); CC/KDP/ZDR/SW on every frame once that trio has settled, on loops of 12 frames or fewer (the second wave).
//   ONE read of each tilt file, and a frame decodes only what it is missing.
// • ORDER: decodes run on background threads in radar.js upgradePriority's order: frames not yet FILLED first, then the
//   shown frame and those after it, then those behind it. Until a frame's product is decoded the one on screen stays
//   (radar.js pendingFrame), so a tilt change or reload never blanks.
//   A frame decoded WITHOUT the product (a legacy file has no CC) shows none, as V1 draws none.
// • KEPT: one image per product per frame URL in the loop (about 1.3 MB for 1832 gates), dropped when the URL leaves it;
//   one mesh per polar grid (shared by every frame of a site, tilt and gate count); one code table per product encoding.
// • PLACE: in the basemap with the model field, under the first boundary layer (radar.js beforeId).
// • REPORTS (cutover phase 5): V2 makes the reports V1's loop runs on (frame ready, build progress, painted, ring reach,
//   legend), in MainWindow.NativeMapRadarReports.cs; the storm motion in MainWindow.NativeMapStormMotion.cs. Switching
//   back to MapLibre hands the page the whole loop again (MapService.SetRadarOnPageAsync).

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// Decodes at once: three eighths of the cores (3 of 8), at least one, so the map keeps cores for its own drawing. It
		// was a quarter until 2026-12-06: a cached NowCast KTLX revisit still took 2.7 s to fill, decode-bound through 2
		// slots. The decodes run below normal priority, so the UI thread still goes first. WHILE THE LOOP HOLDING GATE IS UP
		// (RadarCpuWork.Wide) the map takes no input, so half the cores: measured 2026-12-06, a 27-frame KTLX load's
		// downloads were all in at 10.4 s and the last 17 frames then queued through 2 decoders for 4.3 s more (each about
		// 0.4-0.6 s). Half, not all: each decode holds its frame's images in memory until it lands, and the record walks and
		// the downloads still share the cores during a load.
		private static int NativeRadarDecoders => RadarCpuWork.Wide
			? Math.Max(2, Environment.ProcessorCount / 2)
			: Math.Max(1, Environment.ProcessorCount * 3 / 8);

		private MapRadarMirror? _nativeRadarMirror;

		// Per frame URL, per product id: its image, or null when the file has no such product. Missing = not decoded yet.
		private readonly Dictionary<string, Dictionary<string, MapImage?>> _nativeRadarFrames = new();
		private readonly HashSet<string> _nativeRadarDecoding = new();

		// What each product's layer shows now (the shown frame's image once decoded; until then the last one).
		private readonly Dictionary<string, MapImage?> _nativeRadarShown = new();
		// Inspect (cutover phase 4): per frame url, per product id, its values on the image's grid (null = none). Built only
		// while Inspect is on (_nativeInspecting, MainWindow.NativeMapInspect.cs), as radar-decode.js builds its grids.
		private readonly Dictionary<string, Dictionary<string, RadarInspectGrid?>> _nativeRadarValues = new();
		private readonly ConcurrentDictionary<RadarPolarGrid, Lazy<MapImageMesh>> _nativeRadarMeshes = new();
		private readonly ConcurrentDictionary<(string Product, double Scale, double Offset), (RadarCodeTable Table, ColorRgba[] Palette)> _nativeRadarTables = new();
		private Lazy<(IReadOnlyDictionary<string, RadarRamp> Ramps, RadarColor RangeFolded)?>? _nativeRadarRamps;

		// The loop's velocity dealias seed: a frame's wind profile and its index (radar.js _loopSeedProfile / _seedProfileIdx).
		private (IReadOnlyList<RadarWindPoint> Profile, int Index)? _nativeRadarSeed;

		// The storm motion each frame's SRV image was built at: one built at another motion is STALE (rebuilt, but shown
		// until its rebuild lands, as radar.js dropAllSrv keeps the old SRV up).
		private readonly Dictionary<string, (double SpeedMs, double DirectionDeg)> _nativeRadarSrvMotion = new();

		// Called once from InitNativeMap.
		private void InitNativeRadar()
		{
			if (_mapService is not MapService { Radar: var radar }) return;
			_nativeRadarMirror = radar;
			radar.Post = change =>
			{
				if (DispatcherQueue.HasThreadAccess) change();
				else DispatcherQueue.TryEnqueue(() => change());
			};
			_nativeRadarRamps = new(ReadNativeRadarRamps, LazyThreadSafetyMode.ExecutionAndPublication);
			radar.PropertyChanged += OnNativeRadarChanged;
			radar.FrameRenamed += OnNativeRadarFrameRenamed;
			// A layout change shows or hides panes, and so which products are wanted.
			ViewModel.Radar.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(RadarViewModel.PaneLayout) || NativeMapHost.View is not { } view) return;
				ApplyNativePaneLayers(view);
				PumpNativeRadarDecodes();
				QueueNativeRadarProgress();
			};
		}

		private void OnNativeRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			OnNativeRadarReportsChanged(e.PropertyName);
			if (NativeMapHost.View is not { } view) return;
			switch (e.PropertyName)
			{
				case nameof(MapRadarMirror.Loop):
					// A new loop (or none): the old site's frames are not shown again, as radar.js removes its layer, and its
					// winds never seed the new site's velocity.
					_nativeRadarShown.Clear();
					_nativeRadarSeed = null;
					ResetNativeStormMotion();
					ResetNativeFullPrefetch();
					view.MapStyle = ComposeNativeStyle();
					ApplyNativePaneLayers(view);
					break;
				case nameof(MapRadarMirror.Frames):
					SyncNativeRadarFrames();
					break;
				case nameof(MapRadarMirror.ShownUrl):
					ShowNativeRadarFrame(view);
					PumpNativeRadarDecodes();
					RefreshNativeInspect();
					break;
				case nameof(MapRadarMirror.Opacity):
					view.MapStyle = ComposeNativeStyle();
					break;
				case nameof(MapRadarMirror.PaneProducts):
					ApplyNativePaneLayers(view);
					ShowNativeRadarFrame(view);
					PumpNativeRadarDecodes();
					RefreshNativeInspect();
					break;
				case nameof(MapRadarMirror.StormMotion):
					// A new motion makes every SRV image stale; each is rebuilt, the old one shown meanwhile.
					PumpNativeRadarDecodes();
					break;
				case nameof(MapRadarMirror.StormMotionTilts):
					_ = ComputeNativeStormMotionAsync();
					break;
				case nameof(MapRadarMirror.ExternalStormMotion):
					ApplyNativeExternalStormMotion();
					break;
				case nameof(MapRadarMirror.Retiled):
					// radar.js retile: the second wave re-arms once the new tilt's trio settles.
					ResetNativeFullPrefetch();
					PumpNativeRadarDecodes();
					break;
				case nameof(MapRadarMirror.VelocityPrefetch):
				case nameof(MapRadarMirror.StormMotionKnown):
				case nameof(MapRadarMirror.ExpectedFrames):
					// The staging moved on (radar.js prefetchVelocity, or the motion settling the trio).
					PumpNativeRadarDecodes();
					break;
			}
		}

		// A held live scan now names its archive file (remap): its decode goes with it, as radar.js keeps the frame's
		// geometry under the new url, so the same scan is not decoded twice.
		private void OnNativeRadarFrameRenamed(string from, string to)
		{
			if (_nativeRadarFrames.Remove(from, out var images) && !_nativeRadarFrames.ContainsKey(to))
				_nativeRadarFrames[to] = images;
			if (_nativeRadarValues.Remove(from, out var values) && !_nativeRadarValues.ContainsKey(to))
				_nativeRadarValues[to] = values;
			if (_nativeRadarSrvMotion.Remove(from, out var motion))
				_nativeRadarSrvMotion[to] = motion;
			if (_nativeRadarReach.Remove(from, out var reach))
				_nativeRadarReach[to] = reach;
			if (_nativeRadarReflStats.Remove(from, out var stats))
				_nativeRadarReflStats[to] = stats;
		}

		// From OnNativeMapViewLoaded: V2 becomes the radar engine (the page's loop is emptied), decodes what the loop already
		// holds, shows its frame, and works out the loop's storm motion if the page had not finished it.
		private void StartNativeRadar(NativeMapView view)
		{
			StartNativeRadarReports(view);
			ApplyNativePaneLayers(view);
			SyncNativeRadarFrames();
			if (_nativeRadarMirror is { StormMotionKnown: false })
				_ = ComputeNativeStormMotionAsync();
		}

		// From OnNativeMapViewUnloaded: the page is the radar engine again (told the whole loop), so the native copies go.
		private void StopNativeRadar()
		{
			StopNativeRadarReports();
			_nativeRadarFrames.Clear();
			_nativeRadarValues.Clear();
			_nativeRadarShown.Clear();
			_nativeRadarSrvMotion.Clear();
			_nativeRadarReflStats.Clear();
			ResetNativeStormMotion();
			LogNativeRadarMemory(); // V2 now holds nothing (the page's own memory lines take over)
		}

		// The second wave (radar.js fullPrefetch): CC, KDP, ZDR and spectrum width on every frame once the trio has settled,
		// on loops of 12 frames or fewer; armed at most once per loop or tilt (declined once on a longer loop).
		private bool _nativeRadarFullPrefetch;
		private bool _nativeRadarFullPrefetchDeclined;

		// The visible panes' products, pane by pane (radar.js viewProducts, before it drops repeats).
		private List<string> VisibleNativeRadarProducts() =>
			_nativeRadarMirror?.PaneProducts.Take(ViewModel.Radar.PaneLayout.PaneCount()).ToList() ?? [];

		// What every frame should have (RadarDecodeStaging.Wanted = radar.js wantedProducts): reflectivity, the visible
		// panes' products, velocity and SRV once the prefetch is armed or a Doppler pane shows (SRV only once the storm
		// motion is known), and the second wave once armed.
		private List<RadarProduct> WantedNativeRadarProducts()
		{
			if (_nativeRadarMirror is not { } radar) return [RadarProducts.Reflectivity];
			var ids = RadarDecodeStaging.Wanted(VisibleNativeRadarProducts(), RadarProducts.All.Select(p => p.Id).ToList(),
				radar.StormMotion is not null, radar.VelocityPrefetch, _nativeRadarFullPrefetch);
			return ids.Select(RadarProducts.Find).OfType<RadarProduct>().ToList();
		}

		// Per frame: the products V2 has built on it (null = not decoded yet), and whether a tilt change has re-cut it and
		// the new cut has not landed. An SRV built at an older storm motion does not count (radar.js dropAllSrv).
		private (IReadOnlyCollection<string>?[] Built, bool[] Stale) NativeRadarBuiltByFrame()
		{
			var radar = _nativeRadarMirror;
			var frames = radar?.Frames ?? [];
			var built = new IReadOnlyCollection<string>?[frames.Count];
			var stale = new bool[frames.Count];
			var srv = RadarProducts.StormRelativeVelocity.Id;
			for (var i = 0; i < frames.Count; i++)
			{
				// Re-cut by a tilt change and still holding the file it held then: stale even though that file is decoded
				// (radar.js retile marks every frame stale at once, before the host hands over the new tilt's files).
				if (radar!.Retiled.TryGetValue(i, out var old) && frames[i] == old)
				{
					stale[i] = true;
				}
				else if (frames[i] is { } url && _nativeRadarFrames.TryGetValue(url, out var images))
				{
					var staleSrv = images.GetValueOrDefault(srv) is not null
						&& (!_nativeRadarSrvMotion.TryGetValue(url, out var at) || at != radar!.StormMotion);
					built[i] = images.Keys.Where(id => !(staleSrv && id == srv)).ToList();
				}
				else
				{
					stale[i] = radar.Retiled.ContainsKey(i);
				}
			}
			return (built, stale);
		}

		// radar.js maybeArmFullPrefetch: once the trio has settled, the second wave is armed, unless the loop is too long.
		private void MaybeArmNativeFullPrefetch()
		{
			if (_nativeRadarFullPrefetch || _nativeRadarFullPrefetchDeclined || _nativeRadarMirror is not { } radar) return;
			var (built, stale) = NativeRadarBuiltByFrame();
			// A motion still being worked out for a loop that has none yet holds the wave (radar.js vwpInFlight).
			var motionPending = !radar.StormMotionKnown && radar.StormMotionTilts.Count > 0;
			if (!RadarDecodeStaging.TrioSettled(radar.VelocityPrefetch, motionPending, built, stale)) return;
			var loopSize = Math.Max(radar.Frames.Count, radar.ExpectedFrames);
			if (loopSize > RadarDecodeStaging.FullPrefetchMaxFrames)
			{
				_nativeRadarFullPrefetchDeclined = true;
				RadarDiagnostics.Log("v2", "stage", ("wave", "declined"), ("frames", loopSize));
				return;
			}
			_nativeRadarFullPrefetch = true;
			RadarDiagnostics.Log("v2", "stage", ("wave", "armed"), ("frames", loopSize));
		}

		// A new loop or tilt: the second wave re-arms once THIS one's trio settles.
		private void ResetNativeFullPrefetch()
		{
			_nativeRadarFullPrefetch = false;
			_nativeRadarFullPrefetchDeclined = false;
		}

		// The loop's frame list changed: forget decodes for URLs it no longer has, decode the ones it gained.
		private void SyncNativeRadarFrames()
		{
			if (_nativeRadarMirror is not { } radar || NativeMapHost.View is not { } view) return;
			var wanted = radar.Frames.OfType<string>().ToHashSet();
			foreach (var url in _nativeRadarFrames.Keys.Where(u => !wanted.Contains(u)).ToList())
			{
				_nativeRadarFrames.Remove(url);
				_nativeRadarValues.Remove(url);
				_nativeRadarSrvMotion.Remove(url);
				_nativeRadarReflStats.Remove(url);
			}
			LogNativeRadarMemory();
			ShowNativeRadarFrame(view);
			PumpNativeRadarDecodes();
		}

		// Each product's layer takes the shown frame's image once it is decoded; until then what is on screen stays. SRV is
		// the exception, as radar.js draws it: a shown frame without SRV shows that frame's VELOCITY instead (the pane
		// swaps layers, ApplyNativePaneLayers), so a scrub never lands on an old frame's SRV.
		private void ShowNativeRadarFrame(NativeMapView view)
		{
			if (_nativeRadarMirror?.ShownUrl is not { } url || !_nativeRadarFrames.TryGetValue(url, out var images)) return;
			var changed = false;
			foreach (var (product, image) in images)
			{
				if (_nativeRadarShown.TryGetValue(product, out var shown) && ReferenceEquals(shown, image)) continue;
				_nativeRadarShown[product] = image;
				changed = true;
			}
			var srv = RadarProducts.StormRelativeVelocity.Id;
			if (!images.ContainsKey(srv) && _nativeRadarShown.GetValueOrDefault(srv) is not null)
			{
				_nativeRadarShown[srv] = null;
				changed = true;
			}
			if (!changed) return;
			view.MapStyle = ComposeNativeStyle();
			ApplyNativePaneLayers(view);
		}

		// Starts decodes up to the limit, in V1's order (RadarDecodeStaging.Priority = radar.js upgradePriority): frames
		// not yet filled first, then from the shown frame on in play order, then those behind it. The host shows the
		// newest frame while the loop loads, so the backfill runs newest first and the velocity seed settles on the
		// freshest cut early.
		private void PumpNativeRadarDecodes()
		{
			if (_nativeRadarMirror is not { Site: { } site } radar || NativeMapHost.View is null) return;
			MaybeArmNativeFullPrefetch();
			var wanted = WantedNativeRadarProducts();
			var (built, stale) = NativeRadarBuiltByFrame();
			var fill = RadarBuildProgress.Compute(built, stale, VisibleNativeRadarProducts(), radar.StormMotion is not null).FillBuilt;
			while (_nativeRadarDecoding.Count < NativeRadarDecoders)
			{
				string? next = null;
				var best = int.MaxValue;
				for (var i = 0; i < radar.Frames.Count; i++)
				{
					if (radar.Frames[i] is not { } url || MissingNativeRadarProducts(url, wanted).Count == 0) continue;
					var priority = RadarDecodeStaging.Priority(i, radar.ShownIndex, radar.Frames.Count, fill[i]);
					if (priority < best)
					{
						best = priority;
						next = url;
					}
				}
				if (next is null) return;
				// What it lacks is asked BEFORE it is marked as decoding: a frame being decoded counts as lacking nothing.
				var missing = MissingNativeRadarProducts(next, wanted);
				if (missing.Count == 0) return;
				_nativeRadarDecoding.Add(next);
				_ = DecodeNativeRadarFrameAsync(next, missing, site.Latitude, site.Longitude);
				QueueNativeRadarProgress(); // the loading screen's build cells show what is decoding (radar.js pumpQueue)
			}
		}

		private List<RadarProduct> MissingNativeRadarProducts(string url, List<RadarProduct> wanted)
		{
			if (_nativeRadarDecoding.Contains(url)) return [];
			if (!_nativeRadarFrames.TryGetValue(url, out var images)) return wanted;
			var motion = _nativeRadarMirror?.StormMotion;
			// While Inspect is on, a product a pane reads that was drawn before Inspect came on has no values yet: it is
			// decoded again for them (radar.js upgrades such frames the same way).
			var inspected = _nativeInspecting ? NativeInspectedProducts() : null;
			_nativeRadarValues.TryGetValue(url, out var values);
			return wanted.Where(p => !images.ContainsKey(p.Id)
				|| p.IsStormRelative && images[p.Id] is not null && (!_nativeRadarSrvMotion.TryGetValue(url, out var builtAt) || builtAt != motion)
				|| inspected is not null && inspected.Contains(p.Id) && images[p.Id] is not null && values?.ContainsKey(p.Id) != true).ToList();
		}

		// The products Inspect reads: each visible pane's, and velocity where an SRV pane shows it as the stand-in.
		private HashSet<string> NativeInspectedProducts()
		{
			var ids = VisibleNativeRadarProducts().ToHashSet();
			if (ids.Contains(RadarProducts.StormRelativeVelocity.Id)) ids.Add(RadarProducts.Velocity.Id);
			return ids;
		}

		private async Task DecodeNativeRadarFrameAsync(string url, List<RadarProduct> products, double siteLatitude, double siteLongitude)
		{
			Dictionary<string, MapImage?>? decoded = null;
			Dictionary<string, RadarInspectGrid?>? grids = null;
			(double Refl, double Vel)? reach = null;
			(double SpeedMs, double DirectionDeg)? motion = null;
			NativeRadarDecodeMeasure? measure = null;
			Exception? failure = null;
			var asked = Stopwatch.GetTimestamp(); // the frame line's waitMs / roundMs (MainWindow.NativeMapRadarDiagnostics.cs)
			try
			{
				var path = NativeRadarPath(url);
				var seed = _nativeRadarSeed?.Profile;
				var loop = _nativeRadarMirror?.Loop;
				motion = _nativeRadarMirror?.StormMotion;
				var atMotion = motion;
				var inspect = _nativeInspecting;
				var knownReflectivity = _nativeRadarReflStats.GetValueOrDefault(url);
				(decoded, grids, var wind, reach, measure) = await Task.Run(() =>
				{
					var waitedMs = Stopwatch.GetElapsedTime(asked).TotalMilliseconds;
					// BELOW NORMAL, as every radar CPU job (RadarCpuWork): at launch several frames decode beside the record
					// walks, and at normal priority they took cores from the UI thread's map draws (startup freeze hunt,
					// 2026-12-03). The UI thread now runs first; an idle machine still decodes at full speed.
					var thread = Thread.CurrentThread;
					var priority = thread.Priority;
					thread.Priority = ThreadPriority.BelowNormal;
					try
					{
						return DecodeNativeRadarFrame(path, products, siteLatitude, siteLongitude, seed, atMotion, inspect,
							knownReflectivity, waitedMs);
					}
					finally
					{
						thread.Priority = priority;
					}
				});
				// The loop's dealias seed: the wind profile of the latest frame (by index) decoded so far (radar.js
				// applyFrameResult: backfill runs newest-first, so it settles on the freshest cut).
				if (wind is { Count: > 0 } && _nativeRadarMirror is { } mirror && mirror.Loop == loop)
				{
					var index = IndexOfNativeRadarFrame(url);
					if (index >= (_nativeRadarSeed?.Index ?? -1))
						_nativeRadarSeed = (wind, index);
				}
			}
			catch (Exception ex)
			{
				// Fire-and-forget: anything left uncaught here would vanish unseen.
				_logger.LogWarning(ex, "Radar V2 could not decode {Frame}", Path.GetFileName(url));
				failure = ex;
			}
			finally
			{
				_nativeRadarDecoding.Remove(url);
			}
			LogNativeRadarFrame(url, products, measure, failure, Stopwatch.GetElapsedTime(asked).TotalMilliseconds);
			// A frame that could not be decoded is recorded as having none of the products, so it is not tried again and
			// again (that loop would read its file nonstop). It shows nothing, as a frame V1 cannot decode.
			decoded ??= products.ToDictionary(p => p.Id, _ => (MapImage?)null);
			// Kept only while the loop still holds the frame (a new loop or a retile may have moved on).
			// Startup freeze hunt, 2026-12-03: the UI thread is held up to a second while the first frames come in. This
			// block is the radar's only UI-thread work then, so each part is timed and logged as "v2 frame.ui" (5 ms or more).
			var uiStarted = Stopwatch.GetTimestamp();
			double styleMs = 0, layersMs = 0, inspectMs = 0, reportsMs = 0, memoryMs = 0;
			if (decoded is not null && _nativeRadarMirror is { } radar && radar.Frames.Contains(url) && NativeMapHost.View is { } view)
			{
				if (!_nativeRadarFrames.TryGetValue(url, out var images))
					_nativeRadarFrames[url] = images = new Dictionary<string, MapImage?>();
				var changed = false;
				foreach (var (product, image) in decoded)
				{
					images[product] = image;
					if (product == RadarProducts.StormRelativeVelocity.Id && motion is { } builtAt)
						_nativeRadarSrvMotion[url] = builtAt;
					// The shown frame's, or a first frame for a product with nothing on screen yet.
					if (radar.ShownUrl == url || image is not null && !_nativeRadarShown.ContainsKey(product) && radar.ShownUrl is null)
					{
						_nativeRadarShown[product] = image;
						changed = true;
					}
				}
				// Inspect's values, kept only while it is still on (it may have been turned off during the decode).
				if (grids is not null && _nativeInspecting)
				{
					if (!_nativeRadarValues.TryGetValue(url, out var values))
						_nativeRadarValues[url] = values = new Dictionary<string, RadarInspectGrid?>();
					foreach (var (product, grid) in grids)
						values[product] = grid;
				}
				if (changed)
				{
					var part = Stopwatch.GetTimestamp();
					view.MapStyle = ComposeNativeStyle();
					styleMs = Stopwatch.GetElapsedTime(part).TotalMilliseconds;
					part = Stopwatch.GetTimestamp();
					ApplyNativePaneLayers(view);
					layersMs = Stopwatch.GetElapsedTime(part).TotalMilliseconds;
				}
				var step = Stopwatch.GetTimestamp();
				if (radar.ShownUrl == url) RefreshNativeInspect();
				inspectMs = Stopwatch.GetElapsedTime(step).TotalMilliseconds;
				// V2's frame-ready, progress, paint and reach reports for this decode (MainWindow.NativeMapRadarReports.cs).
				step = Stopwatch.GetTimestamp();
				OnNativeRadarFrameDecoded(url, images, reach);
				reportsMs = Stopwatch.GetElapsedTime(step).TotalMilliseconds;
				step = Stopwatch.GetTimestamp();
				LogNativeRadarMemory();
				memoryMs = Stopwatch.GetElapsedTime(step).TotalMilliseconds;
			}
			var pumpStarted = Stopwatch.GetTimestamp();
			PumpNativeRadarDecodes();
			var pumpMs = Stopwatch.GetElapsedTime(pumpStarted).TotalMilliseconds;
			var uiMs = Stopwatch.GetElapsedTime(uiStarted).TotalMilliseconds;
			if (uiMs >= 5)
			{
				RadarDiagnostics.Log("v2", "frame.ui", ("frame", Path.GetFileName(url)), ("ms", Math.Round(uiMs, 1)),
					("styleMs", Math.Round(styleMs, 1)), ("layersMs", Math.Round(layersMs, 1)),
					("inspectMs", Math.Round(inspectMs, 1)), ("reportsMs", Math.Round(reportsMs, 1)),
					("memoryMs", Math.Round(memoryMs, 1)), ("pumpMs", Math.Round(pumpMs, 1)));
			}
		}

		// The frame's index in the loop (for which frame's wind profile seeds the rest), or -1.
		private int IndexOfNativeRadarFrame(string url)
		{
			var frames = _nativeRadarMirror?.Frames;
			if (frames is null) return -1;
			for (var i = 0; i < frames.Count; i++) if (frames[i] == url) return i;
			return -1;
		}

		// Off the UI thread: one parse of the file, each product binned onto the site's grid as a NativeMaps image. Velocity
		// is dealiased once (against the loop's seed) for velocity and SRV both, as radar-decode.js shares one dealias per
		// decode; its wind profile is handed back to seed the frames after it. SRV is built at <paramref name="motion"/>.
		// With <paramref name="inspect"/>, each product's values are laid on the same grid too, for Inspect (else Grids is null).
		// Measure is the frame line's numbers (MainWindow.NativeMapRadarDiagnostics.cs): the read and decode times, each
		// product's, and the sweeps' stats. <paramref name="knownReflectivity"/> is this file's reflectivity stats from an
		// earlier decode, so a decode without reflectivity (an upgrade, an SRV rebuild) need not read that sweep for them.
		private (Dictionary<string, MapImage?> Images, Dictionary<string, RadarInspectGrid?>? Grids, IReadOnlyList<RadarWindPoint>? Wind,
			(double Refl, double Vel) Reach, NativeRadarDecodeMeasure Measure) DecodeNativeRadarFrame(string path,
			List<RadarProduct> products, double siteLatitude, double siteLongitude, IReadOnlyList<RadarWindPoint>? seed,
			(double SpeedMs, double DirectionDeg)? motion, bool inspect, RadarSweepStats? knownReflectivity, double waitedMs)
		{
			if (_nativeRadarRamps?.Value is not { } colours)
				throw new InvalidOperationException("The radar colour tables could not be read (see the log).");
			var clock = Stopwatch.StartNew();
			var file = File.ReadAllBytes(path);
			var readMs = clock.Elapsed.TotalMilliseconds;
			clock.Restart();
			var tilt = RadarTilt.Parse(file);
			var images = new Dictionary<string, MapImage?>();
			var grids = inspect ? new Dictionary<string, RadarInspectGrid?>() : null;
			IReadOnlyList<RadarWindPoint>? wind = null;
			RadarVelocityField? dealiased = null;
			var dealiasedDone = false;
			// Each product's time runs from its start to the next one's (the loop leaves early in several places).
			var productMs = new Dictionary<string, int>();
			string? timing = null;
			var timingFrom = TimeSpan.Zero;
			void EndProductTiming()
			{
				if (timing is not null) productMs[timing] = (int)Math.Round((clock.Elapsed - timingFrom).TotalMilliseconds);
			}
			RadarSweepStats? reflectivityStats = null;
			foreach (var product in products)
			{
				EndProductTiming();
				timing = product.Id;
				timingFrom = clock.Elapsed;
				RadarVelocityField? velocity = null;
				double[]? values = null;
				if (product.IsDealiased)
				{
					if (!dealiasedDone)
					{
						dealiased = RadarVelocity.Decode(tilt, seed);
						dealiasedDone = true;
					}
					velocity = dealiased;
					if (velocity is not null)
					{
						if (!product.IsStormRelative)
							values = velocity.Values;
						else if (motion is { } m)
							values = RadarVelocity.StormRelative(velocity, m.SpeedMs, m.DirectionDeg);
						else
							continue; // no motion (it was cleared meanwhile): no SRV entry at all, so it is built once one comes
					}
				}
				// KDP is derived (RadarKdp); its values sit on the ΦDP sweep's gates.
				var kdp = product.IsKdp ? RadarKdp.Decode(tilt) : null;
				if (kdp is not null) values = kdp.Values;
				var sweep = product.IsDealiased ? velocity?.Sweep : product.IsKdp ? kdp?.Sweep : product.Read(tilt);
				if (product.Id == RadarProducts.Reflectivity.Id) reflectivityStats = RadarSweepStats.Of(sweep);
				if (sweep is null || !colours.Ramps.TryGetValue(product.Id, out var ramp))
				{
					images[product.Id] = null;
					if (grids is not null) grids[product.Id] = null;
					continue;
				}
				if (grids is not null && RadarInspect.Spec(product.Id) is { } spec)
				{
					// Unthresholded, as V1's grid: the dealiased (or KDP) values where there are any, else the raw codes'.
					// A range-folded gate reads nothing. Velocity alone carries the Nyquist, for the fold line.
					var field = velocity;
					Func<int, double> valueAt = values is { } vals
						? gate => field is not null && field.RangeFolded[gate] == 1 ? double.NaN : vals[gate]
						: gate => sweep.ValueOf(sweep.Codes[gate]);
					var nyquist = product.Id == RadarProducts.Velocity.Id ? RadarInspectGrid.MedianNyquist(sweep) : null;
					grids[product.Id] = RadarInspectGrid.Build(sweep, siteLatitude, siteLongitude, valueAt, spec.Scale, nyquist);
				}
				var (table, palette) = _nativeRadarTables.GetOrAdd((product.Id, sweep.Scale, sweep.Offset), key =>
				{
					var t = RadarCodeTable.For(product, ramp, key.Scale, key.Offset, colours.RangeFolded);
					return (t, t.Palette.Select(c => new ColorRgba(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f)).ToArray());
				});
				var (grid, codes) = values is { } v
					? RadarSweepImage.BinByIndex(sweep, siteLatitude, siteLongitude,
						gate => table.EncodeValue(v[gate], velocity is { } field && field.RangeFolded[gate] == 1))
					: RadarSweepImage.Bin(sweep, siteLatitude, siteLongitude, table.Encode);
				if (velocity is not null) wind = velocity.WindProfile;
				var mesh = _nativeRadarMeshes.GetOrAdd(grid, g => new Lazy<MapImageMesh>(() => NativeRadarMesh(g))).Value;
				images[product.Id] = new MapImage(mesh, grid.Gates, grid.Rows, codes, palette);
			}
			EndProductTiming();
			var decodeMs = clock.Elapsed.TotalMilliseconds;
			// Not timed: stats only. Reflectivity's sweep is read just for them when this decode did not draw it and no
			// earlier decode of this file measured it.
			reflectivityStats ??= knownReflectivity ?? RadarSweepStats.Of(RadarProducts.Reflectivity.Read(tilt));
			var measure = new NativeRadarDecodeMeasure(file.Length, waitedMs, readMs, decodeMs, productMs, reflectivityStats,
				dealiased is { } d ? RadarSweepStats.Of(d.Sweep) : null, dealiased?.Info,
				dealiased is { } n ? RadarInspectGrid.MedianNyquist(n.Sweep) : null, tilt.ElevationNumbers, tilt.DopplerCut);
			return (images, grids, wind, tilt.Reach(), measure);
		}

		private static MapImageMesh NativeRadarMesh(RadarPolarGrid grid)
		{
			var (points, image, indices) = grid.Mesh();
			return new MapImageMesh(
				points.Select(p => new GeoPoint(p.Longitude, p.Latitude)).ToList(),
				image.Select(c => new Vector2(c.X, c.Y)).ToList(),
				indices);
		}

		// The colour tables are V2's generated Assets/Radar/radar-ramp-tables.js (tools/make_radar_ramp_catalog.py).
		private (IReadOnlyDictionary<string, RadarRamp>, RadarColor)? ReadNativeRadarRamps()
		{
			try
			{
				return RadarRamps.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Radar", "radar-ramp-tables.js")));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
				or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
			{
				_logger.LogError(ex, "Radar V2 could not read the radar colour tables");
				return null;
			}
		}

		// The page loads https://radarlevel2/<file>; the same file sits under Level2RadarService's cache folder.
		private string NativeRadarPath(string url)
		{
			var relative = Uri.UnescapeDataString(new Uri(url).AbsolutePath).TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
			var root = Path.GetFullPath(_radarService.CacheDirectory);
			var path = Path.GetFullPath(Path.Combine(root, relative));
			// Only files inside the cache folder: a URL never reaches anywhere else on disk.
			if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
				throw new ArgumentException("The radar frame is outside the radar cache.", nameof(url));
			return path;
		}

		private static string NativeRadarLayerId(RadarProduct product) => "anvil-radar-" + product.Id;

		// One image layer per product, always present so they keep their place (null image = nothing drawn).
		private IEnumerable<StyleLayer> NativeRadarLayers() => RadarProducts.All.Select(product =>
			new ImageStyleLayer(NativeRadarLayerId(product), _nativeRadarShown.GetValueOrDefault(product.Id))
			{
				Opacity = _nativeRadarMirror?.Opacity ?? 1,
			});

		// Per pane: the model field where Compare with radar leaves it out; every radar layer but the pane's own product's,
		// and all of them where Compare puts the model instead (map.js hides level2-radar in the model's panes). An SRV pane
		// shows the VELOCITY layer while the shown frame has no SRV (radar.js's stand-in: before the storm motion is known,
		// or before this frame's SRV is built), so it never goes blank.
		private void ApplyNativePaneLayers(NativeMapView view)
		{
			var modelPanes = _nativeModelFieldMirror?.Panes;
			var products = _nativeRadarMirror?.PaneProducts;
			var srv = RadarProducts.StormRelativeVelocity.Id;
			var srvStandsIn = _nativeRadarShown.GetValueOrDefault(srv) is null;
			for (var pane = 0; pane < PaneLayoutInfo.MaxPanes; pane++)
			{
				var hidden = new List<string>();
				if (modelPanes is not null && !modelPanes.Contains(pane))
					hidden.Add(NativeModelFieldLayerId);
				var modelHere = modelPanes is not null && modelPanes.Contains(pane);
				var paneProduct = products is not null && pane < products.Count ? products[pane] : "reflectivity";
				if (paneProduct == srv && srvStandsIn)
					paneProduct = RadarProducts.Velocity.Id;
				foreach (var product in RadarProducts.All)
				{
					if (modelHere || product.Id != paneProduct)
						hidden.Add(NativeRadarLayerId(product));
				}
				// The radar-site keys live in pane 0 only, as on the page.
				if (pane > 0)
					hidden.AddRange(Anvil.Map.MapOverlays.MapOverlaySiteKeys.LayerIds);
				view.SetHiddenLayers(pane, hidden);
			}
		}
	}
}
