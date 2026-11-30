namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>Fills the polygons of one tile layer (water, parks, land) with a colour.</summary>
	public sealed record FillStyleLayer(string Id, string Source, string SourceLayer, ColorRgba Color) : SourceStyleLayer(Id, Source, SourceLayer)
	{
		public ZoomValue Opacity { get; init; } = 1;

		/// <summary>Hatching in <see cref="FillStyleLayer.Color"/> instead of a solid fill; null (the default) fills solid.</summary>
		public FillHatch? Hatch { get; init; }
	}
}
