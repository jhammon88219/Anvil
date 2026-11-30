namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>Fills the whole view with one colour, under everything else.</summary>
	public sealed record BackgroundStyleLayer(string Id, ColorRgba Color) : StyleLayer(Id);
}
