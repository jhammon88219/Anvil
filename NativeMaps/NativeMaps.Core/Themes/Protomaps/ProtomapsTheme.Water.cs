using System.Collections.Generic;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Core.Themes.Protomaps
{
	public static partial class ProtomapsTheme
	{
		private static IEnumerable<StyleLayer> Water(ProtomapsPalette palette, string source) =>
		[
			new FillStyleLayer("water", source, "water", palette.Water)
			{
				Filter = GeometryIs(MvtGeometryType.Polygon),
			},
			new LineStyleLayer("water_stream", source, "water", palette.Water, 0.5)
			{
				Filter = Is("kind", "stream"),
				MinZoom = 14,
			},
			new LineStyleLayer("water_river", source, "water", palette.Water, ZoomValue.Exponential(1.6, (9, 0), (9.5, 1), (18, 12)))
			{
				Filter = Is("kind", "river"),
				MinZoom = 9,
			},
		];
	}
}
