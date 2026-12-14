using System;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// THE rules for "is this radar site up". Two pieces of evidence, two limits:
	/// - LIVE: the NWS radar-stations feed's last-received time (when the site's last Level II chunk reached the NWS).
	///   Under <see cref="LiveDelayed"/> old = Online, under <see cref="LiveOffline"/> = Delayed, older = Offline
	///   (on the second poll in a row). <see cref="RadarSiteStatusGrader"/> applies these.
	/// - ARCHIVE: the newest volume in the archive bucket we load from. Older than <see cref="Staleness"/> = Offline.
	/// A site is Offline if EITHER says so; the archive alone decides when the live feed is missing or not trusted.
	/// </summary>
	/// <remarks>
	/// Why the live limits are so much tighter (docs/bugs.md U16): the NWS receives each radar's data chunk by chunk,
	/// every few tens of seconds whatever the scan pattern, so a healthy site's time is under 3 minutes old (all 159
	/// WSR-88Ds, 2026-12-14) and a down site's keeps climbing. The response is cached for 2 minutes, which the
	/// 4-minute Online limit absorbs.
	/// Why the archive limit stays at 30 min: the archive lags real time by ~10 min. Stacked on a clear-air VCP's
	/// ~10-min volume cadence, a healthy quiet site's newest archive volume is routinely ~20-25 min old, so a tighter
	/// limit false-flags clear-air sites as down (the KMQT/KIWA/KSGF/KINX false positives). It stays as the second
	/// check because the dot means "data reaches the bucket we load from", and that feed can stall on its own.
	/// Important: Never grade a site on the NWS RDA labels ("RDA - On-line", "Maintenance Action Mandatory"): on
	/// 2026-12-14 KOHX read On-line after 45 h with no data, and 49 healthy sites read Maintenance Action.
	/// </remarks>
	public static class RadarSiteStatus
	{
		/// <summary>The ARCHIVE limit: a newest archive volume older than this = Offline.</summary>
		public static readonly TimeSpan Staleness = TimeSpan.FromMinutes(30);

		/// <summary>The LIVE limit where Online ends and Delayed (orange) begins.</summary>
		public static readonly TimeSpan LiveDelayed = TimeSpan.FromMinutes(4);

		/// <summary>The LIVE limit where Delayed ends and Offline begins (on the second poll in a row).</summary>
		public static readonly TimeSpan LiveOffline = TimeSpan.FromMinutes(8);

		/// <summary>The live feed is not trusted when even its FRESHEST site is older than this (the feed itself stalled).</summary>
		public static readonly TimeSpan LiveFeedStalled = TimeSpan.FromMinutes(5);

		/// <summary>The live feed is not trusted when this share of its live sites went stale in one poll (a partial stall
		/// looks like a mass outage, which real outages never are).</summary>
		public const double LiveFeedStallShare = 0.25;

		/// <summary>How often the live feed is polled: the response is cached for 2 minutes, so faster gains nothing.</summary>
		public static readonly TimeSpan LivePollInterval = TimeSpan.FromMinutes(2);

		/// <summary>The ARCHIVE rule: is this newest archive volume recent enough.</summary>
		public static bool IsFresh(DateTimeOffset newestScanUtc, DateTimeOffset nowUtc) =>
			nowUtc - newestScanUtc <= Staleness;

		/// <summary>The LIVE rule for one site. <paramref name="staleStreak"/> = polls in a row (this one included) that
		/// found it at or past <see cref="LiveOffline"/>; one stale poll alone stays Delayed.</summary>
		public static SiteAvailability GradeLive(TimeSpan age, int staleStreak) =>
			age < LiveDelayed ? SiteAvailability.Online
			: age < LiveOffline || staleStreak < 2 ? SiteAvailability.Delayed
			: SiteAvailability.Offline;

		/// <summary>Both rules together. Null = no evidence of that kind. Offline if either says so.</summary>
		public static SiteAvailability Combine(SiteAvailability? live, bool? archiveFresh)
		{
			if (live is null && archiveFresh is null) return SiteAvailability.Unknown;
			if (live == SiteAvailability.Offline || archiveFresh == false) return SiteAvailability.Offline;
			return live == SiteAvailability.Delayed ? SiteAvailability.Delayed : SiteAvailability.Online;
		}
	}
}
