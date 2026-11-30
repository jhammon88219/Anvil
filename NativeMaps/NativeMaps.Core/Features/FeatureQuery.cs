using System;
using System.Collections.Generic;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;

namespace NativeMaps.Core.Features
{
	/// <summary>
	/// Finds the features a style draws at a point of one tile: what a click on the map landed on.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Only what is actually drawn counts: style layers that read the source, are visible at the zoom, and whose filter
	/// takes the feature. A fill is hit when the point is inside it (holes excluded); a line, or a polygon's outline drawn
	/// by a line layer, when the point is within half its drawn width plus <c>tolerancePixels</c>, so a thin line is
	/// still easy to click; a dot when the point is within its radius and ring plus <c>tolerancePixels</c>; an icon when it is
	/// within the icon's shift plus its size plus <c>tolerancePixels</c> of its point (a circle around the point, so a
	/// shifted icon counts on every side). Labels are not hit.
	/// </para>
	/// <para>
	/// Results come topmost first, as they are drawn. A feature drawn by two layers (a fill and its outline) is found
	/// once per layer; a caller interested in one kind of thing looks at <see cref="FeatureHit.Layer"/>.
	/// </para>
	/// </remarks>
	public static class FeatureQuery
	{
		/// <param name="tile">The decoded tile the point is in.</param>
		/// <param name="style">The style the map is drawn with.</param>
		/// <param name="source">The name the tile's source was added to the map under.</param>
		/// <param name="zoom">The map's zoom, for layer visibility and zoom-dependent widths.</param>
		/// <param name="x">The point across the tile: 0 at its left edge, 1 at its right.</param>
		/// <param name="y">The point down the tile: 0 at its top edge, 1 at its bottom.</param>
		/// <param name="tilePerPixel">How much of the tile one screen pixel spans (1 / the tile's width in pixels).</param>
		/// <param name="tolerancePixels">How far from a line, in pixels, still counts as on it.</param>
		public static List<FeatureHit> Find(MvtTile tile, MapStyle style, string source, double zoom, double x, double y,
			double tilePerPixel, double tolerancePixels = 3)
		{
			ArgumentNullException.ThrowIfNull(tile);
			ArgumentNullException.ThrowIfNull(style);
			var hits = new List<FeatureHit>();
			var geometry = new MvtGeometryBuffer();
			for (var index = style.Layers.Count - 1; index >= 0; index--)
			{
				if (style.Layers[index] is not SourceStyleLayer layer || layer.Source != source || !layer.IsVisibleAt(zoom))
					continue;
				var reach = layer switch
				{
					FillStyleLayer => -1.0,
					LineStyleLayer line => line.OuterWidthAt(zoom) / 2 + tolerancePixels,
					CircleStyleLayer circle => circle.OuterRadiusAt(zoom) + tolerancePixels,
					// Measured from the point, so a shifted icon counts out to its shift plus its own size, in any direction:
					// the query knows neither the feature's turn on screen nor the map's.
					IconStyleLayer icon => icon.Offset.Length() + icon.Icon.Radius + tolerancePixels,
					_ => double.NaN,
				};
				if (double.IsNaN(reach) || tile.GetLayer(layer.SourceLayer) is not { } data)
					continue;

				// In the layer's own grid: the point, and how far counts as near a line or a dot.
				var px = x * data.Extent;
				var py = y * data.Extent;
				var near = reach * tilePerPixel * data.Extent;
				foreach (var feature in data.Features)
				{
					var drawn = layer switch
					{
						FillStyleLayer => feature.GeometryType == MvtGeometryType.Polygon,
						CircleStyleLayer or IconStyleLayer => feature.GeometryType == MvtGeometryType.Point,
						_ => feature.GeometryType is MvtGeometryType.LineString or MvtGeometryType.Polygon,
					};
					if (!drawn || (layer.Filter != null && !layer.Filter.Matches(feature)))
						continue;
					feature.DecodeGeometry(geometry);
					var hit = layer switch
					{
						FillStyleLayer => IsInside(geometry, px, py),
						CircleStyleLayer or IconStyleLayer => IsNearPoint(geometry, px, py, near),
						_ => IsNearLine(geometry, px, py, near, closed: feature.GeometryType == MvtGeometryType.Polygon),
					};
					if (hit)
						hits.Add(new FeatureHit(layer, index, source, feature.GeometryType, PropertiesOf(feature)));
				}
			}
			return hits;
		}

		// Even-odd over every ring of the feature: inside an outer ring and not inside one of its holes.
		private static bool IsInside(MvtGeometryBuffer geometry, double x, double y)
		{
			var inside = false;
			for (var part = 0; part < geometry.PartCount; part++)
			{
				var ring = geometry.GetPart(part);
				for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
				{
					var a = ring[i];
					var b = ring[j];
					if ((a.Y > y) != (b.Y > y) && x < (double)(b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
						inside = !inside;
				}
			}
			return inside;
		}

		private static bool IsNearLine(MvtGeometryBuffer geometry, double x, double y, double near, bool closed)
		{
			var nearSquared = near * near;
			for (var part = 0; part < geometry.PartCount; part++)
			{
				var line = geometry.GetPart(part);
				var segments = closed ? line.Length : line.Length - 1;
				for (var i = 0; i < segments; i++)
				{
					if (DistanceSquared(line[i], line[(i + 1) % line.Length], x, y) <= nearSquared)
						return true;
				}
			}
			return false;
		}

		private static bool IsNearPoint(MvtGeometryBuffer geometry, double x, double y, double near)
		{
			foreach (var point in geometry.Points)
			{
				double dx = point.X - x, dy = point.Y - y;
				if (dx * dx + dy * dy <= near * near)
					return true;
			}
			return false;
		}

		private static double DistanceSquared(MvtPoint a, MvtPoint b, double x, double y)
		{
			double dx = b.X - a.X, dy = b.Y - a.Y;
			var lengthSquared = dx * dx + dy * dy;
			var t = lengthSquared == 0 ? 0 : Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / lengthSquared, 0, 1);
			double ex = a.X + t * dx - x, ey = a.Y + t * dy - y;
			return ex * ex + ey * ey;
		}

		private static Dictionary<string, object> PropertiesOf(in MvtFeature feature)
		{
			var properties = new Dictionary<string, object>();
			foreach (var (key, value) in feature.Properties)
			{
				if (value.TryGetString(out var text))
					properties[key] = text;
				else if (value.TryGetBool(out var flag))
					properties[key] = flag;
				else if (value.TryGetInt64(out var whole))
					properties[key] = whole;
				else if (value.TryGetDouble(out var number))
					properties[key] = number;
			}
			return properties;
		}
	}
}
