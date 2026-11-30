using System.Collections.Generic;

namespace NativeMaps.Core.Text
{
	/// <summary>A glyph placed along a line of text: <see cref="X"/> is its pen position from the start, in ems.</summary>
	public readonly record struct ShapedGlyph(GlyphKey Glyph, float X);

	/// <summary>
	/// A line of text turned into positioned glyphs. All lengths are in ems (multiples of the font size), so one shaping
	/// serves every text size: multiply by the size in pixels to get pixels.
	/// </summary>
	/// <param name="Width">The advance width of the whole line.</param>
	/// <param name="Ascent">How far the font reaches above the baseline.</param>
	/// <param name="Descent">How far the font reaches below the baseline (positive).</param>
	public sealed record ShapedText(IReadOnlyList<ShapedGlyph> Glyphs, float Width, float Ascent, float Descent);
}
