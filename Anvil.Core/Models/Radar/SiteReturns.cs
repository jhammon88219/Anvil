namespace Anvil.Models
{
	/// <summary>What a radar site is seeing, as marked on its key on the map.</summary>
	public enum SiteReturnsKind
	{
		/// <summary>No recent classification to go on. Not the same as <see cref="None"/>.</summary>
		NoData,

		/// <summary>A recent classification with nothing worth a look.</summary>
		None,
		Rain,
		Snow,
		Hail,

		/// <summary>Birds, bats and insects, and no weather worth marking.</summary>
		Biological,
	}

	/// <summary>One site's returns: what they are, and whether they cover a lot of its range.</summary>
	public readonly record struct SiteReturns(SiteReturnsKind Kind, bool IsALot = false);

	/// <summary>
	/// The area, in square kilometres, each group of classes covers in one radar's hydrometeor classification.
	/// "Low" is the part close enough to the radar that its beam is within about 1.5 km of the ground.
	/// </summary>
	public readonly record struct HydrometeorAreas(double Biological, double Precipitation, double LowFrozen, double LowLiquid, double LowHail);
}
