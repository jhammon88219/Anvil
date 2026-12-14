using System;

namespace Anvil.ViewModels
{
	/// <summary>
	/// A NowCast loop's FIRST LOAD, from the site click to its newest frame on screen (canvas "Activity band site-load
	/// phases", 2026-12-14). The live poll (<see cref="LiveFrameStage"/>) only starts once the loop is up, so before this
	/// the band showed the old site's idle line for the whole wait.
	/// <list type="bullet">
	/// <item><c>Finding</c> - listing the site's recent volumes to learn which scan is newest.</item>
	/// <item><c>Downloading</c> - the newest frame's bytes are coming in (<c>Bytes</c> of <c>ExpectedBytes</c>; both 0 before
	/// the first body starts or when the server gave no size).</item>
	/// <item><c>Building</c> - the frame arrived and the page is decoding and drawing it. The page reports no fraction for
	/// this, so the band shows no movement here.</item>
	/// <item><c>Shown</c> - the page reported the newest frame ready (the same moment the first-frame timing records).</item>
	/// <item><c>NotFound</c> - the listing failed or found no scans. <c>Failed</c> - the newest frame did not download. The
	/// rest of the loop still loads behind either.</item>
	/// <item><c>Dropped</c> - the load will never finish: another site, None, PastCast, a reload, or no answer in
	/// <c>RadarViewModel.SiteLoadGiveUpMs</c>.</item>
	/// </list>
	/// </summary>
	public enum SiteLoadStage { Finding, Downloading, Building, Shown, NotFound, Failed, Dropped }

	/// <summary>One step of a site load (<see cref="RadarViewModel.SiteLoadActivity"/>). <c>ScanTime</c> = the newest frame's
	/// time (its volume's start before it arrives, its real time after); null while Finding. <c>Elapsed</c> = click to
	/// now, filled on Shown.</summary>
	public sealed record SiteLoadActivity(SiteLoadStage Stage, string SiteId, DateTimeOffset? ScanTime, long Bytes = 0,
		long ExpectedBytes = 0, TimeSpan Elapsed = default);
}
