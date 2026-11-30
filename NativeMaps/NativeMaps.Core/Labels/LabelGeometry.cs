using System;
using System.Collections.Generic;
using System.Numerics;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Text;

namespace NativeMaps.Core.Labels
{
	/// <summary>
	/// Turns placed labels into quads for the GPU: one textured rectangle per glyph, cut from the glyph atlas and scaled
	/// from the atlas's size to the label's.
	/// </summary>
	public static class LabelGeometry
	{
		/// <summary>
		/// Appends four vertices and six indices for each glyph with ink. Returns false if the atlas ran out of room part
		/// way; the caller should clear the atlas, empty the lists and build again.
		/// </summary>
		public static bool Build(IReadOnlyList<PlacedLabel> labels, GlyphAtlas atlas, ITextEngine engine, List<TextVertex> vertices, List<uint> indices)
		{
			ArgumentNullException.ThrowIfNull(labels);
			ArgumentNullException.ThrowIfNull(atlas);
			foreach (var label in labels)
			{
				var layer = label.Layer;
				var scale = label.Size / GlyphAtlas.SdfFontSize;
				// One screen pixel spans 1 / scale atlas pixels, and the stored value drops by 1 over Radius atlas pixels.
				var fieldPerPixel = 1 / (scale * GlyphAtlas.Radius);
				var color = ToVector(layer.TextColor);
				var halo = ToVector(layer.HaloColor);
				var haloWidth = (float)Math.Max(0, layer.HaloWidth);

				if (label.LineGlyphs != null)
				{
					// Text along a line: each letter is its own quad, turned to the line's direction at that letter.
					foreach (var placed in label.LineGlyphs)
					{
						if (!atlas.TryGet(label.Text.Glyphs[placed.Index].Glyph, engine, out var glyph))
							return false;
						if (glyph.IsEmpty)
							continue;

						var along = new Vector2(MathF.Cos(placed.Angle), MathF.Sin(placed.Angle));
						var down = new Vector2(-along.Y, along.X);
						var left = glyph.Left * scale;
						var top = glyph.Top * scale;
						var right = left + glyph.Width * scale;
						var bottom = top + glyph.Height * scale;
						AddQuad(vertices, indices, atlas, glyph, color, halo, fieldPerPixel, haloWidth,
							placed.Pen + along * left + down * top,
							placed.Pen + along * right + down * top,
							placed.Pen + along * right + down * bottom,
							placed.Pen + along * left + down * bottom);
					}
					continue;
				}

				foreach (var shaped in label.Text.Glyphs)
				{
					if (!atlas.TryGet(shaped.Glyph, engine, out var glyph))
						return false;
					if (glyph.IsEmpty)
						continue;

					var left = label.OriginX + shaped.X * label.Size + glyph.Left * scale;
					var top = label.BaselineY + glyph.Top * scale;
					var right = left + glyph.Width * scale;
					var bottom = top + glyph.Height * scale;
					AddQuad(vertices, indices, atlas, glyph, color, halo, fieldPerPixel, haloWidth,
						new Vector2(left, top), new Vector2(right, top), new Vector2(right, bottom), new Vector2(left, bottom));
				}
			}
			return true;
		}

		// One glyph quad: corners clockwise from the glyph's top-left, textured with its patch of the atlas.
		private static void AddQuad(List<TextVertex> vertices, List<uint> indices, GlyphAtlas atlas, AtlasGlyph glyph, Vector4 color, Vector4 halo,
			float fieldPerPixel, float haloWidth, Vector2 topLeft, Vector2 topRight, Vector2 bottomRight, Vector2 bottomLeft)
		{
			var u0 = (float)glyph.X / atlas.Width;
			var v0 = (float)glyph.Y / atlas.Height;
			var u1 = (float)(glyph.X + glyph.Width) / atlas.Width;
			var v1 = (float)(glyph.Y + glyph.Height) / atlas.Height;

			var first = (uint)vertices.Count;
			vertices.Add(new TextVertex(topLeft, new Vector2(u0, v0), color, halo, fieldPerPixel, haloWidth));
			vertices.Add(new TextVertex(topRight, new Vector2(u1, v0), color, halo, fieldPerPixel, haloWidth));
			vertices.Add(new TextVertex(bottomRight, new Vector2(u1, v1), color, halo, fieldPerPixel, haloWidth));
			vertices.Add(new TextVertex(bottomLeft, new Vector2(u0, v1), color, halo, fieldPerPixel, haloWidth));
			indices.Add(first);
			indices.Add(first + 1);
			indices.Add(first + 2);
			indices.Add(first);
			indices.Add(first + 2);
			indices.Add(first + 3);
		}

		private static Vector4 ToVector(ColorRgba color) => new(color.R, color.G, color.B, color.A);
	}
}
