using System;
using System.Collections.Generic;

namespace NativeMaps.Core.Text
{
	/// <summary>Where a glyph's distance field sits in the atlas, and how to place it relative to the pen.</summary>
	/// <param name="X">Left edge in the atlas, in pixels.</param>
	/// <param name="Y">Top edge in the atlas, in pixels.</param>
	/// <param name="Width">Width in the atlas, buffer included; 0 for a glyph with no ink.</param>
	/// <param name="Height">Height in the atlas, buffer included.</param>
	/// <param name="Left">The field's left edge relative to the pen, in atlas pixels (<see cref="GlyphAtlas.SdfFontSize"/> per em).</param>
	/// <param name="Top">The field's top edge relative to the baseline, in atlas pixels, y down.</param>
	public readonly record struct AtlasGlyph(int X, int Y, int Width, int Height, float Left, float Top)
	{
		public bool IsEmpty => Width == 0;
	}

	/// <summary>
	/// One texture holding the distance field of every glyph the labels use, packed in rows ("shelves"). Glyphs are
	/// added the first time they are needed and stay until the atlas is full, when it is cleared and refilled.
	/// </summary>
	/// <remarks>
	/// The atlas is single-channel, one byte per pixel. It records which rows changed since the renderer last copied it
	/// to the GPU (<see cref="TakeDirtyRows"/>), so only those are uploaded. Not thread-safe: use it from the render thread.
	/// </remarks>
	public sealed class GlyphAtlas
	{
		/// <summary>The size glyphs are drawn at for the atlas, in pixels per em. Labels up to about twice this stay sharp.</summary>
		public const int SdfFontSize = 32;

		/// <summary>Empty pixels around each glyph, room for halos.</summary>
		public const int Buffer = 4;

		/// <summary>How far, in atlas pixels, the distance field reaches from the outline before it saturates.</summary>
		public const float Radius = 8;

		// A pixel of space between glyphs, so linear filtering never blends in a neighbour.
		private const int Gap = 1;

		private readonly Dictionary<GlyphKey, AtlasGlyph> _glyphs = new();
		private readonly List<Shelf> _shelves = new();
		private int _dirtyTop = int.MaxValue;
		private int _dirtyBottom = -1;

		public GlyphAtlas(int width = 1024, int height = 1024)
		{
			if (width < 64 || height < 64)
				throw new ArgumentOutOfRangeException(nameof(width), "The atlas must be at least 64 x 64.");
			Width = width;
			Height = height;
			Pixels = new byte[width * height];
		}

		public int Width { get; }

		public int Height { get; }

		/// <summary>The texture, row by row, one byte per pixel.</summary>
		public byte[] Pixels { get; }

		public int GlyphCount => _glyphs.Count;

		/// <summary>
		/// The glyph's place in the atlas, drawing and adding it if it is new. False when it does not fit: the atlas is
		/// full, and the caller should <see cref="Clear"/> it and lay out its text again.
		/// </summary>
		public bool TryGet(GlyphKey key, ITextEngine engine, out AtlasGlyph glyph)
		{
			ArgumentNullException.ThrowIfNull(engine);
			if (_glyphs.TryGetValue(key, out glyph))
				return true;

			var bitmap = engine.Rasterize(key, SdfFontSize);
			if (bitmap == null || bitmap.Width == 0 || bitmap.Height == 0)
			{
				glyph = default;
				_glyphs[key] = glyph;
				return true;
			}

			var width = bitmap.Width + 2 * Buffer;
			var height = bitmap.Height + 2 * Buffer;
			if (!TryPack(width, height, out var x, out var y))
			{
				glyph = default;
				return false;
			}

			var field = SignedDistanceField.Generate(bitmap.Coverage, bitmap.Width, bitmap.Height, Buffer, Radius);
			for (var row = 0; row < height; row++)
				Array.Copy(field, row * width, Pixels, (y + row) * Width + x, width);
			_dirtyTop = Math.Min(_dirtyTop, y);
			_dirtyBottom = Math.Max(_dirtyBottom, y + height - 1);

			glyph = new AtlasGlyph(x, y, width, height, bitmap.Left - Buffer, bitmap.Top - Buffer);
			_glyphs[key] = glyph;
			return true;
		}

		/// <summary>Empties the atlas. Every row becomes dirty, so the whole texture is uploaded again.</summary>
		public void Clear()
		{
			_glyphs.Clear();
			_shelves.Clear();
			Array.Clear(Pixels);
			_dirtyTop = 0;
			_dirtyBottom = Height - 1;
		}

		/// <summary>The rows changed since the last call (inclusive), for uploading to the GPU; false if nothing changed.</summary>
		public bool TakeDirtyRows(out int top, out int bottom)
		{
			top = _dirtyTop;
			bottom = _dirtyBottom;
			_dirtyTop = int.MaxValue;
			_dirtyBottom = -1;
			return bottom >= top;
		}

		// Shelf packing: put the glyph on the first shelf tall enough with room left, else start a new shelf below.
		private bool TryPack(int width, int height, out int x, out int y)
		{
			foreach (var shelf in _shelves)
			{
				if (height <= shelf.Height && shelf.NextX + width <= Width)
				{
					x = shelf.NextX;
					y = shelf.Y;
					shelf.NextX += width + Gap;
					return true;
				}
			}

			var top = _shelves.Count == 0 ? 0 : _shelves[^1].Y + _shelves[^1].Height + Gap;
			if (top + height > Height || width > Width)
			{
				x = y = 0;
				return false;
			}
			_shelves.Add(new Shelf(top, height) { NextX = width + Gap });
			x = 0;
			y = top;
			return true;
		}

		private sealed class Shelf(int y, int height)
		{
			public int Y { get; } = y;

			public int Height { get; } = height;

			public int NextX { get; set; }
		}
	}
}
