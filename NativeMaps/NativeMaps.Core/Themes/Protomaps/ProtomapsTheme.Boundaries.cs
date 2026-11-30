using System.Collections.Generic;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Core.Themes.Protomaps
{
	// Borders, over the ground-level roads and under bridges. "kind_detail" is the OpenStreetMap admin level: 2 for
	// countries, 4 for states and provinces, 6 for counties. The Protomaps style dashes them from zoom 4; drawn solid
	// until the engine has dashes.
	public static partial class ProtomapsTheme
	{
		private static IEnumerable<StyleLayer> Boundaries(ProtomapsPalette palette, string source)
		{
			var inner = Compare("kind_detail", Comparison.Greater, 2);
			var isRegion = Is("kind", "region");
			var isCounty = Is("kind", "county");

			yield return new LineStyleLayer("boundaries_country", source, "boundaries", palette.CountryBoundary, 0.7)
			{
				Filter = Compare("kind_detail", Comparison.LessOrEqual, 2),
			};

			if (palette.CountyBoundary is { } countyColor)
			{
				yield return new LineStyleLayer("boundaries_county", source, "boundaries", countyColor, palette.BoundaryWidth)
				{
					Filter = All(inner, isCounty),
				};
			}

			var otherInner = palette.CountyBoundary == null ? All(inner, Not(isRegion)) : All(inner, Not(isRegion), Not(isCounty));
			yield return new LineStyleLayer("boundaries", source, "boundaries", palette.Boundary, palette.BoundaryWidth)
			{
				Filter = otherInner,
			};

			yield return new LineStyleLayer("boundaries_region", source, "boundaries", palette.Boundary, palette.RegionBoundaryWidth)
			{
				Filter = All(inner, isRegion),
			};
		}
	}
}
