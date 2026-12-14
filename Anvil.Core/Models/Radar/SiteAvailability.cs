namespace Anvil.Models
{
	/// <summary>
	/// What the app currently KNOWS about a radar site's data feed. <see cref="Unknown"/> until the first
	/// availability pass lands (and again right after leaving PastCast, until the live pass does), so a site
	/// is never shown green just because nobody has checked it yet. The rules are in <c>RadarSiteStatus</c>.
	/// </summary>
	public enum SiteAvailability
	{
		Unknown,
		Online,
		Offline,

		/// <summary>Up, but its live data is late (orange): past <c>RadarSiteStatus.LiveDelayed</c>, not yet Offline.
		/// Still loadable. Live mode only; PastCast never uses it.</summary>
		Delayed,
	}
}
