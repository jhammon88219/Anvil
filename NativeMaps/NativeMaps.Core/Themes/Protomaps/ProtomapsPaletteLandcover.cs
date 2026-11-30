using NativeMaps.Core.Styles;

namespace NativeMaps.Core.Themes.Protomaps
{
	/// <summary>
	/// The colours of the low-zoom land cover a <see cref="ProtomapsPalette"/> can show: a broad wash of forest, farmland,
	/// desert and ice seen from far out, fading away by zoom 7 as detailed land use takes over.
	/// </summary>
	public sealed record ProtomapsPaletteLandcover
	{
		public required ColorRgba Grassland { get; init; }

		/// <summary>Desert and other bare ground.</summary>
		public required ColorRgba Barren { get; init; }

		public required ColorRgba UrbanArea { get; init; }

		public required ColorRgba Farmland { get; init; }

		public required ColorRgba Glacier { get; init; }

		public required ColorRgba Scrub { get; init; }

		/// <summary>Forest, and any land cover kind not named above.</summary>
		public required ColorRgba Forest { get; init; }
	}
}
