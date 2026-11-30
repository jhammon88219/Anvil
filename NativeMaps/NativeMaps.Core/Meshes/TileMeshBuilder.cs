using System;
using System.Collections.Generic;
using System.Numerics;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Tessellation;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Meshes
{
	/// <summary>
	/// Turns a decoded vector tile from one source into a <see cref="TileMesh"/> for a given style: for each style layer
	/// that reads from that source, in order, it picks the matching features, triangulates polygons, tessellates lines
	/// and collects labels, and records the index ranges.
	/// </summary>
	/// <remarks>
	/// Polygon rings come in the order the tile stores them: an outer ring (positive area), then its holes (negative),
	/// then the next outer ring. That is how rings are grouped into polygons here.
	/// Not thread-safe: it reuses scratch buffers between features. Use one builder per thread.
	/// </remarks>
	public sealed class TileMeshBuilder
	{
		private readonly MapStyle _style;
		private readonly string _source;
		private readonly MvtGeometryBuffer _geometry = new();
		private readonly LineTessellator _lineTessellator = new();
		private readonly List<Vector2> _ring = new();
		private readonly List<Vector2> _polygon = new();
		private readonly List<int> _holeStarts = new();

		/// <param name="style">The style to build for.</param>
		/// <param name="source">The name of the source the tiles come from; only style layers naming it are built.</param>
		public TileMeshBuilder(MapStyle style, string source)
		{
			ArgumentNullException.ThrowIfNull(style);
			ArgumentNullException.ThrowIfNull(source);
			_style = style;
			_source = source;
		}

		public TileMesh Build(TileCoord tile, MvtTile vectorTile)
		{
			ArgumentNullException.ThrowIfNull(vectorTile);
			var fillVertices = new List<Vector2>();
			var fillIndices = new List<uint>();
			var lineVertices = new List<LineVertex>();
			var lineIndices = new List<uint>();
			var draws = new List<TileMeshDraw>();
			var labels = new List<TileLabel>();
			var lineLabels = new List<TileLineLabel>();

			for (var styleIndex = 0; styleIndex < _style.Layers.Count; styleIndex++)
			{
				if (_style.Layers[styleIndex] is not SourceStyleLayer sourceLayer || sourceLayer.Source != _source)
					continue;
				switch (sourceLayer)
				{
					case SymbolStyleLayer symbol:
					{
						var layer = vectorTile.GetLayer(symbol.SourceLayer);
						if (layer == null)
							break;
						if (symbol.Placement == SymbolPlacement.Line)
							AddLineLabels(layer, symbol, styleIndex, lineLabels);
						else
							AddLabels(layer, symbol, styleIndex, labels);
						break;
					}
					case FillStyleLayer fill:
					{
						var layer = vectorTile.GetLayer(fill.SourceLayer);
						if (layer == null)
							break;
						var start = fillIndices.Count;
						AddFills(layer, fill.Filter, fillVertices, fillIndices);
						if (fillIndices.Count > start)
							draws.Add(new TileMeshDraw(styleIndex, TileMeshDrawKind.Fill, start, fillIndices.Count - start));
						break;
					}
					case LineStyleLayer line:
					{
						var layer = vectorTile.GetLayer(line.SourceLayer);
						if (layer == null)
							break;
						var start = lineIndices.Count;
						AddLines(layer, line.Filter, lineVertices, lineIndices);
						if (lineIndices.Count > start)
							draws.Add(new TileMeshDraw(styleIndex, TileMeshDrawKind.Line, start, lineIndices.Count - start));
						break;
					}
				}
			}

			return new TileMesh(tile, fillVertices.ToArray(), fillIndices.ToArray(), lineVertices.ToArray(), lineIndices.ToArray(), draws.ToArray(), labels.ToArray(), lineLabels.ToArray());
		}

		// Point labels: one per point of each matching point feature that has the text property.
		private void AddLabels(MvtLayer layer, SymbolStyleLayer symbol, int styleIndex, List<TileLabel> labels)
		{
			var scale = (float)TileMesh.Extent / layer.Extent;
			foreach (var feature in layer.Features)
			{
				if (feature.GeometryType != MvtGeometryType.Point || !TryGetLabelText(feature, symbol, out var text, out var sortKey))
					continue;
				feature.DecodeGeometry(_geometry);
				foreach (var point in _geometry.Points)
					labels.Add(new TileLabel(styleIndex, text, new Vector2(point.X * scale, point.Y * scale), sortKey));
			}
		}

		// Line labels: one per line of each matching line feature that has the text property, keeping the line's path.
		private void AddLineLabels(MvtLayer layer, SymbolStyleLayer symbol, int styleIndex, List<TileLineLabel> labels)
		{
			var scale = (float)TileMesh.Extent / layer.Extent;
			foreach (var feature in layer.Features)
			{
				if (feature.GeometryType != MvtGeometryType.LineString || !TryGetLabelText(feature, symbol, out var text, out var sortKey))
					continue;
				feature.DecodeGeometry(_geometry);
				for (var part = 0; part < _geometry.PartCount; part++)
				{
					var line = _geometry.GetPart(part);
					if (line.Length < 2)
						continue;
					var path = new Vector2[line.Length];
					for (var i = 0; i < line.Length; i++)
						path[i] = new Vector2(line[i].X * scale, line[i].Y * scale);
					labels.Add(new TileLineLabel(styleIndex, text, path, sortKey));
				}
			}
		}

		private static bool TryGetLabelText(in MvtFeature feature, SymbolStyleLayer symbol, out string text, out double sortKey)
		{
			text = string.Empty;
			sortKey = 0;
			if (symbol.Filter != null && !symbol.Filter.Matches(feature))
				return false;
			if (!feature.TryGetProperty(symbol.TextField, out var value))
				return false;
			text = value.ToString().Trim();
			if (text.Length == 0)
				return false;
			if (symbol.Uppercase)
				text = text.ToUpperInvariant();
			if (symbol.SortKey != null && feature.TryGetProperty(symbol.SortKey, out var rank))
				rank.TryGetDouble(out sortKey);
			else if (symbol.SortKeyFallback != null && feature.TryGetProperty(symbol.SortKeyFallback, out var fallbackRank))
				fallbackRank.TryGetDouble(out sortKey);
			return true;
		}

		private void AddFills(MvtLayer layer, FeatureFilter? filter, List<Vector2> vertices, List<uint> indices)
		{
			var scale = (float)TileMesh.Extent / layer.Extent;
			foreach (var feature in layer.Features)
			{
				if (feature.GeometryType != MvtGeometryType.Polygon || (filter != null && !filter.Matches(feature)))
					continue;
				feature.DecodeGeometry(_geometry);

				_polygon.Clear();
				_holeStarts.Clear();
				for (var part = 0; part < _geometry.PartCount; part++)
				{
					var ring = _geometry.GetPart(part);
					var area = MvtGeometryBuffer.TwiceSignedArea(ring);
					if (area == 0 || ring.Length < 3)
						continue;
					if (area > 0)
					{
						// A new outer ring: the previous polygon (with its holes) is complete.
						FlushPolygon(vertices, indices);
					}
					else if (_polygon.Count == 0)
					{
						continue; // a hole with no outer ring before it
					}
					else
					{
						_holeStarts.Add(_polygon.Count);
					}
					foreach (var point in ring)
						_polygon.Add(new Vector2(point.X * scale, point.Y * scale));
				}
				FlushPolygon(vertices, indices);
			}
		}

		private void FlushPolygon(List<Vector2> vertices, List<uint> indices)
		{
			if (_polygon.Count >= 3)
			{
				var points = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_polygon);
				var holes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_holeStarts);
				PolygonTriangulator.Triangulate(points, holes, indices, (uint)vertices.Count);
				vertices.AddRange(_polygon);
			}
			_polygon.Clear();
			_holeStarts.Clear();
		}

		private void AddLines(MvtLayer layer, FeatureFilter? filter, List<LineVertex> vertices, List<uint> indices)
		{
			var scale = (float)TileMesh.Extent / layer.Extent;
			foreach (var feature in layer.Features)
			{
				var closed = feature.GeometryType == MvtGeometryType.Polygon;
				if ((feature.GeometryType != MvtGeometryType.LineString && !closed) || (filter != null && !filter.Matches(feature)))
					continue;
				feature.DecodeGeometry(_geometry);

				for (var part = 0; part < _geometry.PartCount; part++)
				{
					_ring.Clear();
					foreach (var point in _geometry.GetPart(part))
						_ring.Add(new Vector2(point.X * scale, point.Y * scale));
					_lineTessellator.Tessellate(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_ring), closed, vertices, indices);
				}
			}
		}
	}
}
