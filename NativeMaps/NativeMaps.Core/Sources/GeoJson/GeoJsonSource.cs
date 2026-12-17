using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Sources.GeoJson
{
	/// <summary>
	/// Shows an app's own shapes on the map: points, lines and polygons given as GeoJSON, replaced whenever the app has
	/// new data. It hands out vector tiles like any other source, so its shapes are styled with the same style layers
	/// (fills, lines, labels, filters on properties) as the basemap.
	/// </summary>
	/// <remarks>
	/// <para>
	/// All features land in ONE tile layer, named <see cref="LayerName"/>; style layers read it as their source layer and
	/// tell features apart with filters on their properties (for example <c>FeatureFilter.Is("kind", "warning")</c>).
	/// </para>
	/// <para>
	/// Tiles are cut on demand from the parsed data, so new data costs one parse, and only the tiles on screen are cut.
	/// Meant for app-sized data (hundreds to a few thousand features); a large dataset is better served pre-tiled, as a
	/// PMTiles file. Coordinates are longitude, latitude (WGS 84), as GeoJSON specifies.
	/// </para>
	/// </remarks>
	public sealed class GeoJsonSource : IChangingTileSource
	{
		/// <summary>The tile layer name used when none is given.</summary>
		public const string DefaultLayerName = "features";

		// How many cut tiles to keep before starting over (a few screens' worth across a few zooms).
		private const int KeptTiles = 512;

		private Snapshot _data = new(Array.Empty<GeoJsonShape>());

		// The current shapes and the tiles cut from them so far. Cut tiles are kept because a style whose filter keeps
		// changing (a replay's time filter) asks for the same tiles again and again while the data stays the same.
		// New data is a new snapshot, so a tile cut from old data can never be handed out.
		private sealed class Snapshot(IReadOnlyList<GeoJsonShape> shapes)
		{
			public IReadOnlyList<GeoJsonShape> Shapes { get; } = shapes;

			public System.Collections.Concurrent.ConcurrentDictionary<TileCoord, byte[]?> Tiles { get; } = new();
		}

		/// <param name="layerName">The tile layer every feature lands in: what style layers name as their source layer.</param>
		/// <param name="maxZoom">
		/// The deepest zoom tiles are cut at; deeper views enlarge those tiles. At 16 a tile's grid is finer than a metre.
		/// </param>
		public GeoJsonSource(string layerName = DefaultLayerName, int maxZoom = 16)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(layerName);
			if (maxZoom < 0 || maxZoom > TileCoord.MaxZoom)
				throw new ArgumentOutOfRangeException(nameof(maxZoom));
			LayerName = layerName;
			MaxZoom = maxZoom;
		}

		public string LayerName { get; }

		public int MinZoom => 0;

		public int MaxZoom { get; }

		/// <summary>How many shapes the current data holds (a feature mixing kinds counts once per kind).</summary>
		public int ShapeCount => Volatile.Read(ref _data).Shapes.Count;

		/// <inheritdoc/>
		public event EventHandler? TilesChanged;

		/// <summary>
		/// Replaces everything shown with this GeoJSON: a FeatureCollection, a Feature, or a bare geometry. Safe from any
		/// thread; parsing happens on the calling thread, so call it off the UI thread for big data.
		/// </summary>
		/// <exception cref="InvalidDataException">The text is not GeoJSON. The previous data stays shown.</exception>
		public void SetData(string geoJson)
		{
			ArgumentNullException.ThrowIfNull(geoJson);
			SetData(Encoding.UTF8.GetBytes(geoJson));
		}

		/// <inheritdoc cref="SetData(string)"/>
		/// <param name="utf8GeoJson">The GeoJSON as UTF-8 bytes, such as a file's contents.</param>
		public void SetData(ReadOnlyMemory<byte> utf8GeoJson)
		{
			var shapes = GeoJsonReader.Read(utf8GeoJson);
			Volatile.Write(ref _data, new Snapshot(shapes));
			TilesChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Removes every shape.</summary>
		public void Clear()
		{
			Volatile.Write(ref _data, new Snapshot(Array.Empty<GeoJsonShape>()));
			TilesChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>
		/// The outlines of the polygons whose properties match, at full detail: every ring (holes too), the first point not
		/// repeated at its end. For placing something against a shape on the map, such as a line to its edge; a feature hit
		/// carries no geometry, and a tile's is cut to the tile. Looks at every shape, so ask when something changed, not on
		/// every frame.
		/// </summary>
		public IReadOnlyList<IReadOnlyList<GeoPoint>> GetOutlines(Func<IReadOnlyDictionary<string, object>, bool> matches)
		{
			ArgumentNullException.ThrowIfNull(matches);
			var outlines = new List<IReadOnlyList<GeoPoint>>();
			foreach (var shape in Volatile.Read(ref _data).Shapes)
			{
				if (shape.Kind != MvtGeometryType.Polygon)
					continue;
				var properties = new Dictionary<string, object>(shape.Properties.Length);
				foreach (var (key, value) in shape.Properties)
					properties[key] = value;
				if (!matches(properties))
					continue;
				foreach (var part in shape.Parts)
				{
					var ring = new GeoPoint[part.Length / 2];
					for (var i = 0; i < ring.Length; i++)
						ring[i] = WebMercator.ToGeo(new WorldPoint(part[2 * i], part[2 * i + 1]));
					outlines.Add(ring);
				}
			}
			return outlines;
		}

		/// <inheritdoc/>
		public ValueTask<byte[]?> GetTileAsync(TileCoord tile, CancellationToken cancellationToken = default)
		{
			if (tile.Z < MinZoom || tile.Z > MaxZoom)
				return ValueTask.FromResult<byte[]?>(null);
			var data = Volatile.Read(ref _data);
			if (data.Shapes.Count == 0)
				return ValueTask.FromResult<byte[]?>(null);
			if (data.Tiles.TryGetValue(tile, out var kept))
				return ValueTask.FromResult(kept);
			var bytes = GeoJsonTiler.Build(data.Shapes, tile, LayerName);
			if (data.Tiles.Count >= KeptTiles)
				data.Tiles.Clear();
			data.Tiles[tile] = bytes;
			return ValueTask.FromResult(bytes);
		}
	}
}
