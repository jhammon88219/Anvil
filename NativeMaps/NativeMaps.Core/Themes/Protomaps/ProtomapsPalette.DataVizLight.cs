namespace NativeMaps.Core.Themes.Protomaps
{
	public sealed partial record ProtomapsPalette
	{
		/// <summary>
		/// A quiet light-grey map to put data on: no colour of its own, no land cover, and stronger black state lines.
		/// </summary>
		public static ProtomapsPalette DataVizLight { get; } = new()
		{
			Name = "Data viz light",

			Earth = Hex("#e0e0e0"),
			Landcover = null,
			Park = Hex("#dddddd"),
			Wood = Hex("#dcdcdc"),
			Grass = Hex("#dcdcdc"),
			Glacier = Hex("#dddddd"),
			Sand = Hex("#dcdcdc"),
			Military = Hex("#d9d9d9"),
			Hospital = Hex("#dadada"),
			Industrial = Hex("#dddddd"),
			School = Hex("#dadada"),
			Beach = Hex("#d8d8d8"),
			Zoo = Hex("#d9d9d9"),
			Aerodrome = Hex("#dedede"),
			Runway = Hex("#d2d2d2"),
			Pedestrian = Hex("#dedede"),
			Pier = Hex("#d2d2d2"),
			Buildings = Hex("#d2d2d2"),

			Water = Hex("#c1c1c1"),

			Highway = Hex("#cecece"),
			Interstate = null,
			MajorRoad = Hex("#cecece"),
			MinorRoad = Hex("#d7d7d7"),
			Link = Hex("#cecece"),
			OtherRoad = Hex("#d7d7d7"),
			Casing = Hex("#e0e0e0"),
			TunnelCasing = Hex("#dddddd"),
			Tunnel = Hex("#bcbcbc"),
			Rail = Hex("#bcbcbc"),

			CountryBoundary = Hex("#989898"),
			Boundary = Hex("#000000"),
			RegionBoundaryWidth = 0.8,
			BoundaryWidth = 0.8,
			CountyBoundary = null,

			WaterLabel = Hex("#989898"),
			WaterLabelHalo = Hex("#c1c1c1"),
			MinorRoadLabel = Hex("#989898"),
			MinorRoadLabelHalo = Hex("#e0e0e0"),
			MajorRoadLabel = Hex("#868686"),
			MajorRoadLabelHalo = Hex("#e0e0e0"),
			MinorPlaceLabel = Hex("#7e7e7e"),
			MinorPlaceLabelHalo = Hex("#e0e0e0"),
			RegionLabel = Hex("#9d9d9d"),
			RegionLabelHalo = Hex("#e0e0e0"),
			LocalityLabel = Hex("#515151"),
			LocalityLabelHalo = Hex("#e0e0e0"),
			CountryLabel = Hex("#a2a2a2"),
			CountryLabelHalo = Hex("#e0e0e0"),
			LabelHaloWidth = 1,
		};
	}
}
