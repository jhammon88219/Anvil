namespace Anvil.Models
{
	/// <summary>
	/// Where the text of a clicked warning or storm report shows: on the map as a card at the click, or in the NowCast /
	/// PastCast pane's "Selected Details" section. A token string (as <see cref="DistanceUnits"/>), so an unknown saved
	/// value falls back to the pane instead of failing the settings load.
	/// </summary>
	public static class DetailsPlace
	{
		public const string Map = "map";

		public const string Pane = "pane";

		/// <summary>The token itself when it is one of ours, else the pane (the default).</summary>
		public static string Normalize(string? token) => token == Map ? Map : Pane;
	}

	/// <summary>
	/// The last map feature whose details were opened (a warning, a storm report): its card's content and where the click
	/// landed, so the same card can move between the map and the pane without a second click.
	/// </summary>
	/// <param name="Pane">The map pane that was clicked (0 unless the map is split).</param>
	public sealed record ClickedDetails(MapPopup Popup, double Longitude, double Latitude, int Pane);
}
