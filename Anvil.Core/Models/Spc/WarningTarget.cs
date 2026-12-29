using System;

namespace Anvil.Models
{
	/// <summary>
	/// One active warning as a place to FLY TO - what the NowCast tiles' arrows step through
	/// (<c>WarningStepper</c>). Built by <c>WarningService</c> from the same merged set the map draws.
	/// </summary>
	/// <param name="Id">The CAP URN - the merge key, stable across refreshes.</param>
	/// <param name="Phenom">TO / SV / FF.</param>
	/// <param name="Tier">0 base, 1 considerable (PDS), 2 catastrophic/destructive (an Emergency).</param>
	/// <param name="Sent">When NWS issued this version (CAP <c>sent</c>); <see cref="DateTimeOffset.MinValue"/> if unknown.</param>
	/// <param name="Place">The first county/zone of CAP's <c>areaDesc</c> ("Cleveland, OK"); may be empty.</param>
	/// <param name="GeometryJson">The polygon as GeoJSON - the map flashes it with this, so the flash works
	/// even while the warning layer isn't drawn.</param>
	/// <param name="Key">The EVENT's VTEC key, "OUN.TO.W.12" (office, phenom, sig, ETN) - the same warning across its
	/// follow-up statements AND across sources (CAP <-> IEM; the Warnings section's day list joins on it). "" if unknown.</param>
	/// <param name="Ends">When the event ends (VTEC end time); default if unknown.</param>
	/// <param name="Zone">The first zone code CAP lists (<c>geocode.UGC</c>, "AMZ450", "OKC027"); "" if unknown. A marine
	/// warning is named by its water from this (<see cref="MarineWaters"/>).</param>
	public sealed record WarningTarget(string Id, string Phenom, int Tier, DateTimeOffset Sent, string Place,
		string GeometryJson, double West, double South, double East, double North, string Key = "", DateTimeOffset Ends = default,
		string Zone = "")
	{
		/// <summary>The state of the FIRST-listed county ("Cleveland, OK" -> "OK"); "" if CAP named none. Important: A
		/// warning crossing a state line counts ONCE, here, so the tiles' state lines add up to the tile's count.</summary>
		public string StateCode => Place.LastIndexOf(',') is var i && i >= 0 ? Place[(i + 1)..].Trim() : string.Empty;

		/// <summary>The tile's line name for this warning: a marine warning's water ("Atlantic", "Lake Michigan" - from its
		/// zone, or from IEM's "[AM]" place code), else <see cref="StateCode"/> spelled out, "Unknown" if none.</summary>
		public string StateName =>
			MarineWaters.NameOf(Zone) ?? MarineWaters.NameOf(StateCode)
			?? (StateCode.Length > 0 ? UsStates.NameOf(StateCode) : "Unknown");

		/// <summary><see cref="StateName"/> where room is short: "OK". A water has no short form, so it stays "Atlantic".</summary>
		public string StateShortName => StateCode.Length > 0 && StateName == UsStates.NameOf(StateCode) ? StateCode : StateName;
	}
}
