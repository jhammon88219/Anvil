using NativeMaps.Core.Styles;

namespace NativeMaps.Core.Themes.Protomaps
{
	/// <summary>
	/// The colours of a <see cref="ProtomapsTheme"/>, plus the few line and halo weights that go with them. Every theme
	/// draws the same layers; only the palette changes, so a fix to a layer reaches every theme at once.
	/// </summary>
	/// <remarks>
	/// Start from a built-in palette and change what you need with <c>with</c>, for example
	/// <c>ProtomapsPalette.Light with { Water = ColorRgba.FromHex("#9ad") }</c>, then pass it to
	/// <see cref="ProtomapsTheme.Create"/>. Each property names the map features it colours.
	/// </remarks>
	public sealed partial record ProtomapsPalette
	{
		/// <summary>The palette's display name, used in the style's name.</summary>
		public required string Name { get; init; }

		// Land

		/// <summary>Land, and anywhere the land use is unknown.</summary>
		public required ColorRgba Earth { get; init; }

		/// <summary>Low-zoom land cover (forest, farmland, desert); null to leave it out, as the data-viz palettes do.</summary>
		public required ProtomapsPaletteLandcover? Landcover { get; init; }

		/// <summary>Parks, cemeteries, nature reserves, forests, golf courses, allotments and playgrounds.</summary>
		public required ColorRgba Park { get; init; }

		public required ColorRgba Wood { get; init; }

		/// <summary>Grass, grassland and scrub.</summary>
		public required ColorRgba Grass { get; init; }

		public required ColorRgba Glacier { get; init; }

		public required ColorRgba Sand { get; init; }

		/// <summary>Military land, naval bases and airfields.</summary>
		public required ColorRgba Military { get; init; }

		public required ColorRgba Hospital { get; init; }

		public required ColorRgba Industrial { get; init; }

		/// <summary>Schools, colleges and universities.</summary>
		public required ColorRgba School { get; init; }

		public required ColorRgba Beach { get; init; }

		public required ColorRgba Zoo { get; init; }

		public required ColorRgba Aerodrome { get; init; }

		/// <summary>Runways and taxiways, as areas and as lines.</summary>
		public required ColorRgba Runway { get; init; }

		/// <summary>Pedestrian areas and dams.</summary>
		public required ColorRgba Pedestrian { get; init; }

		/// <summary>Piers, as areas and as lines.</summary>
		public required ColorRgba Pier { get; init; }

		/// <summary>Buildings, drawn half see-through.</summary>
		public required ColorRgba Buildings { get; init; }

		// Water

		/// <summary>Oceans, lakes, rivers and streams; also the map's background, since the earth layer covers all land.</summary>
		public required ColorRgba Water { get; init; }

		// Roads

		public required ColorRgba Highway { get; init; }

		/// <summary>
		/// US Interstates, picked out from other highways from zoom 8 (below it every highway takes this colour); null to
		/// draw them like other highways.
		/// </summary>
		public required ColorRgba? Interstate { get; init; }

		public required ColorRgba MajorRoad { get; init; }

		/// <summary>Minor roads, and minor roads and ramps on bridges.</summary>
		public required ColorRgba MinorRoad { get; init; }

		/// <summary>Highway ramps and links.</summary>
		public required ColorRgba Link { get; init; }

		/// <summary>Service roads, paths, tracks and other small ways.</summary>
		public required ColorRgba OtherRoad { get; init; }

		/// <summary>The edges drawn either side of roads and bridges.</summary>
		public required ColorRgba Casing { get; init; }

		/// <summary>The edges drawn either side of roads in tunnels.</summary>
		public required ColorRgba TunnelCasing { get; init; }

		/// <summary>Roads in tunnels.</summary>
		public required ColorRgba Tunnel { get; init; }

		/// <summary>Railways, drawn half see-through.</summary>
		public required ColorRgba Rail { get; init; }

		// Boundaries

		public required ColorRgba CountryBoundary { get; init; }

		/// <summary>State, province and other inner boundaries.</summary>
		public required ColorRgba Boundary { get; init; }

		/// <summary>Width in pixels of state and province boundaries.</summary>
		public required double RegionBoundaryWidth { get; init; }

		/// <summary>Width in pixels of the other inner boundaries, such as counties.</summary>
		public required double BoundaryWidth { get; init; }

		/// <summary>County boundaries in their own colour; null to draw them like other inner boundaries.</summary>
		public required ColorRgba? CountyBoundary { get; init; }

		// Labels

		/// <summary>Names of oceans, lakes and rivers.</summary>
		public required ColorRgba WaterLabel { get; init; }

		public required ColorRgba WaterLabelHalo { get; init; }

		/// <summary>Names of minor roads and paths, and house numbers.</summary>
		public required ColorRgba MinorRoadLabel { get; init; }

		public required ColorRgba MinorRoadLabelHalo { get; init; }

		/// <summary>Names of highways and major roads.</summary>
		public required ColorRgba MajorRoadLabel { get; init; }

		public required ColorRgba MajorRoadLabelHalo { get; init; }

		/// <summary>Names of neighbourhoods and islands.</summary>
		public required ColorRgba MinorPlaceLabel { get; init; }

		public required ColorRgba MinorPlaceLabelHalo { get; init; }

		/// <summary>Names of states and provinces.</summary>
		public required ColorRgba RegionLabel { get; init; }

		public required ColorRgba RegionLabelHalo { get; init; }

		/// <summary>Names of cities, towns and villages.</summary>
		public required ColorRgba LocalityLabel { get; init; }

		public required ColorRgba LocalityLabelHalo { get; init; }

		public required ColorRgba CountryLabel { get; init; }

		public required ColorRgba CountryLabelHalo { get; init; }

		/// <summary>How far every label's halo reaches beyond its letters, in pixels.</summary>
		public required double LabelHaloWidth { get; init; }

		// Shorthand for the built-in palettes, one per file (ProtomapsPalette.Light.cs and so on).
		private static ColorRgba Hex(string hex) => ColorRgba.FromHex(hex);
	}
}
