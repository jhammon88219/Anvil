namespace NativeMaps.Core.Themes.Protomaps
{
	public sealed partial record ProtomapsPalette
	{
		/// <summary>A mid-grey map to put data on, with solid black state lines and no land cover.</summary>
		public static ProtomapsPalette Grayscale { get; } = new()
		{
			Name = "Grayscale",

			Earth = Hex("#999999"),
			Landcover = null,
			Park = Hex("#c2c2c2"),
			Wood = Hex("#c2c2c2"),
			Grass = Hex("#c2c2c2"),
			Glacier = Hex("#d2d2d2"),
			Sand = Hex("#d2d2d2"),
			Military = Hex("#c7c7c7"),
			Hospital = Hex("#d0d0d0"),
			Industrial = Hex("#c6c6c6"),
			School = Hex("#d0d0d0"),
			Beach = Hex("#d2d2d2"),
			Zoo = Hex("#c7c7c7"),
			Aerodrome = Hex("#c9c9c9"),
			Runway = Hex("#f5f5f5"),
			Pedestrian = Hex("#c4c4c4"),
			Pier = Hex("#b8b8b8"),
			Buildings = Hex("#e0e0e0"),

			Water = Hex("#707070"),

			Highway = Hex("#ebebeb"),
			Interstate = null,
			MajorRoad = Hex("#ebebeb"),
			MinorRoad = Hex("#e0e0e0"),
			Link = Hex("#ebebeb"),
			OtherRoad = Hex("#e0e0e0"),
			Casing = Hex("#cccccc"),
			TunnelCasing = Hex("#b8b8b8"),
			Tunnel = Hex("#d6d6d6"),
			Rail = Hex("#f5f5f5"),

			CountryBoundary = Hex("#5c5c5c"),
			Boundary = Hex("#000000"),
			RegionBoundaryWidth = 1.2,
			BoundaryWidth = 1.2,
			CountyBoundary = null,

			WaterLabel = Hex("#7a7a7a"),
			WaterLabelHalo = Hex("#a3a3a3"),
			MinorRoadLabel = Hex("#999999"),
			MinorRoadLabelHalo = Hex("#e0e0e0"),
			MajorRoadLabel = Hex("#8f8f8f"),
			MajorRoadLabelHalo = Hex("#ebebeb"),
			MinorPlaceLabel = Hex("#7a7a7a"),
			MinorPlaceLabelHalo = Hex("#cccccc"),
			RegionLabel = Hex("#999999"),
			RegionLabelHalo = Hex("#cccccc"),
			LocalityLabel = Hex("#474747"),
			LocalityLabelHalo = Hex("#cccccc"),
			CountryLabel = Hex("#858585"),
			CountryLabelHalo = Hex("#cccccc"),
			LabelHaloWidth = 1,
		};
	}
}
