using System;
using System.Collections.Generic;
using System.Linq;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Holds the latest evidence for every site and grades it with <see cref="RadarSiteStatus"/>'s rules. Two kinds
	/// of evidence arrive at different rates: the ARCHIVE pass (each site's newest archive volume, every 10 minutes,
	/// plus scan times the Atlas or a loaded loop saw) and the LIVE poll (the NWS last-received times, every 2
	/// minutes). Each is kept until replaced, so a site is re-graded from both whenever either lands.
	/// </summary>
	/// <remarks>
	/// Important: THE STALL GUARD. A live poll is not trusted when the request failed, when even its freshest site is
	/// older than <see cref="RadarSiteStatus.LiveFeedStalled"/> (the NWS feed itself stopped), or when
	/// <see cref="RadarSiteStatus.LiveFeedStallShare"/> of the sites that were live went stale in one poll (a partial
	/// stall: real outages come one site at a time). An untrusted poll changes nothing it knew and the archive alone
	/// grades. The comparison is always against the last TRUSTED poll, so a stall that persists keeps failing the
	/// check instead of becoming the new normal.
	/// Not thread-safe: RadarViewModel calls it on the UI thread only.
	/// </remarks>
	public sealed class RadarSiteStatusGrader
	{
		// Fresh is graded WHEN NOTED, never re-aged later. The archive is only re-read every 10 minutes, so re-aging its
		// stored time between passes would push a healthy clear-air site (newest ~25 min old) past 30 min before the
		// next pass could see its newer volume: a false Offline the old pass-time grading never had.
		private readonly record struct ArchiveEvidence(DateTimeOffset? NewestUtc, bool Fresh);

		private readonly Dictionary<string, ArchiveEvidence> _archive = new(StringComparer.OrdinalIgnoreCase);
		private readonly HashSet<string> _archiveSeenThisPass = new(StringComparer.OrdinalIgnoreCase);
		private bool _archiveKnown;

		private Dictionary<string, TimeSpan> _liveAge = new(StringComparer.OrdinalIgnoreCase);
		private readonly Dictionary<string, int> _staleStreak = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>Whether the last live poll passed the stall guard (false until one does).</summary>
		public bool IsLiveTrusted { get; private set; }

		/// <summary>Why the live feed is or isn't trusted, for the log.</summary>
		public string LiveNote { get; private set; } = "not polled yet";

		// -- ARCHIVE evidence ---------------------------------------------------------------------

		/// <summary>An archive pass is starting.</summary>
		public void BeginArchivePass() => _archiveSeenThisPass.Clear();

		/// <summary>One site's probe from the running pass, graded by the pass itself (<see cref="SiteCheckResult.IsLive"/>).
		/// A failed probe is live with no time: it errs toward available, as the pass always has.</summary>
		public void NoteArchiveProbe(SiteCheckResult result)
		{
			_archiveSeenThisPass.Add(result.SiteId);
			_archive[result.SiteId] = new ArchiveEvidence(result.NewestUtc, result.IsLive);
		}

		/// <summary>The pass finished. A site it never probed is in <paramref name="liveIds"/> only if its probe's
		/// report was posted too late to be noted (fresh, then), otherwise it had no archive folder at all (no data).</summary>
		public void EndArchivePass(IEnumerable<string> allIds, IReadOnlyCollection<string> liveIds)
		{
			var live = new HashSet<string>(liveIds, StringComparer.OrdinalIgnoreCase);
			foreach (var id in allIds)
			{
				if (!_archiveSeenThisPass.Contains(id))
				{
					_archive[id] = new ArchiveEvidence(null, live.Contains(id));
				}
			}
			_archiveKnown = true;
		}

		/// <summary>A scan time seen elsewhere (the Atlas's fetch, a loaded loop's newest frame): the newer time wins, and
		/// is graded now.</summary>
		public void NoteArchiveScan(string id, DateTimeOffset scanUtc, DateTimeOffset nowUtc)
		{
			_archive.TryGetValue(id, out var old);
			var newest = old.NewestUtc is { } n && n > scanUtc ? n : scanUtc;
			_archive[id] = new ArchiveEvidence(newest, RadarSiteStatus.IsFresh(newest, nowUtc));
		}

		// -- LIVE evidence ------------------------------------------------------------------------

		/// <summary>A live poll's answer (null = no answer). Returns whether it was trusted.</summary>
		public bool NoteLive(RadarNwsLatency? snapshot)
		{
			if (snapshot is null)
			{
				return Distrust("no answer");
			}

			var ages = new Dictionary<string, TimeSpan>(StringComparer.OrdinalIgnoreCase);
			foreach (var (id, received) in snapshot.LastReceivedUtc)
			{
				if (received is { } t)
				{
					var age = snapshot.ServerUtc - t;
					ages[id] = age < TimeSpan.Zero ? TimeSpan.Zero : age;
				}
			}
			if (ages.Count == 0)
			{
				return Distrust("no site reported a time");
			}

			var freshest = ages.Values.Min();
			if (freshest > RadarSiteStatus.LiveFeedStalled)
			{
				return Distrust($"feed stalled: freshest site {freshest.TotalMinutes:0.0} min old");
			}

			var wasLive = _liveAge.Where(p => p.Value < RadarSiteStatus.LiveOffline).Select(p => p.Key).ToList();
			if (wasLive.Count > 0)
			{
				var wentStale = wasLive.Count(id => ages.TryGetValue(id, out var a) && a >= RadarSiteStatus.LiveOffline);
				if (wentStale >= RadarSiteStatus.LiveFeedStallShare * wasLive.Count)
				{
					return Distrust($"{wentStale} of {wasLive.Count} live sites went stale in one poll");
				}
			}

			foreach (var (id, age) in ages)
			{
				_staleStreak[id] = age >= RadarSiteStatus.LiveOffline ? _staleStreak.GetValueOrDefault(id) + 1 : 0;
			}
			foreach (var gone in _staleStreak.Keys.Where(id => !ages.ContainsKey(id)).ToList())
			{
				_staleStreak.Remove(gone);
			}
			_liveAge = ages;
			IsLiveTrusted = true;
			LiveNote = $"trusted: {ages.Count} sites, freshest {freshest.TotalSeconds:0} s";
			return true;
		}

		/// <summary>The live request failed (the error's type name, for the log).</summary>
		public void NoteLiveFailed(string reason) => Distrust("request failed: " + reason);

		private bool Distrust(string reason)
		{
			IsLiveTrusted = false;
			LiveNote = "ignored: " + reason;
			return false;
		}

		// -- GRADE --------------------------------------------------------------------------------

		/// <summary>The site's state from whatever evidence there is. A site no archive pass has reached yet has no archive
		/// evidence (the live poll alone grades it); after a whole pass, a site it never found has no data.</summary>
		public SiteAvailability Grade(string id)
		{
			SiteAvailability? live = IsLiveTrusted && _liveAge.TryGetValue(id, out var age)
				? RadarSiteStatus.GradeLive(age, _staleStreak.GetValueOrDefault(id))
				: null;

			bool? archiveFresh = _archive.TryGetValue(id, out var e) ? e.Fresh
				: _archiveKnown ? false : null;

			return RadarSiteStatus.Combine(live, archiveFresh);
		}

		/// <summary>The site's live age at the last trusted poll, for the log.</summary>
		public TimeSpan? LiveAge(string id) => _liveAge.TryGetValue(id, out var a) ? a : null;

		/// <summary>The site's newest archive volume, for the log.</summary>
		public DateTimeOffset? ArchiveNewest(string id) => _archive.TryGetValue(id, out var e) ? e.NewestUtc : null;
	}
}
