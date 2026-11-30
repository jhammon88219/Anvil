namespace NativeMaps.Core.Text
{
	/// <summary>One glyph of one font: what the glyph atlas stores and looks up.</summary>
	/// <param name="Font">The font's registered name, such as "Noto Sans Regular".</param>
	/// <param name="GlyphIndex">The glyph's number inside that font.</param>
	public readonly record struct GlyphKey(string Font, ushort GlyphIndex);
}
