namespace NativeMaps.Core.Styles.StyleLayers
{
	/// <summary>
	/// A style layer that draws features from a tile source: fills, lines and labels. It names the source (as the app
	/// added it to the map) and the layer within that source's tiles.
	/// </summary>
	/// <param name="Source">The name the tile source was added to the map under, such as "protomaps".</param>
	/// <param name="SourceLayer">The layer inside that source's tiles, such as "roads".</param>
	public abstract record SourceStyleLayer(string Id, string Source, string SourceLayer) : StyleLayer(Id)
	{
		/// <summary>Which features to draw; null draws every feature of the source layer that suits the layer type.</summary>
		public FeatureFilter? Filter { get; init; }
	}
}
