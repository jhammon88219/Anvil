using System.Collections.Generic;
using System.Linq;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Core.Themes.Protomaps
{
	public static partial class ProtomapsTheme
	{
		private static IEnumerable<StyleLayer> Earth(ProtomapsPalette palette, string source)
		{
			yield return new FillStyleLayer("earth", source, "earth", palette.Earth)
			{
				Filter = GeometryIs(MvtGeometryType.Polygon),
			};
		}

		// A broad wash of colour seen from far out, faded away by zoom 7.
		private static IEnumerable<StyleLayer> Landcover(ProtomapsPalette palette, string source)
		{
			if (palette.Landcover is not { } cover)
				return [];
			return FillsByKind("landcover", source, "landcover", ZoomValue.Linear((5, 1), (7, 0)),
			[
				("grassland", cover.Grassland, ["grassland"]),
				("barren", cover.Barren, ["barren"]),
				("urban_area", cover.UrbanArea, ["urban_area"]),
				("farmland", cover.Farmland, ["farmland"]),
				("glacier", cover.Glacier, ["glacier"]),
				("scrub", cover.Scrub, ["scrub"]),
			],
			otherwise: cover.Forest);
		}

		private static IEnumerable<StyleLayer> Landuse(ProtomapsPalette palette, string source)
		{
			// Green and natural areas fade in between zooms 6 and 11.
			var parks = FillsByKind("landuse_park", source, "landuse", ZoomValue.Linear((6, 0), (11, 1)),
			[
				("park", palette.Park, ["national_park", "park", "cemetery", "protected_area", "nature_reserve", "forest", "golf_course"]),
				("wood", palette.Wood, ["wood"]),
				("grass", palette.Grass, ["scrub", "grassland", "grass"]),
				("glacier", palette.Glacier, ["glacier"]),
				("sand", palette.Sand, ["sand"]),
				("military", palette.Military, ["military", "naval_base", "airfield"]),
			]);

			return
			[
				.. parks,
				new FillStyleLayer("landuse_urban_green", source, "landuse", palette.Park)
				{
					Filter = IsAnyOf("kind", "allotments", "village_green", "playground"),
					Opacity = 0.7,
				},
				Area("landuse_hospital", source, palette.Hospital, "hospital"),
				Area("landuse_industrial", source, palette.Industrial, "industrial"),
				Area("landuse_school", source, palette.School, "school", "university", "college"),
				Area("landuse_beach", source, palette.Beach, "beach"),
				Area("landuse_zoo", source, palette.Zoo, "zoo"),
				Area("landuse_aerodrome", source, palette.Aerodrome, "aerodrome"),
			];
		}

		private static IEnumerable<StyleLayer> Airports(ProtomapsPalette palette, string source) =>
		[
			new LineStyleLayer("roads_runway", source, "roads", palette.Runway, ZoomValue.Exponential(1.6, (10, 0), (12, 4), (18, 30)))
			{
				Filter = Is("kind_detail", "runway"),
			},
			new LineStyleLayer("roads_taxiway", source, "roads", palette.Runway, ZoomValue.Exponential(1.6, (13, 0), (13.5, 1), (15, 6)))
			{
				Filter = Is("kind_detail", "taxiway"),
				MinZoom = 13,
			},
			Area("landuse_runway", source, palette.Runway, "runway", "taxiway"),
		];

		// Drawn over water, so piers and dams reach out across it.
		private static IEnumerable<StyleLayer> PedestrianAreasAndPiers(ProtomapsPalette palette, string source) =>
		[
			Area("landuse_pedestrian", source, palette.Pedestrian, "pedestrian", "dam"),
			Area("landuse_pier", source, palette.Pier, "pier"),
		];

		// Over tunnels and under roads.
		private static IEnumerable<StyleLayer> Buildings(ProtomapsPalette palette, string source)
		{
			yield return new FillStyleLayer("buildings", source, "buildings", palette.Buildings)
			{
				Filter = IsAnyOf("kind", "building", "building_part"),
				Opacity = 0.5,
			};
		}

		// A land use area of the given kinds in one colour.
		private static FillStyleLayer Area(string id, string source, ColorRgba color, params string[] kinds) =>
			new(id, source, "landuse", color) { Filter = IsAnyOf("kind", kinds) };

		/// <summary>
		/// One fill layer per group of "kind" values, each in its own colour (MapLibre styles do this with a "match"
		/// expression inside one layer). With <paramref name="otherwise"/>, a last layer colours every other kind.
		/// </summary>
		private static IEnumerable<FillStyleLayer> FillsByKind(string id, string source, string sourceLayer, ZoomValue opacity,
			(string Name, ColorRgba Color, string[] Kinds)[] groups, ColorRgba? otherwise = null)
		{
			foreach (var (name, color, kinds) in groups)
				yield return new FillStyleLayer($"{id}_{name}", source, sourceLayer, color) { Filter = IsAnyOf("kind", kinds), Opacity = opacity };
			if (otherwise is { } rest)
			{
				var named = groups.SelectMany(g => g.Kinds).ToArray();
				yield return new FillStyleLayer($"{id}_other", source, sourceLayer, rest) { Filter = Not(IsAnyOf("kind", named)), Opacity = opacity };
			}
		}
	}
}
