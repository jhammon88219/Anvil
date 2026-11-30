using System.Collections.Generic;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Core.Themes.Protomaps
{
	// Roads come in three levels, drawn at different points of the style: tunnels under buildings, roads at ground level,
	// and bridges over everything but labels. Each level draws casings first (wider lines in the casing colour) and then
	// the roads on top, so every road gets a thin edge either side.
	public static partial class ProtomapsTheme
	{
		// Road widths in pixels by zoom, shared by the roads and by the gap their casings leave for them. These are
		// properties, not fields, because static fields in partial class files initialise in no fixed order.
		private static ZoomValue HighwayWidth => ZoomValue.Exponential(1.6, (3, 0), (6, 1.1), (12, 1.6), (15, 5), (18, 15));
		private static ZoomValue MajorRoadWidth => ZoomValue.Exponential(1.6, (6, 0), (12, 1.6), (15, 3), (18, 13));
		private static ZoomValue MinorRoadWidth => ZoomValue.Exponential(1.6, (11, 0), (12.5, 0.5), (15, 2), (18, 11));
		private static ZoomValue ServiceRoadWidth => ZoomValue.Exponential(1.6, (13, 0), (18, 8));
		private static ZoomValue LinkWidth => ZoomValue.Exponential(1.6, (13, 0), (13.5, 1), (18, 11));
		private static ZoomValue OtherRoadWidth => ZoomValue.Exponential(1.6, (14, 0.5), (20, 12));

		// Paths and other small ways in tunnels and on bridges are drawn narrower than at ground level.
		private static ZoomValue OtherRoadOnStructureWidth => ZoomValue.Exponential(1.6, (14, 0), (20, 7));

		// The gap a highway or major road casing leaves runs a little ahead of the road itself at low zooms.
		private static ZoomValue HighwayCasingGap => ZoomValue.Exponential(1.6, (3, 0), (3.5, 0.5), (18, 15));
		private static ZoomValue MajorRoadCasingGap => ZoomValue.Exponential(1.6, (7, 0), (7.5, 0.5), (18, 13));

		// Casing edge widths: a pixel or so, appearing at the zoom where the road class gets an edge.
		private static ZoomValue HighwayCasingEdge => ZoomValue.Exponential(1.6, (7, 0), (7.5, 1), (20, 15));
		private static ZoomValue MajorRoadCasingEdge => ZoomValue.Exponential(1.6, (9, 0), (9.5, 1));
		private static ZoomValue MinorRoadCasingEdge => ZoomValue.Exponential(1.6, (12, 0), (12.5, 1));

		private static FeatureFilter AtGroundLevel => All(Not(Has("is_tunnel")), Not(Has("is_bridge")));
		private static FeatureFilter IsHighway => All(Is("kind", "highway"), Not(Has("is_link")));
		private static FeatureFilter IsOtherRoad => IsAnyOf("kind", "other", "path");
		private static FeatureFilter IsServiceRoad => All(Is("kind", "minor_road"), Is("kind_detail", "service"));
		private static FeatureFilter IsMinorRoadNotService => All(Is("kind", "minor_road"), Not(Is("kind_detail", "service")));

		// Dashed in the Protomaps style (drawn solid until the engine has dashes): the minor, link, major and highway
		// casings and the "other" roads.
		private static IEnumerable<StyleLayer> Tunnels(ProtomapsPalette palette, string source)
		{
			var tunnel = Has("is_tunnel");
			var notBridge = Not(Has("is_bridge"));
			var casing = palette.TunnelCasing;

			return
			[
				Casing("roads_tunnels_other_casing", source, casing, All(tunnel, IsOtherRoad), OtherRoadOnStructureWidth, 1),
				Casing("roads_tunnels_minor_casing", source, casing, All(tunnel, Is("kind", "minor_road")), MinorRoadWidth, MinorRoadCasingEdge),
				Casing("roads_tunnels_link_casing", source, casing, All(tunnel, Has("is_link")), LinkWidth, MinorRoadCasingEdge),
				Casing("roads_tunnels_major_casing", source, casing, All(tunnel, notBridge, Is("kind", "major_road")), MajorRoadCasingGap, MajorRoadCasingEdge),
				Casing("roads_tunnels_highway_casing", source, casing, All(tunnel, notBridge, IsHighway), HighwayCasingGap, HighwayCasingEdge),

				Road("roads_tunnels_other", source, palette.Tunnel, All(tunnel, IsOtherRoad), OtherRoadOnStructureWidth),
				Road("roads_tunnels_minor", source, palette.Tunnel, All(tunnel, Is("kind", "minor_road")), MinorRoadWidth),
				Road("roads_tunnels_link", source, palette.Tunnel, All(tunnel, Has("is_link")), LinkWidth),
				Road("roads_tunnels_major", source, palette.Tunnel, All(tunnel, Is("kind", "major_road")), MajorRoadWidth),
				.. Highways("roads_tunnels_highway", source, palette.Tunnel, palette.Interstate, All(tunnel, IsHighway)),
			];
		}

		// Ground level. Casings of the big roads are drawn twice: below zoom 12 just before their own road, so a major
		// road's edge covers the minor roads it crosses; from 12 with the other casings, so minor roads join it cleanly.
		private static IEnumerable<StyleLayer> Roads(ProtomapsPalette palette, string source)
		{
			var casing = palette.Casing;
			var majorRoad = All(AtGroundLevel, Is("kind", "major_road"));
			var highway = All(AtGroundLevel, IsHighway);

			return
			[
				Road("roads_pier", source, palette.Pier, Is("kind_detail", "pier"), ZoomValue.Exponential(1.6, (12, 0), (12.5, 0.5), (20, 16))),

				Casing("roads_minor_service_casing", source, casing, All(AtGroundLevel, IsServiceRoad), ServiceRoadWidth,
					ZoomValue.Exponential(1.6, (13, 0), (13.5, 0.8))) with { MinZoom = 13 },
				Casing("roads_minor_casing", source, casing, All(AtGroundLevel, IsMinorRoadNotService), MinorRoadWidth, MinorRoadCasingEdge),
				Casing("roads_link_casing", source, casing, Has("is_link"), LinkWidth,
					ZoomValue.Exponential(1.6, (13, 0), (13.5, 1.5))) with { MinZoom = 13 },
				Casing("roads_major_casing_late", source, casing, majorRoad, MajorRoadWidth, MajorRoadCasingEdge) with { MinZoom = 12 },
				Casing("roads_highway_casing_late", source, casing, highway, HighwayCasingGap, HighwayCasingEdge) with { MinZoom = 12 },

				Road("roads_other", source, palette.OtherRoad, All(AtGroundLevel, IsOtherRoad, Not(Is("kind_detail", "pier"))), OtherRoadWidth),
				Road("roads_link", source, palette.Link, Has("is_link"), LinkWidth),
				Road("roads_minor_service", source, palette.OtherRoad, All(AtGroundLevel, IsServiceRoad), ServiceRoadWidth),
				Road("roads_minor", source, palette.MinorRoad, All(AtGroundLevel, IsMinorRoadNotService), MinorRoadWidth),

				Casing("roads_major_casing_early", source, casing, majorRoad, MajorRoadCasingGap, MajorRoadCasingEdge) with { MaxZoom = 12 },
				Road("roads_major", source, palette.MajorRoad, majorRoad, MajorRoadWidth),

				Casing("roads_highway_casing_early", source, casing, highway, HighwayCasingGap,
					ZoomValue.Exponential(1.6, (7, 0), (7.5, 1))) with { MaxZoom = 12 },
				.. Highways("roads_highway", source, palette.Highway, palette.Interstate, highway),
			];
		}

		// Dashed in the Protomaps style; drawn solid until the engine has dashes.
		private static IEnumerable<StyleLayer> Rail(ProtomapsPalette palette, string source)
		{
			yield return new LineStyleLayer("roads_rail", source, "roads", palette.Rail, ZoomValue.Exponential(1.6, (3, 0), (6, 0.15), (18, 9)))
			{
				Filter = Is("kind", "rail"),
				Opacity = 0.5,
			};
		}

		// From zoom 12, over the boundaries. The "other" bridge roads are dashed in the Protomaps style.
		private static IEnumerable<StyleLayer> Bridges(ProtomapsPalette palette, string source)
		{
			var bridge = Has("is_bridge");
			var casing = palette.Casing;
			var highway = All(bridge, IsHighway);

			IEnumerable<StyleLayer> layers =
			[
				Casing("roads_bridges_other_casing", source, casing, All(bridge, IsOtherRoad), OtherRoadOnStructureWidth, 1),
				Casing("roads_bridges_link_casing", source, casing, All(bridge, Has("is_link")), LinkWidth,
					ZoomValue.Exponential(1.6, (12, 0), (12.5, 1.5))),
				Casing("roads_bridges_minor_casing", source, casing, All(bridge, Is("kind", "minor_road")), MinorRoadWidth,
					ZoomValue.Exponential(1.6, (13, 0), (13.5, 0.8))),
				Casing("roads_bridges_major_casing", source, casing, All(bridge, Is("kind", "major_road")),
					ZoomValue.Exponential(1.6, (7, 0), (7.5, 0.5), (18, 10)), ZoomValue.Exponential(1.6, (9, 0), (9.5, 1.5))),

				Road("roads_bridges_other", source, palette.OtherRoad, All(bridge, IsOtherRoad), OtherRoadOnStructureWidth),
				Road("roads_bridges_minor", source, palette.MinorRoad, All(bridge, Is("kind", "minor_road")), MinorRoadWidth),
				Road("roads_bridges_link", source, palette.MinorRoad, All(bridge, Has("is_link")), LinkWidth),
				Road("roads_bridges_major", source, palette.MajorRoad, All(bridge, Is("kind", "major_road")), MajorRoadWidth),

				Casing("roads_bridges_highway_casing", source, casing, highway, HighwayCasingGap, HighwayCasingEdge),
			];

			// Bridge highways are the one bridge layer without a minimum zoom.
			foreach (var layer in layers)
				yield return layer with { MinZoom = 12 };
			foreach (var layer in Highways("roads_bridges_highway", source, palette.Highway, palette.Interstate, highway))
				yield return layer;
		}

		private static LineStyleLayer Road(string id, string source, ColorRgba color, FeatureFilter filter, ZoomValue width) =>
			new(id, source, "roads", color, width) { Filter = filter };

		// A casing: two edges of edgeWidth either side of a gap as wide as the road it outlines.
		private static LineStyleLayer Casing(string id, string source, ColorRgba color, FeatureFilter filter, ZoomValue gap, ZoomValue edgeWidth) =>
			new(id, source, "roads", color, edgeWidth) { Filter = filter, GapWidth = gap };

		/// <summary>
		/// Highways in one colour or, when the palette picks out Interstates, three layers: every highway in the
		/// Interstate colour below zoom 8 (where hardly any others show), then from zoom 8 the others in their own colour
		/// with the Interstates on top.
		/// </summary>
		private static IEnumerable<LineStyleLayer> Highways(string id, string source, ColorRgba color, ColorRgba? interstate, FeatureFilter filter)
		{
			if (interstate is not { } interstateColor)
			{
				yield return Road(id, source, color, filter, HighwayWidth);
				yield break;
			}

			var isInterstate = Is("network", "US:I");
			yield return Road($"{id}_overview", source, interstateColor, filter, HighwayWidth) with { MaxZoom = 8 };
			yield return Road(id, source, color, All(filter, Not(isInterstate)), HighwayWidth) with { MinZoom = 8 };
			yield return Road($"{id}_interstate", source, interstateColor, All(filter, isInterstate), HighwayWidth) with { MinZoom = 8 };
		}
	}
}
