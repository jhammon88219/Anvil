namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>
	/// Draws one <see cref="MapImage"/> in its place in the style: under the layers after it, over the ones before, so a
	/// weather image can sit above land and water but under borders and labels. Not tiled: the image is drawn whole.
	/// </summary>
	/// <remarks>
	/// Changing <see cref="Image"/> (a new frame of an animation) only uploads the new image; no tiles are rebuilt. A null
	/// image draws nothing, so an app can keep the layer in its style, holding its place, while there is nothing to show.
	/// </remarks>
	public sealed record ImageStyleLayer(string Id, MapImage? Image) : StyleLayer(Id)
	{
		/// <summary>The opacity of the whole image.</summary>
		public ZoomValue Opacity { get; init; } = 1;
	}
}
