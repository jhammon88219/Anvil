namespace NativeMaps.Core.Text
{
	/// <summary>
	/// A glyph drawn as coverage (0 = empty, 255 = fully inside), at a given pixel size. <see cref="Left"/> and
	/// <see cref="Top"/> place the bitmap's top-left corner relative to the pen on the baseline, in pixels, y down
	/// (so <see cref="Top"/> is negative for letters that rise above the baseline).
	/// </summary>
	public sealed record GlyphBitmap(int Width, int Height, int Left, int Top, byte[] Coverage);
}
