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

		public bool IsVisibleAt(double zoom) => zoom >= MinZoom && zoom < MaxZoom;
	}
}
