using System.Collections.Generic;
using System.Linq;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Core.Themes.Protomaps
{
	// Labels, in rising importance: the label placer works from the last layer back, so country, town and state names
	// get first pick of the space and house numbers last. Names come from "name" (the local name).
	public static partial class ProtomapsTheme
	{
		// House numbers, water and island names, and road names.
		private static IEnumerable<StyleLayer> MinorLabels(ProtomapsPalette palette, string source)
		{
			var halo = palette.LabelHaloWidth;

			return
			[
				new SymbolStyleLayer("address_label", source, "buildings", "addr_housenumber", 12, palette.MinorRoadLabel)
				{
					Filter = Is("kind", "address"),
					Font = LabelFonts.NotoSansItalic,
					HaloColor = palette.MinorRoadLabelHalo,
					HaloWidth = halo,
					MinZoom = 18,
				},

				new SymbolStyleLayer("water_waterway_label", source, "water", "name", 12, palette.WaterLabel)
				{
					Filter = IsAnyOf("kind", "river", "stream"),
					Placement = SymbolPlacement.Line,
					Font = LabelFonts.NotoSansItalic,
					HaloColor = palette.WaterLabelHalo,
					HaloWidth = halo,
					MinZoom = 13,
				},

				new SymbolStyleLayer("roads_labels_minor", source, "roads", "name", 12, palette.MinorRoadLabel)
				{
					Filter = IsAnyOf("kind", "minor_road", "other", "path"),
					Placement = SymbolPlacement.Line,
					HaloColor = palette.MinorRoadLabelHalo,
					HaloWidth = halo,
					SortKey = "min_zoom",
					MinZoom = 15,
				},

				new SymbolStyleLayer("water_label_ocean", source, "water", "name", ZoomValue.Linear((3, 10), (10, 12)), palette.WaterLabel)
				{
					Filter = IsAnyOf("kind", "sea", "ocean", "bay", "strait", "fjord"),
					Font = LabelFonts.NotoSansItalic,
					HaloColor = palette.WaterLabelHalo,
					HaloWidth = halo,
					Uppercase = true,
				},

				new SymbolStyleLayer("earth_label_islands", source, "earth", "name", 10, palette.MinorPlaceLabel)
				{
					Filter = Is("kind", "island"),
					Font = LabelFonts.NotoSansItalic,
					HaloColor = palette.MinorPlaceLabelHalo,
					HaloWidth = halo,
				},

				new SymbolStyleLayer("water_label_lakes", source, "water", "name", ZoomValue.Linear((3, 10), (6, 12)), palette.WaterLabel)
				{
					Filter = IsAnyOf("kind", "lake", "water"),
					Font = LabelFonts.NotoSansItalic,
					HaloColor = palette.WaterLabelHalo,
					HaloWidth = halo,
				},

				new SymbolStyleLayer("roads_labels_major", source, "roads", "name", 12, palette.MajorRoadLabel)
				{
					Filter = IsAnyOf("kind", "highway", "major_road"),
					Placement = SymbolPlacement.Line,
					HaloColor = palette.MajorRoadLabelHalo,
					HaloWidth = halo,
					SortKey = "min_zoom",
					MinZoom = 11,
				},
			];
		}

		// Neighbourhoods, states, towns and countries. Places rank by "sort_key" where the tiles have one, else "min_zoom".
		private static IEnumerable<StyleLayer> PlaceLabels(ProtomapsPalette palette, string source)
		{
			var halo = palette.LabelHaloWidth;

			var subplace = new SymbolStyleLayer("places_subplace", source, "places", "name",
				ZoomValue.Exponential(1.2, (11, 8), (14, 14), (18, 24)), palette.MinorPlaceLabel)
			{
				Filter = IsAnyOf("kind", "neighbourhood", "macrohood"),
				HaloColor = palette.MinorPlaceLabelHalo,
				HaloWidth = halo,
				Uppercase = true,
				SortKey = "sort_key",
				SortKeyFallback = "min_zoom",
				Padding = ZoomValue.Linear((5, 2), (8, 4), (12, 18), (15, 20)),
			};

			var region = new SymbolStyleLayer("places_region", source, "places", "name", ZoomValue.Linear((3, 11), (7, 16)), palette.RegionLabel)
			{
				Filter = Is("kind", "region"),
				HaloColor = palette.RegionLabelHalo,
				HaloWidth = halo,
				Uppercase = true,
				SortKey = "sort_key",
			};

			// Bigger towns are written larger from further out. The biggest (those shown from zoom 5 or earlier) are in
			// the medium weight.
			var townSizes = SizesByRank("population_rank",
				(2, 13, 8, 13), (4, 13, 10, 15), (6, 12, 11, 17), (8, 11, 11, 18), (10, 9, 12, 20), (15, 8, 12, 22));
			var shownEarly = Compare("min_zoom", Comparison.LessOrEqual, 5);
			var towns = townSizes.SelectMany(band => new[]
			{
				Town($"places_locality_{band.Name}", band, Not(shownEarly), LabelFonts.NotoSansRegular),
				Town($"places_locality_{band.Name}_major", band, shownEarly, LabelFonts.NotoSansMedium),
			});

			var countries = SizesByRank("population_rank", (2, 10, 8, 12), (6, 8, 10, 18), (8, 7, 11, 20))
				.Select(band => new SymbolStyleLayer($"places_country_{band.Name}", source, "places", "name", band.Size, palette.CountryLabel)
				{
					Filter = All(Is("kind", "country"), band.Filter),
					Font = LabelFonts.NotoSansMedium,
					HaloColor = palette.CountryLabelHalo,
					HaloWidth = halo,
					Uppercase = true,
					SortKey = "sort_key",
					SortKeyFallback = "min_zoom",
				});

			return [subplace, region, .. towns, .. countries];

			SymbolStyleLayer Town(string id, RankBand band, FeatureFilter weight, string font) =>
				new(id, source, "places", "name", band.Size, palette.LocalityLabel)
				{
					Filter = All(Is("kind", "locality"), band.Filter, weight),
					Font = font,
					HaloColor = palette.LocalityLabelHalo,
					HaloWidth = halo,
					SortKey = "sort_key",
					SortKeyFallback = "min_zoom",
					Padding = ZoomValue.Linear((5, 3), (8, 7), (12, 11)),
				};
		}

		/// <summary>One band of features by rank, with its text size by zoom; see <see cref="SizesByRank"/>.</summary>
		private readonly record struct RankBand(string Name, FeatureFilter Filter, ZoomValue Size);

		/// <summary>
		/// Text sizes that depend on a numeric rank as well as zoom: at each zoom stop, features ranked below the stop's
		/// threshold get its small size and the rest its large one (MapLibre styles write this as a per-feature "case"
		/// inside a zoom "interpolate"). Since a layer has one size, this returns one band of ranks per distinct threshold
		/// gap, lowest ranks first, each with the sizes its ranks get. Features without the rank match no band, as in
		/// MapLibre, where they get size 0.
		/// </summary>
		private static IEnumerable<RankBand> SizesByRank(string rank, params (double Zoom, int Threshold, double Small, double Large)[] stops)
		{
			var thresholds = stops.Select(s => s.Threshold).Distinct().Order().ToArray();
			for (var band = 0; band <= thresholds.Length; band++)
			{
				int? lowest = band > 0 ? thresholds[band - 1] : null;
				int? belowOf = band < thresholds.Length ? thresholds[band] : null;
				// Any rank in the band gives the same sizes; take its lowest (or one under the first threshold).
				var sample = lowest ?? thresholds[0] - 1;
				var size = ZoomValue.Linear(stops.Select(s => (s.Zoom, sample < s.Threshold ? s.Small : s.Large)).ToArray());

				var name = (lowest, belowOf) switch
				{
					(null, { } upper) => $"rank_below_{upper}",
					({ } lower, null) => $"rank_{lower}_up",
					({ } lower, { } upper) => upper - lower == 1 ? $"rank_{lower}" : $"rank_{lower}_to_{upper - 1}",
					_ => "all",
				};
				var filter = (lowest, belowOf) switch
				{
					(null, { } upper) => Compare(rank, Comparison.Less, upper),
					({ } lower, null) => Compare(rank, Comparison.GreaterOrEqual, lower),
					({ } lower, { } upper) => All(Compare(rank, Comparison.GreaterOrEqual, lower), Compare(rank, Comparison.Less, upper)),
					_ => Has(rank),
				};
				yield return new RankBand(name, filter, size);
			}
		}
	}
}
