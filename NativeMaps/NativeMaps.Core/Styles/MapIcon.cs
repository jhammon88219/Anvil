using System;
using System.Collections.Generic;
using System.Numerics;
using NativeMaps.Core.Tessellation;

namespace NativeMaps.Core.Styles
{
	/// <summary>
	/// A small vector drawing placed at points by an <see cref="StyleLayers.IconStyleLayer"/>: an arrowhead, a warning
	/// triangle, a marker. It is made of filled and stroked shapes in pixels around its anchor (the point it is placed on),
	/// x to the right and y DOWN, drawn in the order they were added. Being vector, it is sharp at any display scale and
	/// needs no image files.
	/// </summary>
	/// <remarks>
	/// Build one with <see cref="Create"/> and keep it: style layers compare icons as objects, so an app that restyles
	/// often should hold its icons in fields, like its filters. An icon meant to be turned by a feature's direction is
	/// drawn pointing UP (north, or the top of the screen).
	/// <code>
	/// var arrow = MapIcon.Create(icon => icon
	///     .Fill(ColorRgba.FromHex("#fff"), new(0, -6), new(4, 4), new(0, 2), new(-4, 4))
	///     .Stroke(ColorRgba.FromHex("#000"), 1, closed: true, new(0, -6), new(4, 4), new(0, 2), new(-4, 4)));
	/// </code>
	/// </remarks>
	public sealed class MapIcon
	{
		private MapIcon(IconVertex[] vertices, uint[] indices, float radius)
		{
			Vertices = vertices;
			Indices = indices;
			Radius = radius;
		}

		/// <summary>The icon's triangles: corners in pixels from the anchor, each with its colour.</summary>
		public IReadOnlyList<IconVertex> Vertices { get; }

		/// <summary>Three corners per triangle, in drawing order.</summary>
		public IReadOnlyList<uint> Indices { get; }

		/// <summary>How far from the anchor the drawing reaches, in pixels: what a click must come within.</summary>
		public float Radius { get; }

		/// <summary>Builds an icon from shapes added to the builder, bottom to top.</summary>
		public static MapIcon Create(Action<Builder> draw)
		{
			ArgumentNullException.ThrowIfNull(draw);
			var builder = new Builder();
			draw(builder);
			var radius = 0f;
			foreach (var vertex in builder.Vertices)
				radius = MathF.Max(radius, vertex.Offset.Length());
			return new MapIcon(builder.Vertices.ToArray(), builder.Indices.ToArray(), radius);
		}

		/// <summary>One corner of an icon's triangles: where it is from the anchor, in pixels, and its colour.</summary>
		public readonly record struct IconVertex(Vector2 Offset, ColorRgba Color);

		/// <summary>Adds shapes to an icon being built.</summary>
		public sealed class Builder
		{
			private readonly LineTessellator _lines = new();

			internal Builder()
			{
			}

			internal List<IconVertex> Vertices { get; } = new();

			internal List<uint> Indices { get; } = new();

			/// <summary>Fills the polygon through <paramref name="points"/> (not closed: the last joins the first).</summary>
			public Builder Fill(ColorRgba color, params Vector2[] points)
			{
				ArgumentNullException.ThrowIfNull(points);
				if (points.Length < 3)
					return this;
				var start = (uint)Vertices.Count;
				PolygonTriangulator.Triangulate(points, ReadOnlySpan<int>.Empty, Indices, start);
				foreach (var point in points)
					Vertices.Add(new IconVertex(point, color));
				return this;
			}

			/// <summary>
			/// Strokes the line through <paramref name="points"/>, <paramref name="width"/> pixels wide, around the shape
			/// when <paramref name="closed"/>. Corners are mitred.
			/// </summary>
			public Builder Stroke(ColorRgba color, float width, bool closed, params Vector2[] points)
			{
				ArgumentNullException.ThrowIfNull(points);
				if (points.Length < 2 || !(width > 0))
					return this;
				var lineVertices = new List<LineVertex>();
				var lineIndices = new List<uint>();
				_lines.Tessellate(points, closed, lineVertices, lineIndices);
				var start = (uint)Vertices.Count;
				foreach (var vertex in lineVertices)
					Vertices.Add(new IconVertex(vertex.Position + vertex.Extrusion * (width / 2), color));
				foreach (var index in lineIndices)
					Indices.Add(start + index);
				return this;
			}
		}
	}
}
