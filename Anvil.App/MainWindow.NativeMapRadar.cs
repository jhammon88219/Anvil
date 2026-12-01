// ===== NATIVE-MAP (bolt-on) radar, RADAR ENGINE V2 phase 1, 2026-12-01 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the radar loop with V2's C# decode (docs/radar-engine-v2-plan.md), following V1, which stays sealed:
//
//     V1 RadarLoopEngine ──► MapService radar calls ──► the page (still decodes and reports frames, so V1's loop runs as ever)
//                                    └──► MapService.Radar (MapRadarMirror): site, frame URLs by index, shown index, products
//                                               ▼
//     cached tilt file ──► RadarSweepReader (REF, lowest cut) ──► RadarSweepImage.Bin (one byte a gate on a polar grid)
//                                               ▼
//     NativeMaps ImageStyleLayer "anvil-radar": the shown frame's MapImage, the site's polar mesh, the ramp's palette
//
// • PHASE 1 = REFLECTIVITY. A pane showing another product draws no radar yet (its layer is hidden there).
// • ORDER: decodes run on background threads, the SHOWN frame first (radar.js Rule 1), then the rest by index. A
//   frame not decoded yet is not shown: the one on screen stays (radar.js pendingFrame), so the map never blanks,
//   and a retile's new tilt replaces each frame as it lands.
// • KEPT: one decoded image per frame URL in the loop (about 1.3 MB each), dropped when the URL leaves it; one mesh
//   per polar grid (a site and tilt geometry), shared by every frame on it; one palette per moment encoding.
// • PLACE: in the basemap with the model field, under the first boundary layer (radar.js beforeId keeps it under the
//   watches, warnings and boundaries).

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
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeRadarLayerId = "anvil-radar";

		// Decodes at once: a quarter of the cores, at least one, while the page still decodes the same frames beside them.
		private static readonly int NativeRadarDecoders = Math.Max(1, Environment.ProcessorCount / 4);

		private MapRadarMirror? _nativeRadarMirror;
		private MapImage? _nativeRadarImage;
		private readonly Dictionary<string, MapImage> _nativeRadarFrames = new();
		private readonly HashSet<string> _nativeRadarDecoding = new();
		private readonly ConcurrentDictionary<RadarPolarGrid, Lazy<MapImageMesh>> _nativeRadarMeshes = new();
		private readonly ConcurrentDictionary<(double Scale, double Offset), ColorRgba[]> _nativeRadarPalettes = new();
		private Lazy<RadarRamp?>? _nativeRadarReflectivityRamp;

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
			_nativeRadarReflectivityRamp = new Lazy<RadarRamp?>(ReadNativeReflectivityRamp, LazyThreadSafetyMode.ExecutionAndPublication);
			radar.PropertyChanged += OnNativeRadarChanged;
		}

		private void OnNativeRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (NativeMapHost.View is not { } view) return;
			switch (e.PropertyName)
			{
				case nameof(MapRadarMirror.Loop):
					// A new loop (or none): the old site's frames are not shown again, as radar.js removes its layer.
					_nativeRadarImage = null;
					view.MapStyle = ComposeNativeStyle();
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
					break;
			}
		}

		// From OnNativeMapViewLoaded: decode what the loop already holds and show its frame.
		private void StartNativeRadar(NativeMapView view)
		{
			ApplyNativePaneLayers(view);
			SyncNativeRadarFrames();
		}

		// From OnNativeMapViewUnloaded: MapLibre draws the radar again, so the native copies go.
		private void StopNativeRadar()
		{
			_nativeRadarFrames.Clear();
			_nativeRadarImage = null;
		}

		// The loop's frame list changed: forget decodes for URLs it no longer has, decode the ones it gained.
		private void SyncNativeRadarFrames()
		{
			if (_nativeRadarMirror is not { } radar || NativeMapHost.View is not { } view) return;
			var wanted = radar.Frames.OfType<string>().ToHashSet();
			foreach (var url in _nativeRadarFrames.Keys.Where(u => !wanted.Contains(u)).ToList())
				_nativeRadarFrames.Remove(url);
			ShowNativeRadarFrame(view);
			PumpNativeRadarDecodes();
		}

		// The shown frame, once decoded; until then the frame on screen stays.
		private void ShowNativeRadarFrame(NativeMapView view)
		{
			if (_nativeRadarMirror?.ShownUrl is not { } url || !_nativeRadarFrames.TryGetValue(url, out var image)) return;
			if (ReferenceEquals(image, _nativeRadarImage)) return;
			_nativeRadarImage = image;
			view.MapStyle = ComposeNativeStyle();
		}

		// Starts decodes up to the limit: the shown frame first, then the rest by index.
		private void PumpNativeRadarDecodes()
		{
			if (_nativeRadarMirror is not { Site: { } site } radar || NativeMapHost.View is null) return;
			while (_nativeRadarDecoding.Count < NativeRadarDecoders)
			{
				var next = radar.ShownUrl is { } shown && NeedsNativeRadarDecode(shown)
					? shown
					: radar.Frames.FirstOrDefault(u => u is not null && NeedsNativeRadarDecode(u));
				if (next is null) return;
				_nativeRadarDecoding.Add(next);
				_ = DecodeNativeRadarFrameAsync(next, site.Latitude, site.Longitude);
			}
		}

		private bool NeedsNativeRadarDecode(string url) => !_nativeRadarFrames.ContainsKey(url) && !_nativeRadarDecoding.Contains(url);

		private async Task DecodeNativeRadarFrameAsync(string url, double siteLatitude, double siteLongitude)
		{
			MapImage? image = null;
			try
			{
				var path = NativeRadarPath(url);
				image = await Task.Run(() => DecodeNativeRadarFrame(path, siteLatitude, siteLongitude));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or UriFormatException
				or InvalidDataException or FormatException or IndexOutOfRangeException)
			{
				_logger.LogWarning(ex, "Radar V2 could not decode {Frame}", Path.GetFileName(url));
			}
			finally
			{
				_nativeRadarDecoding.Remove(url);
			}
			// Kept only while the loop still holds the frame (a new loop or a retile may have moved on).
			if (image is not null && _nativeRadarMirror is { } radar && radar.Frames.Contains(url) && NativeMapHost.View is { } view)
			{
				_nativeRadarFrames[url] = image;
				if (radar.ShownUrl == url || _nativeRadarImage is null && radar.ShownUrl is null)
				{
					_nativeRadarImage = image;
					view.MapStyle = ComposeNativeStyle();
				}
			}
			PumpNativeRadarDecodes();
		}

		// Off the UI thread: the file's reflectivity, binned onto the site's grid, as a NativeMaps image.
		private MapImage? DecodeNativeRadarFrame(string path, double siteLatitude, double siteLongitude)
		{
			if (_nativeRadarReflectivityRamp?.Value is not { } ramp) return null;
			var bytes = File.ReadAllBytes(path);
			if (RadarSweepReader.ReadLowestCut(bytes, "REF") is not { } sweep) return null;
			// Reflectivity is an 8-bit moment: its raw codes are the image's codes.
			var (grid, codes) = RadarSweepImage.Bin(sweep, siteLatitude, siteLongitude, code => (byte)Math.Min(code, (ushort)255));
			var mesh = _nativeRadarMeshes.GetOrAdd(grid, g => new Lazy<MapImageMesh>(() => NativeRadarMesh(g))).Value;
			var palette = _nativeRadarPalettes.GetOrAdd((sweep.Scale, sweep.Offset), key =>
				RadarRamps.Palette(ramp, key.Scale, key.Offset, RadarRamps.MinReflectivity)
					.Select(c => new ColorRgba(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f)).ToArray());
			return new MapImage(mesh, grid.Gates, grid.Rows, codes, palette);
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
		private RadarRamp? ReadNativeReflectivityRamp()
		{
			try
			{
				var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Map", "js", "radar-ramp-tables.js"));
				return RadarRamps.Read(text).Ramps["reflectivity"];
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

		// The radar's image layer, always present so it keeps its place (null image = nothing drawn).
		private ImageStyleLayer NativeRadarLayer() =>
			new(NativeRadarLayerId, _nativeRadarImage) { Opacity = _nativeRadarMirror?.Opacity ?? 1 };

		// Per pane: the model field where Compare with radar leaves it out; the radar where the pane's product is not drawn
		// natively yet, and where Compare puts the model instead (map.js hides level2-radar in the model's panes).
		private void ApplyNativePaneLayers(NativeMapView view)
		{
			var modelPanes = _nativeModelFieldMirror?.Panes;
			var products = _nativeRadarMirror?.PaneProducts;
			for (var pane = 0; pane < PaneLayoutInfo.MaxPanes; pane++)
			{
				var hidden = new List<string>();
				if (modelPanes is not null && !modelPanes.Contains(pane))
					hidden.Add(NativeModelFieldLayerId);
				if (modelPanes is not null && modelPanes.Contains(pane))
					hidden.Add(NativeRadarLayerId);
				if (products is not null && pane < products.Count && products[pane] != "reflectivity")
					hidden.Add(NativeRadarLayerId);
				view.SetHiddenLayers(pane, hidden);
			}
		}
	}
}
