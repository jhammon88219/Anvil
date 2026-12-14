using System;
using System.Collections.Generic;

namespace Anvil.Models
{
	/// <summary>
	/// One radar's SELF-REPORTED state from the NWS radar-stations feed (<c>api.weather.gov/radar/stations</c>):
	/// what the RDA says about itself, raw strings as NWS sends them (<c>null</c> = not reported - TDWRs send
	/// no generator state). Worded for display by <c>RadarNwsStatusViewModel</c>, never here.
	/// </summary>
	/// <remarks>
	/// Important: THE LABELS ARE NOT AN AVAILABILITY SIGNAL. Status / Operability / AlarmSummary answer "is the radar
	/// reporting a problem", a different question from the status dot: ~30% of healthy, streaming sites say
	/// "Maintenance Action Mandatory/Required" on any given day, and a dead site keeps its last "RDA - On-line"
	/// (KOHX, 45 h, 2026-12-14). Never feed the labels into <c>RadarSiteRow.Availability</c>.
	/// <see cref="LevelTwoLastReceivedUtc"/> IS one (since 2026-12-14, docs/bugs.md U16): it is data arriving, not a
	/// self-report. The site-status loop reads it through <c>IRadarNwsStatusService.GetLatencyAsync</c>.
	/// </remarks>
	public sealed record RadarNwsStation(
		string Id,
		string? Status,          // "Operate" / "Start-Up"
		string? Operability,     // "RDA - On-line" / "RDA - Maintenance Action Required|Mandatory" / "RDA - Inoperable"
		string? AlarmSummary,    // "No Alarms" or subsystems joined by '|': "Tower/Utilities|Transmitter"
		string? GeneratorState,  // tokens joined by '|': "Utility PWR Available", "Generator On", "Switched to Auxiliary Power"
		DateTimeOffset? LevelTwoLastReceivedUtc);

	/// <summary>
	/// The live-feed evidence for site status: each station's last-received time (null = the NWS lists the site
	/// but reports no time), and the server's own clock from the response's Date header, so ages never depend on
	/// the PC's clock.
	/// </summary>
	public sealed record RadarNwsLatency(
		IReadOnlyDictionary<string, DateTimeOffset?> LastReceivedUtc,
		DateTimeOffset ServerUtc);

	/// <summary>
	/// One Free Text Message (FTM) - the written outage notice a WFO issues for its radar ("...WILL BE DOWN FOR
	/// MAINTENANCE FROM 1330Z..."). <see cref="Code"/> is the 3-letter id from the <c>FTMxxx</c> line, which does
	/// NOT say which network: <c>FTMCVG</c> may be KCVG or TCVG - see <c>RadarNwsStatusService.ResolveSiteId</c>.
	/// </summary>
	public sealed record RadarNwsMessage(
		string Code,
		string Office,           // issuing office, e.g. "KRAH" (from the WMO header)
		DateTimeOffset IssuedUtc, // from the WMO header's ddhhmm, NOT the free-form "Message Date:" line
		string Text);
}
