namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>Fills the polygons of one tile layer (water, parks, land) with a colour.</summary>
	public sealed record FillStyleLayer(string Id, string Source, string SourceLayer, ColorRgba Color) : SourceStyleLayer(Id, Source, SourceLayer)
	{
		public ZoomValue Opacity { get; init; } = 1;

		/// <summary>Hatching in <see cref="FillStyleLayer.Color"/> instead of a solid fill; null (the default) fills solid.</summary>
		public FillHatch? Hatch { get; init; }

		/// <summary>
		/// True to REPLACE what is under the fill with its colour, transparency included, instead of blending over it. With a
		/// see-through colour (and a see-through background) whatever is behind the map shows through the fill rather than
		/// the layers drawn before it: a lake over land shows the window's backdrop, not the land. False (the default) blends.
		/// </summary>
		public bool Knockout { get; init; }
	}
}
