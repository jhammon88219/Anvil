namespace NativeMaps.Core.Themes.Protomaps
{
	public sealed partial record ProtomapsPalette
	{
		/// <summary>The everyday light map: blue water, green parks, white roads.</summary>
		public static ProtomapsPalette Light { get; } = new()
		{
			Name = "Light",

			Earth = Hex("#e2dfda"),
			Landcover = new ProtomapsPaletteLandcover
			{
				Grassland = Hex("#d2efcf"),
				Barren = Hex("#fff3d7"),
				UrbanArea = Hex("#e6e6e6"),
				Farmland = Hex("#d8efd2"),
				Glacier = Hex("#ffffff"),
				Scrub = Hex("#eaefd2"),
				Forest = Hex("#c4e7d2"),
			},
			Park = Hex("#9cd3b4"),
			Wood = Hex("#a0d9a0"),
			Grass = Hex("#99d2bb"),
			Glacier = Hex("#e7e7e7"),
			Sand = Hex("#e2e0d7"),
			Military = Hex("#c6dcdc"),
			Hospital = Hex("#e4dad9"),
			Industrial = Hex("#d1dde1"),
			School = Hex("#e4ded7"),
			Beach = Hex("#e8e4d0"),
			Zoo = Hex("#c6dcdc"),
			Aerodrome = Hex("#dadbdf"),
			Runway = Hex("#e9e9ed"),
			Pedestrian = Hex("#e3e0d4"),
			Pier = Hex("#e0e0e0"),
			Buildings = Hex("#cccccc"),

			Water = Hex("#80deea"),

			Highway = Hex("#ffffff"),
			Interstate = null,
			MajorRoad = Hex("#ffffff"),
			MinorRoad = Hex("#ffffff"),
			Link = Hex("#ffffff"),
			OtherRoad = Hex("#ebebeb"),
			Casing = Hex("#e0e0e0"),
			TunnelCasing = Hex("#e0e0e0"),
			Tunnel = Hex("#d5d5d5"),
			Rail = Hex("#a7b1b3"),

			CountryBoundary = Hex("#adadad"),
			Boundary = Hex("#adadad"),
			RegionBoundaryWidth = 0.4,
			BoundaryWidth = 0.4,
			CountyBoundary = null,

			WaterLabel = Hex("#728dd4"),
			WaterLabelHalo = Hex("#80deea"),
			MinorRoadLabel = Hex("#91888b"),
			MinorRoadLabelHalo = Hex("#ffffff"),
			MajorRoadLabel = Hex("#938a8d"),
			MajorRoadLabelHalo = Hex("#ffffff"),
			MinorPlaceLabel = Hex("#8f8f8f"),
			MinorPlaceLabelHalo = Hex("#e0e0e0"),
			RegionLabel = Hex("#b3b3b3"),
			RegionLabelHalo = Hex("#e0e0e0"),
			LocalityLabel = Hex("#5c5c5c"),
			LocalityLabelHalo = Hex("#e0e0e0"),
			CountryLabel = Hex("#a3a3a3"),
			CountryLabelHalo = Hex("#e2dfda"),
			LabelHaloWidth = 1,
		};
	}
}
