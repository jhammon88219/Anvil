using NativeMaps.Core.Styles;
using NativeMaps.Core.Text;

namespace NativeMaps.Tests.Fixtures
{
	/// <summary>
	/// A stand-in for DirectWrite: every character is glyph (its code), half an em wide, and draws as a solid block
	/// (except spaces, which have no ink). Ascent 0.8 em, descent 0.2 em, so a line is exactly one em tall.
	/// </summary>
	internal sealed class FakeTextEngine : ITextEngine
	{
		public const float Advance = 0.5f;

		public int RasterizeCalls { get; private set; }

		public ShapedText Shape(string text, string font)
		{
			var glyphs = text.Select((c, i) => new ShapedGlyph(new GlyphKey(font, c), i * Advance)).ToArray();
			return new ShapedText(glyphs, text.Length * Advance, 0.8f, 0.2f);
		}

		public GlyphBitmap? Rasterize(GlyphKey glyph, float pixelSize)
		{
			RasterizeCalls++;
			if (glyph.GlyphIndex == ' ')
				return null;
			var width = (int)(pixelSize * Advance);
			var height = (int)(pixelSize * 0.7f);
			var coverage = Enumerable.Repeat((byte)255, width * height).ToArray();
			return new GlyphBitmap(width, height, 0, -height, coverage);
		}
	}
}
