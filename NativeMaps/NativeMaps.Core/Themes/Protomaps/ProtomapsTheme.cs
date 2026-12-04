using System.Collections.Generic;
using System.Linq;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;

namespace NativeMaps.Core.Themes.Protomaps
{
	/// <summary>
	/// Full map themes for tiles in the Protomaps basemap schema (the open Protomaps / OpenStreetMap tiles, version 4):
	/// land use, water, every road class with casings, tunnels and bridges, rail, borders, and place, road and water
	/// names. The layers follow the Protomaps basemap style, and the built-in palettes match Anvil's map themes.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Every layer reads from the source named <see cref="SourceName"/>, so add a Protomaps tile source to the map under
	/// that name, or pass the name you used to <see cref="Create"/>. Tiles in another schema (OpenMapTiles, for example)
	/// use different layer and property names and draw nothing with these themes.
	/// </para>
	/// <para>
	/// The theme is split by feature group, one file each: land, water, roads, boundaries and labels. This file holds the
	/// draw order, bottom to top, in <see cref="Create"/>.
	/// </para>
	/// <para>
	/// Not drawn yet, waiting on engine features: one-way arrows, highway shields, points of interest and town dots
	/// (icons), dashes on tunnels, rail and borders (drawn solid for now), letter spacing and wrapping of long names.
	/// </para>
	/// </remarks>
	public static partial class ProtomapsTheme
	{
		/// <summary>The source name the built-in themes expect the Protomaps basemap under.</summary>
		public const string SourceName = "protomaps";

		public static MapStyle Light { get; } = Create(ProtomapsPalette.Light);

		public static MapStyle Dark { get; } = Create(ProtomapsPalette.Dark);

		public static MapStyle DataVizLight { get; } = Create(ProtomapsPalette.DataVizLight);

		public static MapStyle DataVizBlack { get; } = Create(ProtomapsPalette.DataVizBlack);

		public static MapStyle Grayscale { get; } = Create(ProtomapsPalette.Grayscale);

		/// <summary>Every built-in theme, in the order an app would list them.</summary>
		public static IReadOnlyList<MapStyle> All { get; } = [Light, Dark, DataVizLight, DataVizBlack, Grayscale];

		/// <summary>The theme in <paramref name="palette"/>'s colours, reading from a Protomaps source added under <paramref name="source"/>.</summary>
		/// <param name="waterOpacity">1 (the default) draws water solid. Below 1 the ocean (the background) and lakes are
		/// see-through, showing whatever is behind the map (a window backdrop, say) tinted by the water colour; lakes replace
		/// the land under them rather than blending over it (<see cref="FillStyleLayer.Knockout"/>). 0 is fully clear.</param>
		public static MapStyle Create(ProtomapsPalette palette, string source = SourceName, float waterOpacity = 1)
		{
			IEnumerable<StyleLayer> layers =
			[
				new BackgroundStyleLayer("background", WaterColor(palette, waterOpacity)),
				.. Earth(palette, source),
				.. Landcover(palette, source),
				.. Landuse(palette, source),
				.. Airports(palette, source),
				.. Water(palette, source, waterOpacity),
				.. PedestrianAreasAndPiers(palette, source),
				.. Tunnels(palette, source),
				.. Buildings(palette, source),
				.. Roads(palette, source),
				.. Rail(palette, source),
				.. Boundaries(palette, source),
				.. Bridges(palette, source),
				// Labels last, most important last: the label placer gives the top layers first pick of the space.
				.. MinorLabels(palette, source),
				.. PlaceLabels(palette, source),
			];
			return new MapStyle($"Protomaps {palette.Name}", layers.ToArray());
		}
	}
}
