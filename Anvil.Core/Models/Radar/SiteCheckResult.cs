using System;

namespace Anvil.Models
{
	/// <summary>
	/// One site's result from a live availability pass, reported the moment THAT site's probe lands - so the
	/// map can cascade grey -> colour site by site instead of flipping every marker when the slowest probe ends.
	/// <see cref="NewestUtc"/> is the newest archive volume's time (null when the probe failed: <see cref="IsLive"/> is then
	/// true, erring toward available), kept so the site can be re-graded as it ages between passes.
	/// </summary>
	public readonly record struct SiteCheckResult(string SiteId, bool IsLive, DateTimeOffset? NewestUtc = null);
}
