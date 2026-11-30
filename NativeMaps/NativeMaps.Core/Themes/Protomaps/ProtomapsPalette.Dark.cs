namespace NativeMaps.Core.Themes.Protomaps
{
	public sealed partial record ProtomapsPalette
	{
		/// <summary>The everyday dark map: slate water, near-black land, grey roads.</summary>
		public static ProtomapsPalette Dark { get; } = new()
		{
			Name = "Dark",

			Earth = Hex("#1f1f1f"),
			Landcover = new ProtomapsPaletteLandcover
			{
				Grassland = Hex("#1e291f"),
				Barren = Hex("#262624"),
				UrbanArea = Hex("#1c1c1c"),
				Farmland = Hex("#1f2420"),
				Glacier = Hex("#2b2b2b"),
				Scrub = Hex("#22241e"),
				Forest = Hex("#1c2925"),
			},
			Park = Hex("#192a24"),
			Wood = Hex("#202121"),
			Grass = Hex("#222323"),
			Glacier = Hex("#1c1c1c"),
			Sand = Hex("#212123"),
			Military = Hex("#222323"),
			Hospital = Hex("#252424"),
			Industrial = Hex("#222222"),
			School = Hex("#262323"),
			Beach = Hex("#28282a"),
			Zoo = Hex("#222323"),
			Aerodrome = Hex("#1e1e1e"),
			Runway = Hex("#333333"),
			Pedestrian = Hex("#1e1e1e"),
			Pier = Hex("#333333"),
			Buildings = Hex("#111111"),

			Water = Hex("#31353f"),

			Highway = Hex("#474747"),
			Interstate = null,
			MajorRoad = Hex("#3d3d3d"),
			MinorRoad = Hex("#333333"),
			Link = Hex("#3d3d3d"),
			OtherRoad = Hex("#333333"),
			Casing = Hex("#1f1f1f"),
			TunnelCasing = Hex("#141414"),
			Tunnel = Hex("#292929"),
			Rail = Hex("#000000"),

			CountryBoundary = Hex("#5b6374"),
			Boundary = Hex("#5b6374"),
			RegionBoundaryWidth = 0.4,
			BoundaryWidth = 0.4,
			CountyBoundary = null,

			WaterLabel = Hex("#717784"),
			WaterLabelHalo = Hex("#31353f"),
			MinorRoadLabel = Hex("#525252"),
			MinorRoadLabelHalo = Hex("#1f1f1f"),
			MajorRoadLabel = Hex("#666666"),
			MajorRoadLabelHalo = Hex("#1f1f1f"),
			MinorPlaceLabel = Hex("#525252"),
			MinorPlaceLabelHalo = Hex("#1f1f1f"),
			RegionLabel = Hex("#3d3d3d"),
			RegionLabelHalo = Hex("#1f1f1f"),
			LocalityLabel = Hex("#7a7a7a"),
			LocalityLabelHalo = Hex("#212121"),
			CountryLabel = Hex("#5c5c5c"),
			CountryLabelHalo = Hex("#1f1f1f"),
			LabelHaloWidth = 1,
		};
	}
}
