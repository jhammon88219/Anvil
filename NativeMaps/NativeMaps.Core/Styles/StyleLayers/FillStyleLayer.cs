namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>Fills the polygons of one tile layer (water, parks, land) with a colour.</summary>
	public sealed record FillStyleLayer(string Id, string Source, string SourceLayer, ColorRgba Color) : SourceStyleLayer(Id, Source, SourceLayer)
	{
		public ZoomValue Opacity { get; init; } = 1;
	}
}
