using System;
using System.Collections.Generic;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Core.Themes.Protomaps
{
	public static partial class ProtomapsTheme
	{
		// See-through water (waterOpacity below 1): the polygons KNOCK OUT what is under them (a lake shows what is behind the
		// map, not the land), while streams and rivers, being lines, just blend at the same opacity.
		private static IEnumerable<StyleLayer> Water(ProtomapsPalette palette, string source, float waterOpacity)
		{
			var water = WaterColor(palette, waterOpacity);
			return
			[
				new FillStyleLayer("water", source, "water", water)
				{
					Filter = GeometryIs(MvtGeometryType.Polygon),
					Knockout = waterOpacity < 1,
				},
				new LineStyleLayer("water_stream", source, "water", water, 0.5)
				{
					Filter = Is("kind", "stream"),
					MinZoom = 14,
				},
				new LineStyleLayer("water_river", source, "water", water, ZoomValue.Exponential(1.6, (9, 0), (9.5, 1), (18, 12)))
				{
					Filter = Is("kind", "river"),
					MinZoom = 9,
				},
			];
		}

		// The palette's water at the theme's water opacity (the ocean is the background, in the same colour).
		private static ColorRgba WaterColor(ProtomapsPalette palette, float waterOpacity) =>
			palette.Water.WithAlpha(palette.Water.A * Math.Clamp(waterOpacity, 0, 1));
	}
}
