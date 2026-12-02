// ===== NATIVE-MAP (bolt-on) radar, RADAR ENGINE V2 phases 1-2, 2026-12-01 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the radar loop with V2's C# decode (docs/radar-engine-v2-plan.md), following V1, which stays sealed:
//
//     V1 RadarLoopEngine ──► MapService radar calls ──► the page (still decodes and reports frames, so V1's loop runs as ever)
//                                    └──► MapService.Radar (MapRadarMirror): site, frame URLs by index, shown index, products
//                                               ▼
//     cached tilt file ──► RadarProduct.Read (its moment, its cut) ──► RadarSweepImage.Bin + RadarCodeTable (a byte a gate)
//                                               ▼
//     NativeMaps: one ImageStyleLayer per product ("anvil-radar-<id>"), the shown frame's MapImage, the site's polar mesh
//
// • PRODUCTS (RadarProducts.All): every product V1 draws: reflectivity, velocity, SRV, CC, KDP, ZDR, spectrum width.
//   Each pane shows only its own product's layer (NativeMaps SetHiddenLayers). KDP is derived from ΦDP (RadarKdp).
// • SRV = velocity minus the loop's storm motion, the one the page reports (radarStormMotion → MapRadarMirror.StormMotion).
//   Never built before that motion is known; meanwhile, and on any shown frame without SRV, the pane shows VELOCITY
//   (radar.js's stand-in). A new motion rebuilds every frame's SRV, the old one shown until its rebuild lands.
// • VELOCITY is V1's dealias ported line for line (RadarVelocity; identical gate for gate, RadarV2VelocityTests), seeded
//   with the wind profile of the latest frame by index decoded so far (radar.js _loopSeedProfile), reset per loop.
// • ORDER (below): the shown frame first, then the rest NEWEST first, as V1's backfill.
// • WHAT IS DECODED: reflectivity always, plus the products the visible panes show (radar.js wantedProducts), from ONE
//   read of each tilt file. A pane switching to a product decodes it for the loop's frames, the shown frame first.
// • ORDER: decodes run on background threads, the SHOWN frame first (radar.js Rule 1), then the rest. Until a
//   frame's product is decoded the one on screen stays (radar.js pendingFrame), so a tilt change or reload never blanks.
//   A frame decoded WITHOUT the product (a legacy file has no CC) shows none, as V1 draws none.
// • KEPT: one image per product per frame URL in the loop (about 1.3 MB for 1832 gates), dropped when the URL leaves it;
//   one mesh per polar grid (shared by every frame of a site, tilt and gate count); one code table per product encoding.
// • PLACE: in the basemap with the model field, under the first boundary layer (radar.js beforeId).
// • REPORTS (cutover phase 2): V2 works out the page's reports to V1 and logs where they differ, in
//   MainWindow.NativeMapRadarShadow.cs; the storm motion's shadow is MainWindow.NativeMapStormMotion.cs.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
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
		// Decodes at once: a quarter of the cores, at least one, while the page still decodes the same frames beside them.
		private static readonly int NativeRadarDecoders = Math.Max(1, Environment.ProcessorCount / 4);

		private MapRadarMirror? _nativeRadarMirror;

		// Per frame URL, per product id: its image, or null when the file has no such product. Missing = not decoded yet.
		private readonly Dictionary<string, Dictionary<string, MapImage?>> _nativeRadarFrames = new();
		private readonly HashSet<string> _nativeRadarDecoding = new();

		// What each product's layer shows now (the shown frame's image once decoded; until then the last one).
		private readonly Dictionary<string, MapImage?> _nativeRadarShown = new();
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
			// SRV subtracts the motion the page reports (radarStormMotion), whichever source it came from.
			_router.StormMotionReported += (speed, direction, insufficient, source) =>
			{
				radar.SetStormMotion(speed, direction, insufficient);
				OnPageStormMotion(speed, direction, insufficient, source);
			};
			// A layout change shows or hides panes, and so which products are wanted.
			ViewModel.Radar.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(RadarViewModel.PaneLayout) || NativeMapHost.View is not { } view) return;
				ApplyNativePaneLayers(view);
				PumpNativeRadarDecodes();
				QueueNativeRadarProgress();
			};
			InitNativeRadarShadow(radar);
		}

		private void OnNativeRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			OnNativeRadarShadowChanged(e.PropertyName);
			if (NativeMapHost.View is not { } view) return;
			switch (e.PropertyName)
			{
				case nameof(MapRadarMirror.Loop):
					// A new loop (or none): the old site's frames are not shown again, as radar.js removes its layer, and its
					// winds never seed the new site's velocity.
					_nativeRadarShown.Clear();
					_nativeRadarSeed = null;
					ResetNativeStormMotion();
					view.MapStyle = ComposeNativeStyle();
					ApplyNativePaneLayers(view);
					break;
				case nameof(MapRadarMirror.Frames):
					SyncNativeRadarFrames();
					break;
				case nameof(MapRadarMirror.ShownUrl):
					ShowNativeRadarFrame(view);
					PumpNativeRadarDecodes();
					break;
				case nameof(MapRadarMirror.Opacity):
					view.MapStyle = ComposeNativeStyle();
					break;
				case nameof(MapRadarMirror.PaneProducts):
					ApplyNativePaneLayers(view);
					ShowNativeRadarFrame(view);
					PumpNativeRadarDecodes();
					break;
				case nameof(MapRadarMirror.StormMotion):
					// A new motion makes every SRV image stale; each is rebuilt, the old one shown meanwhile.
					PumpNativeRadarDecodes();
					break;
				case nameof(MapRadarMirror.StormMotionTilts):
					_ = ComputeNativeStormMotionAsync();
					break;
			}
		}

		// From OnNativeMapViewLoaded: decode what the loop already holds and show its frame.
		private void StartNativeRadar(NativeMapView view)
		{
			StartNativeRadarShadow(view);
			ApplyNativePaneLayers(view);
			SyncNativeRadarFrames();
		}

		// From OnNativeMapViewUnloaded: MapLibre draws the radar again, so the native copies go.
		private void StopNativeRadar()
		{
			_nativeRadarFrames.Clear();
			_nativeRadarShown.Clear();
			StopNativeRadarShadow();
		}

		// Reflectivity always, plus each visible pane's product that V2 draws (radar.js wantedProducts). An SRV pane also
		// wants velocity (its stand-in), and SRV itself only once the loop's storm motion is known (srvMotionReady).
		private List<RadarProduct> WantedNativeRadarProducts()
		{
			var wanted = new List<RadarProduct> { RadarProducts.Reflectivity };
			if (_nativeRadarMirror is not { } radar) return wanted;
			var panes = ViewModel.Radar.PaneLayout.PaneCount();
			for (var pane = 0; pane < panes && pane < radar.PaneProducts.Count; pane++)
			{
				if (RadarProducts.Find(radar.PaneProducts[pane]) is not { } product) continue;
				if (product.IsStormRelative)
				{
					if (!wanted.Contains(RadarProducts.Velocity)) wanted.Add(RadarProducts.Velocity);
					if (radar.StormMotion is null) continue;
				}
				if (!wanted.Contains(product)) wanted.Add(product);
			}
			return wanted;
		}

		// The loop's frame list changed: forget decodes for URLs it no longer has, decode the ones it gained.
		private void SyncNativeRadarFrames()
		{
			if (_nativeRadarMirror is not { } radar || NativeMapHost.View is not { } view) return;
			var wanted = radar.Frames.OfType<string>().ToHashSet();
			foreach (var url in _nativeRadarFrames.Keys.Where(u => !wanted.Contains(u)).ToList())
			{
				_nativeRadarFrames.Remove(url);
				_nativeRadarSrvMotion.Remove(url);
			}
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

		// Starts decodes up to the limit: the shown frame first, then the rest by index.
		private void PumpNativeRadarDecodes()
		{
			if (_nativeRadarMirror is not { Site: { } site } radar || NativeMapHost.View is null) return;
			var wanted = WantedNativeRadarProducts();
			while (_nativeRadarDecoding.Count < NativeRadarDecoders)
			{
				// Then the rest NEWEST first, as V1's backfill: the velocity seed then settles on the freshest cut early.
				var next = radar.ShownUrl is { } shown && MissingNativeRadarProducts(shown, wanted).Count > 0
					? shown
					: radar.Frames.Reverse().FirstOrDefault(u => u is not null && MissingNativeRadarProducts(u, wanted).Count > 0);
				if (next is null) return;
				// What it lacks is asked BEFORE it is marked as decoding: a frame being decoded counts as lacking nothing.
				var missing = MissingNativeRadarProducts(next, wanted);
				if (missing.Count == 0) return;
				_nativeRadarDecoding.Add(next);
				_ = DecodeNativeRadarFrameAsync(next, missing, site.Latitude, site.Longitude);
			}
		}

		private List<RadarProduct> MissingNativeRadarProducts(string url, List<RadarProduct> wanted)
		{
			if (_nativeRadarDecoding.Contains(url)) return [];
			if (!_nativeRadarFrames.TryGetValue(url, out var images)) return wanted;
			var motion = _nativeRadarMirror?.StormMotion;
			return wanted.Where(p => !images.ContainsKey(p.Id)
				|| p.IsStormRelative && images[p.Id] is not null && (!_nativeRadarSrvMotion.TryGetValue(url, out var builtAt) || builtAt != motion)).ToList();
		}

		private async Task DecodeNativeRadarFrameAsync(string url, List<RadarProduct> products, double siteLatitude, double siteLongitude)
		{
			Dictionary<string, MapImage?>? decoded = null;
			(double Refl, double Vel)? reach = null;
			(double SpeedMs, double DirectionDeg)? motion = null;
			try
			{
				var path = NativeRadarPath(url);
				var seed = _nativeRadarSeed?.Profile;
				var loop = _nativeRadarMirror?.Loop;
				motion = _nativeRadarMirror?.StormMotion;
				var atMotion = motion;
				(decoded, var wind, reach) = await Task.Run(() => DecodeNativeRadarFrame(path, products, siteLatitude, siteLongitude, seed, atMotion));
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
			}
			finally
			{
				_nativeRadarDecoding.Remove(url);
			}
			// A frame that could not be decoded is recorded as having none of the products, so it is not tried again and
			// again (that loop would read its file nonstop). It shows nothing, as a frame V1 cannot decode.
			decoded ??= products.ToDictionary(p => p.Id, _ => (MapImage?)null);
			// Kept only while the loop still holds the frame (a new loop or a retile may have moved on).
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
				if (changed)
				{
					view.MapStyle = ComposeNativeStyle();
					ApplyNativePaneLayers(view);
				}
				// Shadow (cutover phase 2): V2's frame-ready, paint and reach reports for this decode.
				OnNativeRadarFrameDecoded(url, images, reach);
			}
			PumpNativeRadarDecodes();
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
		private (Dictionary<string, MapImage?> Images, IReadOnlyList<RadarWindPoint>? Wind, (double Refl, double Vel) Reach) DecodeNativeRadarFrame(string path,
			List<RadarProduct> products, double siteLatitude, double siteLongitude, IReadOnlyList<RadarWindPoint>? seed,
			(double SpeedMs, double DirectionDeg)? motion)
		{
			if (_nativeRadarRamps?.Value is not { } colours)
				throw new InvalidOperationException("The radar colour tables could not be read (see the log).");
			var tilt = RadarTilt.Parse(File.ReadAllBytes(path));
			var images = new Dictionary<string, MapImage?>();
			IReadOnlyList<RadarWindPoint>? wind = null;
			RadarVelocityField? dealiased = null;
			var dealiasedDone = false;
			foreach (var product in products)
			{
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
				if (sweep is null || !colours.Ramps.TryGetValue(product.Id, out var ramp))
				{
					images[product.Id] = null;
					continue;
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
			return (images, wind, tilt.Reach());
		}

		private static MapImageMesh NativeRadarMesh(RadarPolarGrid grid)
		{
			var (points, image, indices) = grid.Mesh();
			return new MapImageMesh(
				points.Select(p => new GeoPoint(p.Longitude, p.Latitude)).ToList(),
				image.Select(c => new Vector2(c.X, c.Y)).ToList(),
				indices);
		}

		// The colour tables are V1's generated radar-ramp-tables.js, read (never edited) from the app's map assets.
		private (IReadOnlyDictionary<string, RadarRamp>, RadarColor)? ReadNativeRadarRamps()
		{
			try
			{
				return RadarRamps.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Map", "js", "radar-ramp-tables.js")));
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
				view.SetHiddenLayers(pane, hidden);
			}
		}
	}
}
