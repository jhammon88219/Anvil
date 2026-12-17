namespace Anvil.Models
{
	/// <summary>Where the map should fly for a pin that just landed, and how close.</summary>
	public sealed record PlaceFocus(double Longitude, double Latitude, double Zoom);
}
