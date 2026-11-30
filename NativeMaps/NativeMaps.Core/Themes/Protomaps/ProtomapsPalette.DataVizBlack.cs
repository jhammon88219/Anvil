namespace NativeMaps.Core.Themes.Protomaps
{
	public sealed partial record ProtomapsPalette
	{
		/// <summary>
		/// A black map to put data on: Interstates picked out in light grey, bold white state lines, separate county lines,
		/// and wide halos so labels read over bright data.
		/// </summary>
		public static ProtomapsPalette DataVizBlack { get; } = new()
		{
			Name = "Data viz black",

			Earth = Hex("#000000"),
			Landcover = null,
			Park = Hex("#181818"),
			Wood = Hex("#1a1a1a"),
			Grass = Hex("#1c1c1c"),
			Glacier = Hex("#191919"),
			Sand = Hex("#161616"),
			Military = Hex("#191919"),
			Hospital = Hex("#1d1d1d"),
			Industrial = Hex("#101010"),
			School = Hex("#111111"),
			Beach = Hex("#1f1f1f"),
			Zoo = Hex("#191919"),
			Aerodrome = Hex("#191919"),
			Runway = Hex("#323232"),
			Pedestrian = Hex("#191919"),
			Pier = Hex("#0a0a0a"),
			Buildings = Hex("#0a0a0a"),

			Water = Hex("#121212"),

			Highway = Hex("#292929"),
			Interstate = Hex("#d8d8d8cc"),
			MajorRoad = Hex("#292929"),
			MinorRoad = Hex("#1f1f1f"),
			Link = Hex("#1f1f1f"),
			OtherRoad = Hex("#1f1f1f"),
			Casing = Hex("#141414"),
			TunnelCasing = Hex("#101010"),
			Tunnel = Hex("#292929"),
			Rail = Hex("#292929"),

			CountryBoundary = Hex("#707070"),
			Boundary = Hex("#ffffff"),
			RegionBoundaryWidth = 1.8,
			BoundaryWidth = 1.2,
			CountyBoundary = Hex("#202020"),

			WaterLabel = Hex("#f6f6f6"),
			WaterLabelHalo = Hex("#333333"),
			MinorRoadLabel = Hex("#d6d6d6"),
			MinorRoadLabelHalo = Hex("#141414"),
			MajorRoadLabel = Hex("#e6e6e6"),
			MajorRoadLabelHalo = Hex("#141414"),
			MinorPlaceLabel = Hex("#e6e6e6"),
			MinorPlaceLabelHalo = Hex("#141414"),
			RegionLabel = Hex("#c6c6c6"),
			RegionLabelHalo = Hex("#141414"),
			LocalityLabel = Hex("#ffffff"),
			LocalityLabelHalo = Hex("#141414"),
			CountryLabel = Hex("#f6f6f6"),
			CountryLabelHalo = Hex("#141414"),
			LabelHaloWidth = 2.5,
		};
	}
}
