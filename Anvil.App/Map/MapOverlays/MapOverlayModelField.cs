// ===== THE MODEL FIELD (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws ForeCast's model field (the Short Range section: HRRR future radar, updraft helicity tracks) as
// model-field.js does: each frame is the model's own grid of one-byte codes, coloured through a 256-colour table and
// stretched over a 128 x 80 lon / lat mesh, crisp cells, code 0 not drawn.
//
//     the model's grid (1799 x 1059 codes, row 0 south)   ->   NativeMaps MapImage on a MapImageMesh   ->   on the map
//
// - WHAT: MapService.ModelField (MapModelFieldMirror): the page's setModelField descriptor, opacity and panes. The
//   frame and mesh files are read from HrrrService's cache folder; ModelFieldMap (Core) reads the descriptor, builds the
//   colours (radar's own reflectivity table for future radar) and unpacks the codes.
// - ORDER: an image style layer under the basemap's boundaries and labels, over land and water, as model-field.js sits
//   under the first boundary layer. It is always in the style (empty while there is no field), so it keeps its place.
// - PLAYING: each step is a new descriptor; the frame on screen stays until the next is read, so there is no blank.
//   The mesh and the colours are kept and reused while they stay the same.
// - COMPARE WITH RADAR keeps the field out of some panes (setModelFieldPanes): the native view hides its layer in those
//   panes, and the radar's in the others. That rule is the radar's (MapOverlayRadar.ApplyPaneLayers), which reads Panes
//   and is told by PanesChanged.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>ForeCast's model field as one image layer under the basemap's boundaries. See the file header.</summary>
	public sealed class MapOverlayModelField : MapOverlay
	{
		public const string LayerId = "anvil-model-field";

		private readonly MapModelFieldMirror? _field;
		private readonly IHrrrService _hrrrService;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;
		private MapImage? _image;
		private (string Url, MapImageMesh Mesh)? _mesh;
		private (string Key, ColorRgba[] Palette)? _palette;
		private int _version;

		/// <param name="field">The model field mirror, or null when the map service has none (then nothing is drawn).</param>
		public MapOverlayModelField(MapModelFieldMirror? field, IHrrrService hrrrService, NativeMapHost host, ILogger logger,
			DispatcherQueue dispatcher)
		{
			_field = field;
			_hrrrService = hrrrService;
			_host = host;
			_logger = logger;
			if (field is null) return;
			field.Post = change =>
			{
				if (dispatcher.HasThreadAccess) change();
				else dispatcher.TryEnqueue(() => change());
			};
			field.PropertyChanged += (_, e) =>
			{
				if (_host.View is null) return;
				if (e.PropertyName == nameof(MapModelFieldMirror.Descriptor))
					_ = ReadFrameAsync();
				else if (e.PropertyName == nameof(MapModelFieldMirror.Panes))
					PanesChanged?.Invoke(this, EventArgs.Empty);
				else
					RaiseChanged();
			};
		}

		public override MapOverlayZone Zone => MapOverlayZone.UnderBoundaries;

		/// <summary>Which panes draw the field (null = every pane).</summary>
		public IReadOnlyList<int>? Panes => _field?.Panes;

		/// <summary>Raised when Panes changed: the panes' hidden layers must be set again.</summary>
		public event EventHandler? PanesChanged;

		public override Task StartAsync(NativeMapView view) => ReadFrameAsync();

		// Reads the descriptor's frame (and its mesh, the first time), then swaps it in. The old frame stays until then.
		private async Task ReadFrameAsync()
		{
			var version = ++_version;
			var json = _field?.Descriptor;
			if (json is null)
			{
				_image = null;
				if (_host.View is not null) RaiseChanged();
				return;
			}
			try
			{
				var descriptor = ModelFieldMap.ReadDescriptor(json);
				var mesh = await MeshAsync(descriptor.MeshUrl);
				var file = await File.ReadAllBytesAsync(ForecastPath(descriptor.Url));
				var codes = await Task.Run(() => ModelFieldMap.ReadCodes(file, descriptor.Width * descriptor.Height));
				var palette = Palette(descriptor);
				if (version != _version) return; // a newer step was asked for meanwhile
				_image = new MapImage(mesh, descriptor.Width, descriptor.Height, codes, palette);
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
				or InvalidDataException or InvalidOperationException or ArgumentException or UriFormatException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the model field frame");
				return;
			}
			if (_host.View is not null) RaiseChanged();
		}

		// The mesh is the same file for every frame of a model: read once, kept.
		private async Task<MapImageMesh> MeshAsync(string url)
		{
			if (_mesh is { } kept && kept.Url == url) return kept.Mesh;
			var text = await File.ReadAllTextAsync(ForecastPath(url));
			var mesh = await Task.Run(() =>
			{
				var read = ModelFieldMap.ReadMesh(text);
				var points = read.Points.Select(p => new GeoPoint(p.Longitude, p.Latitude)).ToList();
				return MapImageMesh.Lattice(read.Columns, read.Rows, points, read.Width, read.Height);
			});
			_mesh = (url, mesh);
			return mesh;
		}

		// The colours, kept while the ramp and encoding stay the same (a run's steps share them).
		private ColorRgba[] Palette(ModelFieldMap.Descriptor descriptor)
		{
			var key = $"{descriptor.Ramp}|{descriptor.Scale}|{descriptor.Offset}|{descriptor.Stops.Count}";
			if (_palette is { } kept && kept.Key == key) return kept.Palette;
			var palette = ModelFieldMap.Palette(descriptor).Select(c => new ColorRgba(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f)).ToArray();
			_palette = (key, palette);
			return palette;
		}

		// The page loads https://forecast/<model>/<run>/<file>; the same file sits under HrrrService's cache folder.
		private string ForecastPath(string url)
		{
			var relative = Uri.UnescapeDataString(new Uri(url).AbsolutePath).TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
			var path = Path.GetFullPath(Path.Combine(_hrrrService.CacheDirectory, relative));
			// Only files inside the cache folder: a URL never reaches anywhere else on disk.
			if (!path.StartsWith(Path.GetFullPath(_hrrrService.CacheDirectory), StringComparison.OrdinalIgnoreCase))
				throw new ArgumentException("The model field file is outside the forecast cache.", nameof(url));
			return path;
		}

		// The field's image layer, always present so it keeps its place (null image = nothing drawn).
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var image = _field is { Descriptor: not null } ? _image : null;
			yield return new ImageStyleLayer(LayerId, image) { Opacity = _field?.Opacity ?? 1 };
		}
	}
}
