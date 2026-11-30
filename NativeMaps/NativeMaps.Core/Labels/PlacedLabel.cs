using System.Collections.Generic;
using System.Numerics;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Text;

namespace NativeMaps.Core.Labels
{
	/// <summary>
	/// One letter of a label that follows a line: where its pen sits on the baseline, in screen pixels, and which way the
	/// baseline runs there.
	/// </summary>
	/// <param name="Index">Which glyph of the label's <see cref="ShapedText"/>.</param>
	/// <param name="Pen">The glyph's pen position on the baseline, in pixels from the view's top-left.</param>
	/// <param name="Angle">The baseline's direction in radians, clockwise from pointing right (screen y is down).</param>
	public readonly record struct PlacedGlyph(int Index, Vector2 Pen, float Angle);

	/// <summary>A label that won its place this frame, in screen pixels: draw it.</summary>
	/// <param name="Layer">The style layer, for colour and halo.</param>
	/// <param name="Text">The shaped text.</param>
	/// <param name="OriginX">For straight text: where it starts, in pixels from the view's left edge.</param>
	/// <param name="BaselineY">For straight text: where its baseline sits, in pixels from the view's top edge.</param>
	/// <param name="Size">The text size in pixels per em.</param>
	/// <param name="LineGlyphs">For text along a line: each letter's own position and angle; null for straight text.</param>
	public readonly record struct PlacedLabel(SymbolStyleLayer Layer, ShapedText Text, float OriginX, float BaselineY, float Size, IReadOnlyList<PlacedGlyph>? LineGlyphs = null);
}
