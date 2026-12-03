namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>
	/// One drawing step of a map style. Layers draw in order, each on top of the ones before, so a style lists them
	/// bottom to top: background, land, water, roads, borders.
	/// </summary>
	public abstract record StyleLayer(string Id)
	{
		/// <summary>The layer draws from this zoom (inclusive).</summary>
		public double MinZoom { get; init; }

		/// <summary>The layer stops drawing at this zoom (exclusive).</summary>
		public double MaxZoom { get; init; } = 24;

		/// <summary>
		/// Draw this layer after the labels instead of in its place in the style. Labels are drawn after every layer, on top,
		/// so this is the way to cover them: a mask that hides everything outside a region, an outline that must stay in
		/// front, or markers. Layers marked this way still draw among themselves in style order. A text (symbol) layer marked
		/// this way is drawn after all of them, last of all: the names written on such markers.
		/// </summary>
		public bool DrawsAboveLabels { get; init; }

		public bool IsVisibleAt(double zoom) => zoom >= MinZoom && zoom < MaxZoom;
	}
}
