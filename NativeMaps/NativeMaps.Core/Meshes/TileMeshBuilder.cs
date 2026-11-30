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

		/// <summary>
		/// Whether meshes built for <paramref name="built"/> are still right for <paramref name="current"/>, for one source:
		/// the same kinds of layer read from it at the same positions, with the same source layers and filters. Colours,
		/// widths and opacities are applied when drawing, so changing them keeps the meshes; labels are compared whole.
		/// </summary>
		/// <remarks>
		/// Filters are compared as objects (the same instance), so an app that rebuilds its style often should keep its
		/// filters in fields rather than making new ones each time.
		/// </remarks>
		public static bool BuildsSameMeshes(MapStyle built, MapStyle current, string source) =>
			CompareLayers(built, current, source, (a, b) =>
				a.SourceLayer == b.SourceLayer
				&& ReferenceEquals(a.Filter, b.Filter)
				&& a switch
				{
					FillStyleLayer or LineStyleLayer or CircleStyleLayer => true,
					// An icon's shape, turn and shift are in the mesh; its opacity and alignment are applied when drawing.
					IconStyleLayer icon => (icon with { Opacity = ((IconStyleLayer)b).Opacity, Alignment = ((IconStyleLayer)b).Alignment }).Equals(b),
					_ => a.Equals(b),
				});

		/// <summary>
		/// Whether <paramref name="current"/> reads this source with the same kinds of layer at the same positions as
		/// <paramref name="built"/>, whatever they pick from it. Then meshes built for one still draw sensibly with the
		/// other while they are rebuilt (<see cref="TileMeshCache.Restyle"/>), as when only a filter moved on, such as a
		/// time filter following a replay.
		/// </summary>
		public static bool HasSameLayout(MapStyle built, MapStyle current, string source) =>
			CompareLayers(built, current, source, (_, _) => true);

		// Pairs up the two styles' layers for the source, which must sit at the same positions and be of the same kind,
		// and asks `same` about each pair.
		private static bool CompareLayers(MapStyle built, MapStyle current, string source, Func<SourceStyleLayer, SourceStyleLayer, bool> same)
		{
			ArgumentNullException.ThrowIfNull(built);
			ArgumentNullException.ThrowIfNull(current);
			if (ReferenceEquals(built, current))
				return true;
			var a = LayersReading(built, source);
			var b = LayersReading(current, source);
			if (a.Count != b.Count)
				return false;
			for (var i = 0; i < a.Count; i++)
			{
				var (indexA, layerA) = a[i];
				var (indexB, layerB) = b[i];
				if (indexA != indexB || layerA.GetType() != layerB.GetType() || !same(layerA, layerB))
					return false;
			}
			return true;
		}

		// A mesh records its layers by their position in the style, so positions are part of what must match.
		private static List<(int Index, SourceStyleLayer Layer)> LayersReading(MapStyle style, string source)
		{
			var layers = new List<(int Index, SourceStyleLayer Layer)>();
			for (var i = 0; i < style.Layers.Count; i++)
			{
				if (style.Layers[i] is SourceStyleLayer layer && layer.Source == source)
					layers.Add((i, layer));
			}
			return layers;
		}

		public TileMesh Build(TileCoord tile, MvtTile vectorTile)
		{
			ArgumentNullException.ThrowIfNull(vectorTile);
			var fillVertices = new List<Vector2>();
			var fillIndices = new List<uint>();
			var lineVertices = new List<LineVertex>();
			var lineIndices = new List<uint>();
			var circleVertices = new List<CircleVertex>();
			var circleIndices = new List<uint>();
			var iconVertices = new List<PlacedIconVertex>();
			var iconIndices = new List<uint>();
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
					case CircleStyleLayer circle:
					{
						var layer = vectorTile.GetLayer(circle.SourceLayer);
						if (layer == null)
							break;
						var start = circleIndices.Count;
						AddCircles(layer, circle.Filter, circleVertices, circleIndices);
						if (circleIndices.Count > start)
							draws.Add(new TileMeshDraw(styleIndex, TileMeshDrawKind.Circle, start, circleIndices.Count - start));
						break;
					}
					case IconStyleLayer icon:
					{
						var layer = vectorTile.GetLayer(icon.SourceLayer);
						if (layer == null)
							break;
						var start = iconIndices.Count;
						AddIcons(layer, icon, iconVertices, iconIndices);
						if (iconIndices.Count > start)
							draws.Add(new TileMeshDraw(styleIndex, TileMeshDrawKind.Icon, start, iconIndices.Count - start));
						break;
					}
				}
			}

			return new TileMesh(tile, fillVertices.ToArray(), fillIndices.ToArray(), lineVertices.ToArray(), lineIndices.ToArray(),
				circleVertices.ToArray(), circleIndices.ToArray(), iconVertices.ToArray(), iconIndices.ToArray(),
				draws.ToArray(), labels.ToArray(), lineLabels.ToArray());
		}

		// The layer's icon at each point of each matching point feature, shifted and turned for that feature. Only points
		// inside the tile, as for dots: icons are drawn whole, unclipped, by the tile that owns their point.
		private void AddIcons(MvtLayer layer, IconStyleLayer style, List<PlacedIconVertex> vertices, List<uint> indices)
		{
			var scale = (float)TileMesh.Extent / layer.Extent;
			var icon = style.Icon;
			if (icon.Indices.Count == 0)
				return;
			foreach (var feature in layer.Features)
			{
				if (feature.GeometryType != MvtGeometryType.Point || (style.Filter != null && !style.Filter.Matches(feature)))
					continue;
				var degrees = 0.0;
				if (style.RotationProperty != null && feature.TryGetProperty(style.RotationProperty, out var value) && value.TryGetDouble(out var turn))
					degrees = turn;
				var (sin, cos) = MathF.SinCos((float)(degrees * Math.PI / 180));
				feature.DecodeGeometry(_geometry);
				foreach (var point in _geometry.Points)
				{
					var position = new Vector2(point.X * scale, point.Y * scale);
					if (position.X < 0 || position.Y < 0 || position.X >= TileMesh.Extent || position.Y >= TileMesh.Extent)
						continue;
					var first = (uint)vertices.Count;
					foreach (var corner in icon.Vertices)
					{
						// Clockwise on a y-down plane: x right, y down.
						var shifted = corner.Offset + style.Offset;
						var turned = new Vector2(shifted.X * cos - shifted.Y * sin, shifted.X * sin + shifted.Y * cos);
						vertices.Add(new PlacedIconVertex(position, turned, corner.Color));
					}
					foreach (var index in icon.Indices)
						indices.Add(first + index);
				}
			}
		}

		// One square (four corners, two triangles) per point of each matching point feature. Only points inside the tile
		// are kept, not those in the margin it shares with its neighbours: the renderer draws dots without clipping them to
		// their tile, so each dot is drawn whole, once, by the tile that owns its point.
		private void AddCircles(MvtLayer layer, FeatureFilter? filter, List<CircleVertex> vertices, List<uint> indices)
		{
			var scale = (float)TileMesh.Extent / layer.Extent;
			foreach (var feature in layer.Features)
			{
				if (feature.GeometryType != MvtGeometryType.Point || (filter != null && !filter.Matches(feature)))
					continue;
				feature.DecodeGeometry(_geometry);
				foreach (var point in _geometry.Points)
				{
					var centre = new Vector2(point.X * scale, point.Y * scale);
					if (centre.X < 0 || centre.Y < 0 || centre.X >= TileMesh.Extent || centre.Y >= TileMesh.Extent)
						continue;
					var first = (uint)vertices.Count;
					vertices.Add(new CircleVertex(centre, new Vector2(-1, -1)));
					vertices.Add(new CircleVertex(centre, new Vector2(1, -1)));
					vertices.Add(new CircleVertex(centre, new Vector2(1, 1)));
					vertices.Add(new CircleVertex(centre, new Vector2(-1, 1)));
					indices.Add(first);
					indices.Add(first + 1);
					indices.Add(first + 2);
					indices.Add(first);
					indices.Add(first + 2);
					indices.Add(first + 3);
				}
			}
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
