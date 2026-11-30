using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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

		private IReadOnlyList<GeoJsonShape> _shapes = Array.Empty<GeoJsonShape>();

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
		public int ShapeCount => Volatile.Read(ref _shapes).Count;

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
			Volatile.Write(ref _shapes, shapes);
			TilesChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Removes every shape.</summary>
		public void Clear()
		{
			Volatile.Write(ref _shapes, Array.Empty<GeoJsonShape>());
			TilesChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <inheritdoc/>
		public ValueTask<byte[]?> GetTileAsync(TileCoord tile, CancellationToken cancellationToken = default)
		{
			if (tile.Z < MinZoom || tile.Z > MaxZoom)
				return ValueTask.FromResult<byte[]?>(null);
			var shapes = Volatile.Read(ref _shapes);
			return ValueTask.FromResult(shapes.Count == 0 ? null : GeoJsonTiler.Build(shapes, tile, LayerName));
		}
	}
}
