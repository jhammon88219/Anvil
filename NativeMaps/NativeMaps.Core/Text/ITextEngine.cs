namespace NativeMaps.Core.Text
{
	/// <summary>
	/// The platform's font machinery, as label drawing needs it: turning text into glyphs, and drawing one glyph.
	/// NativeMaps.WinUI implements it with DirectWrite; Core stays free of Windows, and tests can use a fake.
	/// </summary>
	public interface ITextEngine
	{
		/// <summary>
		/// Turns <paramref name="text"/> into positioned glyphs of the font registered as <paramref name="font"/>. An
		/// unknown font name falls back to the engine's default font; the returned glyph keys name the font actually used.
		/// </summary>
		ShapedText Shape(string text, string font);

		/// <summary>Draws one glyph at <paramref name="pixelSize"/> pixels per em; null when the glyph has no ink (a space).</summary>
		GlyphBitmap? Rasterize(GlyphKey glyph, float pixelSize);
	}
}
