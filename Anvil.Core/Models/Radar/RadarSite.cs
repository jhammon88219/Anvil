using System;

namespace Anvil.Models
{
	/// <summary>
	/// The network a radar site belongs to. These are mutually exclusive, so the category is one enum
	/// rather than independent flags (a site can't be both research and TDWR) - the type makes the
	/// invalid combination unrepresentable.
	/// </summary>
	public enum RadarSiteClass
	{
		/// <summary>An operational WSR-88D in the NWS network; shown by default.</summary>
		Operational,
		/// <summary>A research/test radar (e.g. the ROC test bed KCRI); behind the "Show Research Radars" toggle.</summary>
		Research,
		/// <summary>An FAA Terminal Doppler Weather Radar (the <c>T***</c> network); behind the "Show TDWRs" toggle.</summary>
		Tdwr,
	}

	/// <summary>
	/// A radar site selectable in the picker. <see cref="Latitude"/> / <see cref="Longitude"/> are the
	/// antenna location, used both to frame the map and to project the decoded Level II gates in the
	/// WebView. <see cref="Class"/> is the network it belongs to; research/TDWR sites are hidden behind
	/// their own toggles but otherwise load and render through the exact same pipeline as an operational
	/// site (TDWR volumes are the same AR2V0008 Archive Level II family). Mirrors the immutable-record
	/// style of <see cref="MapRegion"/> / <see cref="MapStyle"/>.
	/// </summary>
	/// <param name="State">USPS state / territory code ("OK", "PR", "GU"), or the HOST country's ISO code
	/// for the overseas military sites ("JP", "KR", "PT"). Important: GENERATED - <c>tools/make_site_states.py</c>
	/// point-in-polygons each antenna against the basemap's own state layer and writes it into the bundled
	/// site files; regenerate, never hand-edit. Null only if a future site resolves to nothing, which
	/// simply leaves it out of the Atlas's state and region filters.</param>
	/// <param name="RetiredOn">The last UTC day this id has archive data, for a radar that was moved or renamed
	/// (KLIX -> KHDC, TPBI -> TDJT); null for a working site. A retired site is kept ONLY for PastCast: it is
	/// hidden live, and shown in replay while the window starts on or before this day - see
	/// <c>RadarViewModel.IsInEra</c>. Read from the site file's <c>"retired": "yyyy-MM-dd"</c>.</param>
	public record RadarSite(string Id, string Name, double Latitude, double Longitude,
		RadarSiteClass Class = RadarSiteClass.Operational, string? State = null, DateOnly? RetiredOn = null);
}
