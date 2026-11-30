using System;
using System.Collections.Generic;
using System.Numerics;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Text;

namespace NativeMaps.Core.Labels
{
	/// <summary>
	/// Decides, every frame, which labels to show and where: it projects each tile's label points and lines onto the
	/// screen, lays out the text, and keeps a label only if it does not overlap one already placed.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Order decides who wins: symbol style layers go from the top of the style down (so a style lists its most
	/// important labels last, as MapLibre does), and within a layer by the layer's sort key, lowest first, then by
	/// distance from the view's center. The same view therefore always gives the same labels.
	/// </para>
	/// <para>
	/// Point labels are straight text centred on their point. Line labels (street names) follow their line: candidate
	/// anchors are spaced along the line in tile coordinates, so they stay put on the map while it moves, and the text is
	/// laid out letter by letter along the line's on-screen path, turned to read left to right, and skipped where the line
	/// bends too sharply under it or is too short. Each letter gets its own collision box, so a curved name only blocks
	/// the space it covers. A name already shown nearby is not repeated within the layer's spacing.
	/// </para>
	/// <para>
	/// A label is only taken from the tile that owns its point or anchor. Tiles repeat nearby features in a margin past
	/// their edges, and stand-in parent tiles overlap their children, so this keeps one copy of each label. Shaped text
	/// is cached, since the same names appear frame after frame. Not thread-safe: use it from the render thread.
	/// </para>
	/// </remarks>
	public sealed class LabelPlacer
	{
		// More shaped strings than any view needs; past this the cache starts again.
		private const int MaxCachedShapes = 8192;

		// A letter turned more than about 95 degrees from reading left to right counts as upside down. The few degrees
		// past 90 keep labels on vertical roads, which can read either way.
		private const float UpsideDownCosine = -0.1f;

		private readonly ITextEngine _engine;
		private readonly Dictionary<(string Text, string Font), ShapedText> _shapes = new();
		private readonly CollisionGrid _grid = new();
		private readonly List<Candidate> _candidates = new();
		private readonly List<PlacedLabel> _placed = new();
		private readonly Dictionary<string, List<Vector2>> _placedLineAnchors = new();
		private readonly List<Vector2> _screenPath = new();
		private readonly List<float> _screenDistances = new();
		private float _viewportWidth;
		private float _viewportHeight;

		public LabelPlacer(ITextEngine engine)
		{
			ArgumentNullException.ThrowIfNull(engine);
			_engine = engine;
		}

		/// <summary>Forgets cached text measurements; call it when a font changes.</summary>
		public void ClearCache() => _shapes.Clear();

		/// <summary>The labels to draw this frame, most important first.</summary>
		public IReadOnlyList<PlacedLabel> Place(MapCamera camera, MapStyle style, IEnumerable<(VisibleTile Tile, TileMesh Mesh)> tiles)
		{
			ArgumentNullException.ThrowIfNull(camera);
			ArgumentNullException.ThrowIfNull(style);
			ArgumentNullException.ThrowIfNull(tiles);

			_placed.Clear();
			_grid.Reset(camera.ViewportWidth, camera.ViewportHeight);
			var zoom = camera.Zoom;

			var tileList = tiles as IReadOnlyCollection<(VisibleTile Tile, TileMesh Mesh)> ?? new List<(VisibleTile, TileMesh)>(tiles);
			for (var styleIndex = style.Layers.Count - 1; styleIndex >= 0; styleIndex--)
			{
				if (style.Layers[styleIndex] is not SymbolStyleLayer symbol || !symbol.IsVisibleAt(zoom))
					continue;
				var size = symbol.TextSize.Evaluate(zoom);
				if (size <= 0)
					continue;

				_candidates.Clear();
				if (symbol.Placement == SymbolPlacement.Line)
					CollectLineCandidates(camera, tileList, styleIndex, symbol, size);
				else
					CollectPointCandidates(camera, tileList, styleIndex, symbol, size);
				_candidates.Sort(static (a, b) =>
				{
					var bySortKey = a.SortKey.CompareTo(b.SortKey);
					return bySortKey != 0 ? bySortKey : a.Distance.CompareTo(b.Distance);
				});

				foreach (var list in _placedLineAnchors.Values)
					list.Clear();
				foreach (var candidate in _candidates)
				{
					if (symbol.Placement == SymbolPlacement.Line && RepeatsNearby(candidate, symbol.Spacing))
						continue;
					// An overlapping point label is placed whatever is there, and takes no room from later labels.
					var overlaps = symbol.AllowOverlap && symbol.Placement == SymbolPlacement.Point;
					if (!overlaps && !_grid.TryInsertAll(candidate.Boxes))
						continue;
					_placed.Add(candidate.Label);
					if (symbol.Placement == SymbolPlacement.Line)
						RememberLineAnchor(candidate);
				}
			}
			return _placed;
		}

		private void CollectPointCandidates(MapCamera camera, IReadOnlyCollection<(VisibleTile Tile, TileMesh Mesh)> tiles, int styleIndex, SymbolStyleLayer symbol, double size)
		{
			var width = camera.ViewportWidth;
			var height = camera.ViewportHeight;
			var margin = symbol.Padding.Evaluate(camera.Zoom) + symbol.HaloWidth;

			foreach (var (visible, mesh) in tiles)
			{
				foreach (var label in mesh.Labels)
				{
					if (label.StyleLayerIndex != styleIndex || !InsideTile(label.Position))
						continue;
					if (!camera.TryWorldToScreen(ToWorld(visible, label.Position), out var x, out var y))
						continue;

					var shaped = Shape(label.Text, symbol.Font);
					var textWidth = shaped.Width * size;
					var textHeight = (shaped.Ascent + shaped.Descent) * size;

					// The text box's top-left corner, from the anchor and the shift. The baseline is the box top plus the ascent.
					var left = symbol.Anchor switch
					{
						LabelAnchor.Left => x,
						LabelAnchor.Right => x - textWidth,
						_ => x - textWidth / 2,
					} + symbol.Offset.X;
					var top = symbol.Anchor switch
					{
						LabelAnchor.Top => y,
						LabelAnchor.Bottom => y - textHeight,
						_ => y - textHeight / 2,
					} + symbol.Offset.Y;
					var box = new ScreenBox(left - margin, top - margin, left + textWidth + margin, top + textHeight + margin);
					if (box.Right < 0 || box.Bottom < 0 || box.Left > width || box.Top > height)
						continue;

					var baseline = top + shaped.Ascent * size;
					var placed = new PlacedLabel(symbol, shaped, (float)left, (float)baseline, (float)size);
					_candidates.Add(new Candidate(placed, [box], label.SortKey, DistanceFromCenter(camera, x, y), label.Text, new Vector2((float)x, (float)y)));
				}
			}
		}

		private void CollectLineCandidates(MapCamera camera, IReadOnlyCollection<(VisibleTile Tile, TileMesh Mesh)> tiles, int styleIndex, SymbolStyleLayer symbol, double size)
		{
			// Anchors are spaced in tile units at the tile's own scale (512 pixels to a tile), so they stay fixed to the map.
			var spacing = (float)(symbol.Spacing * TileMesh.Extent / MapCamera.TileSize);

			foreach (var (visible, mesh) in tiles)
			{
				foreach (var label in mesh.LineLabels)
				{
					if (label.StyleLayerIndex != styleIndex || label.Path.Count < 2)
						continue;
					if (!ProjectPath(camera, visible, label.Path))
						continue;

					var shaped = Shape(label.Text, symbol.Font);
					var length = PathLength(label.Path);
					if (length <= 0)
						continue;

					// One anchor in the middle of a short line; otherwise every "spacing", starting half a spacing in.
					var first = length < spacing ? length / 2 : spacing / 2;
					var step = length < spacing ? float.MaxValue : spacing;
					for (var along = first; along < length; along += step)
					{
						var (segment, fraction) = Locate(label.Path, along);
						var anchor = Vector2.Lerp(label.Path[segment], label.Path[segment + 1], fraction);
						if (!InsideTile(anchor))
							continue;

						// The same spot on the on-screen path: same segment, same fraction along it.
						var screenAnchor = _screenDistances[segment] + fraction * (_screenDistances[segment + 1] - _screenDistances[segment]);
						var layout = LayOutAlongPath(shaped, size, screenAnchor, symbol, camera.Zoom);
						if (layout == null)
							continue;

						var (glyphs, boxes) = layout.Value;
						var anchorPoint = PointAt(screenAnchor).Point;
						var placed = new PlacedLabel(symbol, shaped, 0, 0, (float)size, glyphs);
						_candidates.Add(new Candidate(placed, boxes, label.SortKey, DistanceFromCenter(camera, anchorPoint.X, anchorPoint.Y), label.Text, anchorPoint));
						if (step == float.MaxValue)
							break;
					}
				}
			}
		}

		// Places each letter along the on-screen path, centred on the anchor. Null if the text runs off either end of the
		// path, off the screen entirely, or over a bend sharper than the layer allows.
		private (PlacedGlyph[] Glyphs, ScreenBox[] Boxes)? LayOutAlongPath(ShapedText shaped, double size, float anchor, SymbolStyleLayer symbol, double zoom)
		{
			var textWidth = (float)(shaped.Width * size);
			var start = anchor - textWidth / 2;
			var end = anchor + textWidth / 2;
			if (start < 0 || end > _screenDistances[^1] || shaped.Glyphs.Count == 0)
				return null;

			// Read left to right: if the path runs leftward here, lay the text from the far end back, turned around.
			var reversed = PointAt(end).Point.X < PointAt(start).Point.X;
			var maxBend = (float)(symbol.MaxAngle * Math.PI / 180);
			var halfHeight = (shaped.Ascent + shaped.Descent) * size / 2;
			// The baseline sits below the line by enough to centre the text's height on it.
			var baselineShift = (float)((shaped.Ascent - shaped.Descent) / 2 * size);
			var margin = symbol.Padding.Evaluate(zoom) + symbol.HaloWidth;

			var glyphs = new PlacedGlyph[shaped.Glyphs.Count];
			var boxes = new ScreenBox[shaped.Glyphs.Count];
			var anyOnScreen = false;
			var previousAngle = 0f;
			for (var i = 0; i < shaped.Glyphs.Count; i++)
			{
				var glyph = shaped.Glyphs[i];
				var advance = (i + 1 < shaped.Glyphs.Count ? shaped.Glyphs[i + 1].X : shaped.Width) - glyph.X;
				var middle = (float)((glyph.X + advance / 2) * size);
				var (point, angle) = PointAt(reversed ? end - middle : start + middle);
				if (reversed)
					angle += MathF.PI;

				if (i > 0 && Math.Abs(WrapAngle(angle - previousAngle)) > maxBend)
					return null;
				// Small bends can add up along a curving road until a letter points backwards; skip such placements.
				if (MathF.Cos(angle) < UpsideDownCosine)
					return null;
				previousAngle = angle;

				var along = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
				var down = new Vector2(-along.Y, along.X);
				var pen = point - along * (float)(advance * size / 2) + down * baselineShift;
				glyphs[i] = new PlacedGlyph(i, pen, angle);

				var reach = Math.Max(advance * size / 2, halfHeight) + margin;
				boxes[i] = new ScreenBox(point.X - reach, point.Y - reach, point.X + reach, point.Y + reach);
				anyOnScreen |= point.X >= 0 && point.Y >= 0 && point.X <= _viewportWidth && point.Y <= _viewportHeight;
			}
			return anyOnScreen ? (glyphs, boxes) : null;
		}

		// Projects a tile path to the screen into _screenPath, with running distances in _screenDistances. False if any
		// point is behind the camera.
		private bool ProjectPath(MapCamera camera, VisibleTile visible, IReadOnlyList<Vector2> path)
		{
			_viewportWidth = (float)camera.ViewportWidth;
			_viewportHeight = (float)camera.ViewportHeight;
			_screenPath.Clear();
			_screenDistances.Clear();
			var total = 0f;
			for (var i = 0; i < path.Count; i++)
			{
				if (!camera.TryWorldToScreen(ToWorld(visible, path[i]), out var x, out var y))
					return false;
				var point = new Vector2((float)x, (float)y);
				if (i > 0)
					total += Vector2.Distance(_screenPath[^1], point);
				_screenPath.Add(point);
				_screenDistances.Add(total);
			}
			return true;
		}

		// The point and direction at a distance along the projected path.
		private (Vector2 Point, float Angle) PointAt(float distance)
		{
			var segment = 0;
			while (segment < _screenPath.Count - 2 && _screenDistances[segment + 1] < distance)
				segment++;
			var a = _screenPath[segment];
			var b = _screenPath[segment + 1];
			var length = _screenDistances[segment + 1] - _screenDistances[segment];
			var fraction = length > 0 ? Math.Clamp((distance - _screenDistances[segment]) / length, 0, 1) : 0;
			return (Vector2.Lerp(a, b, fraction), MathF.Atan2(b.Y - a.Y, b.X - a.X));
		}

		private static float PathLength(IReadOnlyList<Vector2> path)
		{
			var length = 0f;
			for (var i = 1; i < path.Count; i++)
				length += Vector2.Distance(path[i - 1], path[i]);
			return length;
		}

		// Which segment of a tile path a distance falls in, and how far along that segment.
		private static (int Segment, float Fraction) Locate(IReadOnlyList<Vector2> path, float distance)
		{
			var walked = 0f;
			for (var i = 0; i < path.Count - 1; i++)
			{
				var length = Vector2.Distance(path[i], path[i + 1]);
				if (walked + length >= distance || i == path.Count - 2)
					return (i, length > 0 ? Math.Clamp((distance - walked) / length, 0, 1) : 0);
				walked += length;
			}
			return (0, 0);
		}

		private static float WrapAngle(float angle)
		{
			while (angle > MathF.PI)
				angle -= 2 * MathF.PI;
			while (angle < -MathF.PI)
				angle += 2 * MathF.PI;
			return angle;
		}

		private bool RepeatsNearby(Candidate candidate, double spacing)
		{
			if (!_placedLineAnchors.TryGetValue(candidate.Text, out var anchors))
				return false;
			var limit = (float)(spacing * spacing);
			foreach (var anchor in anchors)
			{
				if (Vector2.DistanceSquared(anchor, candidate.Anchor) < limit)
					return true;
			}
			return false;
		}

		private void RememberLineAnchor(Candidate candidate)
		{
			if (!_placedLineAnchors.TryGetValue(candidate.Text, out var anchors))
				_placedLineAnchors[candidate.Text] = anchors = new List<Vector2>();
			anchors.Add(candidate.Anchor);
		}

		// Only the tile whose square contains a point labels it: drops margin copies and stand-in duplicates.
		private static bool InsideTile(Vector2 position) =>
			position.X >= 0 && position.Y >= 0 && position.X < TileMesh.Extent && position.Y < TileMesh.Extent;

		private static WorldPoint ToWorld(VisibleTile visible, Vector2 position)
		{
			var tilesPerSide = (double)(1L << visible.Tile.Z);
			return new WorldPoint(
				(visible.Tile.X + visible.WorldCopy * tilesPerSide + position.X / TileMesh.Extent) / tilesPerSide,
				(visible.Tile.Y + position.Y / TileMesh.Extent) / tilesPerSide);
		}

		private static double DistanceFromCenter(MapCamera camera, double x, double y)
		{
			var dx = x - camera.ViewportWidth / 2;
			var dy = y - camera.ViewportHeight / 2;
			return dx * dx + dy * dy;
		}

		private ShapedText Shape(string text, string font)
		{
			if (_shapes.TryGetValue((text, font), out var shaped))
				return shaped;
			if (_shapes.Count >= MaxCachedShapes)
				_shapes.Clear();
			shaped = _engine.Shape(text, font);
			_shapes[(text, font)] = shaped;
			return shaped;
		}

		private readonly record struct Candidate(PlacedLabel Label, ScreenBox[] Boxes, double SortKey, double Distance, string Text, Vector2 Anchor);
	}
}
