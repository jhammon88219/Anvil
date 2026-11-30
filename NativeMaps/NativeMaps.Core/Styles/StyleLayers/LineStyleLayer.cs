using System.Collections.Generic;

namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>
	/// Strokes the lines of one tile layer (roads, rivers, borders). Polygon features are stroked along their rings.
	/// </summary>
	/// <param name="Width">
	/// The full line width in pixels, which may change with zoom. With a <see cref="GapWidth"/>, it is instead the width of
	/// each of the two edge lines either side of the gap.
	/// </param>
	public sealed record LineStyleLayer(string Id, string Source, string SourceLayer, ColorRgba Color, ZoomValue Width) : SourceStyleLayer(Id, Source, SourceLayer)
	{
		public ZoomValue Opacity { get; init; } = 1;

		/// <summary>
		/// For road casings: a gap in pixels down the middle of the line, so the line becomes two edges of
		/// <see cref="LineStyleLayer.Width"/> each, hugging a road of this width drawn on top. 0 (the default) for a plain line.
		/// </summary>
		/// <remarks>
		/// The renderer fills the gap rather than leaving it open, drawing one line of the full outer width
		/// (gap + 2 x width). That looks the same whenever the road itself is drawn over the casing, as map styles do.
		/// </remarks>
		public ZoomValue GapWidth { get; init; } = 0;

		/// <summary>
		/// Dashes, as MapLibre's line-dasharray: alternating dash and gap lengths in LINE WIDTHS, starting with a dash, so a
		/// pattern keeps its shape as the line widens ([4, 3] dashed, [1, 3] dotted, [6, 3, 1, 3] dash-dot). Up to four
		/// lengths; null (the default) is a solid line.
		/// </summary>
		/// <remarks>
		/// Dashes are measured from where the line enters each tile, so a long line crossing tiles can restart its pattern
		/// at a tile edge.
		/// </remarks>
		public IReadOnlyList<float>? Dashes { get; init; }

		/// <summary>The full outer width in pixels at a zoom: the gap plus both edges, or just the width without a gap.</summary>
		public double OuterWidthAt(double zoom)
		{
			var gap = GapWidth.Evaluate(zoom);
			return gap > 0 ? gap + 2 * Width.Evaluate(zoom) : Width.Evaluate(zoom);
		}
	}
}
