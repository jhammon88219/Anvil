// ===== NATIVE-MAP (bolt-on) model field, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws ForeCast's model field (the Short Range section: HRRR future radar, updraft helicity tracks) as
// model-field.js does: each frame is the model's own grid of one-byte codes, coloured through a 256-colour table and
// stretched over a 128 x 80 lon / lat mesh, crisp cells, code 0 not drawn.
//
//     the model's grid (1799 x 1059 codes, row 0 south)   ->   NativeMaps MapImage on a MapImageMesh   ->   on the map
//
// • WHAT: MapService.ModelField (MapModelFieldMirror): the page's setModelField descriptor, opacity and panes. The
//   frame and mesh files are read from HrrrService's cache folder; ModelFieldMap (Core) reads the descriptor, builds the
//   colours (radar's own reflectivity table for future radar) and unpacks the codes.
// • ORDER: an image style layer under the basemap's boundaries and labels, over land and water, as model-field.js sits
//   under the first boundary layer. It is always in the style (empty while there is no field), so it keeps its place.
// • PLAYING: each step is a new descriptor; the frame on screen stays until the next is read, so there is no blank.
//   The mesh and the colours are kept and reused while they stay the same.
// • COMPARE WITH RADAR keeps the field out of some panes (setModelFieldPanes): the native view hides its layer in those
//   panes (NativeMaps SetHiddenLayers), with the same pane numbers as the page.

using System;
using System.IO;
using System.Linq;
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
		private MapModelFieldMirror? _nativeModelFieldMirror;
		private MapImage? _nativeModelImage;
		private (string Url, MapImageMesh Mesh)? _nativeModelMesh;
		private (string Key, ColorRgba[] Palette)? _nativeModelPalette;
		private int _nativeModelVersion;

		// Called once from InitNativeMap.
		private void InitNativeModelField()
		{
			if (_mapService is not MapService { ModelField: var field }) return;
			_nativeModelFieldMirror = field;
			field.Post = change =>
			{
				if (DispatcherQueue.HasThreadAccess) change();
				else DispatcherQueue.TryEnqueue(() => change());
			};
			field.PropertyChanged += (_, e) =>
			{
				if (NativeMapHost.View is not { } view) return;
				if (e.PropertyName == nameof(MapModelFieldMirror.Descriptor))
					_ = ReadNativeModelFrameAsync();
				else if (e.PropertyName == nameof(MapModelFieldMirror.Panes))
					ApplyNativeModelFieldPanes(view);
				else
					view.MapStyle = ComposeNativeStyle();
			};
		}

		// From OnNativeMapViewLoaded.
		private Task StartNativeModelFieldAsync(NativeMapView view)
		{
			ApplyNativeModelFieldPanes(view);
			return ReadNativeModelFrameAsync();
		}

		// Compare with radar: the field is left out of the panes the page leaves it out of (null = drawn in every pane).
		// NativeMaps numbers the panes as map.js does, so the page's pane numbers are used as they are.
		private void ApplyNativeModelFieldPanes(NativeMapView view)
		{
			var panes = _nativeModelFieldMirror?.Panes;
			for (var pane = 0; pane < PaneLayoutInfo.MaxPanes; pane++)
				view.SetHiddenLayers(pane, panes is null || panes.Contains(pane) ? null : new[] { NativeModelFieldLayerId });
		}

		private const string NativeModelFieldLayerId = "anvil-model-field";

		// Reads the descriptor's frame (and its mesh, the first time), then swaps it in. The old frame stays until then.
		private async Task ReadNativeModelFrameAsync()
		{
			var version = ++_nativeModelVersion;
			var json = _nativeModelFieldMirror?.Descriptor;
			if (json is null)
			{
				_nativeModelImage = null;
				if (NativeMapHost.View is { } cleared) cleared.MapStyle = ComposeNativeStyle();
				return;
			}
			try
			{
				var descriptor = ModelFieldMap.ReadDescriptor(json);
				var mesh = await NativeModelMeshAsync(descriptor.MeshUrl);
				var file = await File.ReadAllBytesAsync(NativeForecastPath(descriptor.Url));
				var codes = await Task.Run(() => ModelFieldMap.ReadCodes(file, descriptor.Width * descriptor.Height));
				var palette = NativeModelPalette(descriptor);
				if (version != _nativeModelVersion) return; // a newer step was asked for meanwhile
				_nativeModelImage = new MapImage(mesh, descriptor.Width, descriptor.Height, codes, palette);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
				or InvalidDataException or InvalidOperationException or ArgumentException or UriFormatException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the model field frame");
				return;
			}
			if (NativeMapHost.View is { } view) view.MapStyle = ComposeNativeStyle();
		}

		// The mesh is the same file for every frame of a model: read once, kept.
		private async Task<MapImageMesh> NativeModelMeshAsync(string url)
		{
			if (_nativeModelMesh is { } kept && kept.Url == url) return kept.Mesh;
			var text = await File.ReadAllTextAsync(NativeForecastPath(url));
			var mesh = await Task.Run(() =>
			{
				var read = ModelFieldMap.ReadMesh(text);
				var points = read.Points.Select(p => new GeoPoint(p.Longitude, p.Latitude)).ToList();
				return MapImageMesh.Lattice(read.Columns, read.Rows, points, read.Width, read.Height);
			});
			_nativeModelMesh = (url, mesh);
			return mesh;
		}

		// The colours, kept while the ramp and encoding stay the same (a run's steps share them).
		private ColorRgba[] NativeModelPalette(ModelFieldMap.Descriptor descriptor)
		{
			var key = $"{descriptor.Ramp}|{descriptor.Scale}|{descriptor.Offset}|{descriptor.Stops.Count}";
			if (_nativeModelPalette is { } kept && kept.Key == key) return kept.Palette;
			var palette = ModelFieldMap.Palette(descriptor).Select(c => new ColorRgba(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f)).ToArray();
			_nativeModelPalette = (key, palette);
			return palette;
		}

		// The page loads https://forecast/<model>/<run>/<file>; the same file sits under HrrrService's cache folder.
		private string NativeForecastPath(string url)
		{
			var relative = Uri.UnescapeDataString(new Uri(url).AbsolutePath).TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
			var path = Path.GetFullPath(Path.Combine(_hrrrService.CacheDirectory, relative));
			// Only files inside the cache folder: a URL never reaches anywhere else on disk.
			if (!path.StartsWith(Path.GetFullPath(_hrrrService.CacheDirectory), StringComparison.OrdinalIgnoreCase))
				throw new ArgumentException("The model field file is outside the forecast cache.", nameof(url));
			return path;
		}

		// The field's image layer, always present so it keeps its place (null image = nothing drawn). Which panes draw it is
		// ApplyNativeModelFieldPanes's.
		private ImageStyleLayer NativeModelFieldLayer()
		{
			var field = _nativeModelFieldMirror;
			var image = field is { Descriptor: not null } ? _nativeModelImage : null;
			return new ImageStyleLayer(NativeModelFieldLayerId, image) { Opacity = field?.Opacity ?? 1 };
		}
	}
}
