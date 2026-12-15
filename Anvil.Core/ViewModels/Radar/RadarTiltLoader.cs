using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;

namespace Anvil.ViewModels
{
	/// <summary>What <see cref="RadarTiltLoader"/> needs to know about the loop, read fresh each time.</summary>
	/// <param name="Keys">The loop's frame keys (held frames included, the live frame not).</param>
	/// <param name="Times">Each frame's scan time, where known.</param>
	/// <param name="IsLoaded">The loop has finished loading: only then may anything but the shown frame be fetched.</param>
	/// <param name="IsBaseShown">A visible pane is on the base tilt: while the loop loads, it has everything.</param>
	/// <param name="LoopToken">Cancelled when the user leaves this loop.</param>
	public sealed record RadarTiltLoop(RadarSite? Site, IReadOnlyList<string> Keys, IReadOnlyList<DateTimeOffset?> Times,
		int FrameCount, int ShownIndex, bool IsLoaded, bool IsBaseShown, bool IsLive, TimeSpan? VolumePeriod, CancellationToken LoopToken);

	/// <summary>
	/// The HIGHER TILTS the panes show, beside the loop. The loop engine always holds the base tilt; for each other tilt a
	/// visible pane is on, this gets every frame's cut and publishes the files by frame index
	/// (<see cref="IMapService.SetRadarTiltFramesAsync"/>). No pane on a higher tilt = this does nothing at all.
	/// </summary>
	/// <remarks>
	/// <code>
	///   shown frame      first (its whole volume is one download, then a cut of about 60 ms); while the loop is still
	///                    loading, only when no pane shows the base tilt
	///   other frames     once the loop has loaded, from the shown frame on in play order, FetchesAtOnce at a time
	///   live cut         when the live volume should have finished that tilt (LivePollPlanner), under the loop gate
	///   whole volumes    Warm: the loop's volumes downloaded behind it, so a tilt picked later is only a cut
	/// </code>
	/// One fetch per VOLUME at a time, whatever the tilt: a volume holds every tilt, so a second tilt waits for the
	/// download already running and then cuts the file on disk.
	/// Important: runs on the UI thread (the service does its work on its own threads), so it needs no locks.
	/// </remarks>
	public sealed class RadarTiltLoader
	{
		private const int FetchesAtOnce = 4;
		private const int WarmsAtOnce = 3;
		private const int LiveCutsKept = 12;
		private const int LiveTriesPerVolume = 4;
		private static readonly TimeSpan IdleCheck = TimeSpan.FromSeconds(15);
		// On top of the planner's upload slack. Asked for a cut that is not up yet, the live feed downloads the whole volume
		// before it, and the loop's own live check would wait behind that.
		private static readonly TimeSpan LiveMargin = TimeSpan.FromSeconds(4);

		private readonly ILevel2RadarService _service;
		private readonly SemaphoreSlim _loopGate;
		private readonly Func<RadarTiltLoop> _loop;
		private readonly Action<float, IReadOnlyList<string?>> _publish;
		private readonly Action<float> _absent;
		private readonly Func<DateTimeOffset> _now;

		private readonly Dictionary<float, TiltSet> _sets = new();
		// Kept when a pane leaves a tilt, so going back to it has its newest picture at once.
		private readonly Dictionary<float, List<RadarLiveCut>> _live = new();
		private readonly HashSet<string> _fetching = new(StringComparer.Ordinal); // volumes being downloaded or cut now
		private readonly HashSet<string> _warmed = new(StringComparer.Ordinal);
		private readonly List<string> _toWarm = new();
		private int _warming;
		private string? _siteId;
		private CancellationTokenSource _site = new();
		private CancellationToken _loopToken;
		private readonly SemaphoreSlim _wake = new(0, 1);
		private bool _liveRunning;

		private sealed class TiltSet
		{
			// Per archive volume: its cut's file, or "" when it has none.
			public readonly Dictionary<string, string> Cuts = new(StringComparer.Ordinal);
			public readonly Dictionary<string, int> Failures = new(StringComparer.Ordinal);
			public bool HasShown;
			public DateTimeOffset LiveVolume;
			public int LiveTries;
			public DateTimeOffset NextLiveTry;
		}

		/// <param name="publish">A tilt's files by frame index: null = not here yet, "" = that volume has no such cut. An
		/// empty list = no pane shows the tilt any more.</param>
		/// <param name="absent">The shown frame's volume has no such cut: its panes should go back to the base tilt.</param>
		public RadarTiltLoader(ILevel2RadarService service, SemaphoreSlim loopGate, Func<RadarTiltLoop> loop,
			Action<float, IReadOnlyList<string?>> publish, Action<float> absent, Func<DateTimeOffset>? now = null)
		{
			_service = service;
			_loopGate = loopGate;
			_loop = loop;
			_publish = publish;
			_absent = absent;
			_now = now ?? (() => DateTimeOffset.UtcNow);
		}

		/// <summary>The higher tilts the visible panes show now.</summary>
		public void SetTilts(IReadOnlyCollection<float> angles)
		{
			foreach (var gone in _sets.Keys.Where(a => !angles.Contains(a)).ToList())
			{
				_sets.Remove(gone);
				_publish(gone, Array.Empty<string?>());
			}
			foreach (var angle in angles) _sets.TryAdd(angle, new TiltSet());
			Sync();
		}

		/// <summary>Downloads these volumes whole, behind everything else, so a tilt picked later needs no network.</summary>
		public void Warm(IReadOnlyList<string> keys)
		{
			_toWarm.Clear();
			_toWarm.AddRange(keys.Select(RadarFrameKey.VolumeKey).Distinct(StringComparer.Ordinal)
				.Where(k => !k.EndsWith(".gz", StringComparison.Ordinal) && !_warmed.Contains(k)).Reverse()); // newest first
			Sync();
		}

		/// <summary>The loop changed (frames, shown frame, loaded, site): line the tilts up with it and fetch what is missing.</summary>
		public void Sync()
		{
			var loop = _loop();
			if (loop.Site?.Id != _siteId) LeaveSite(loop.Site?.Id);
			if (loop.LoopToken != _loopToken)
			{
				// A fresh loop on the same site (Reset, a new window): what could not be had before is asked for again.
				_loopToken = loop.LoopToken;
				foreach (var set in _sets.Values)
				{
					foreach (var key in set.Cuts.Where(c => c.Value.Length == 0).Select(c => c.Key).ToList()) set.Cuts.Remove(key);
					set.Failures.Clear();
				}
			}
			if (!loop.IsLive) _toWarm.Clear(); // a replay can be long: its volumes come down only for a tilt that is shown
			if (_sets.Count == 0 && _toWarm.Count == 0) return;
			foreach (var (angle, set) in _sets.ToList()) Publish(angle, set, loop);
			Pump();
			if (_sets.Count > 0 && loop.IsLive && loop.Site is not null)
			{
				if (!_liveRunning) _ = RunLiveAsync(_site.Token);
				else if (_wake.CurrentCount == 0) _wake.Release();
			}
		}

		private void LeaveSite(string? next)
		{
			_site.Cancel();
			_site = new CancellationTokenSource();
			_siteId = next;
			_liveRunning = false;
			_live.Clear();
			_fetching.Clear();
			_warmed.Clear();
			_toWarm.Clear();
			_warming = 0;
			foreach (var angle in _sets.Keys.ToList()) _sets[angle] = new TiltSet();
		}

		private RadarTiltSlot[] SlotsOf(float angle, RadarTiltLoop loop) => RadarTiltSlots.For(loop.Keys, loop.Times,
			loop.FrameCount, _live.TryGetValue(angle, out var live) ? live : Array.Empty<RadarLiveCut>());

		private static string? UrlOf(TiltSet set, RadarTiltSlot slot) =>
			slot.VolumeKey is { } key && set.Cuts.TryGetValue(key, out var url) && url.Length > 0 ? url
			: slot.LiveUrl ?? (slot.VolumeKey is { } k && set.Cuts.ContainsKey(k) ? string.Empty : null);

		private void Publish(float angle, TiltSet set, RadarTiltLoop loop)
		{
			var urls = SlotsOf(angle, loop).Select(slot => UrlOf(set, slot)).ToArray();
			if (loop.ShownIndex >= 0 && loop.ShownIndex < urls.Length && !string.IsNullOrEmpty(urls[loop.ShownIndex])) set.HasShown = true;
			_publish(angle, urls);
		}

		// Starts what may start now: the shown frame's cut (one over the limit, so a pick never waits behind the fill), the
		// other frames' once the loop has loaded, then the whole-volume downloads.
		private void Pump()
		{
			var loop = _loop();
			if (loop.Site is not { } site) return;
			while (NextCut(loop) is { } next)
			{
				if (_fetching.Count - _warming >= FetchesAtOnce + (next.IsShown ? 1 : 0)) break;
				_ = CutAsync(site, next.Angle, next.Set, next.Key, next.IsShown, _site.Token);
			}
			while (loop.IsLoaded && _warming < WarmsAtOnce && _fetching.Count < FetchesAtOnce)
			{
				var key = _toWarm.FirstOrDefault(k => !_fetching.Contains(k));
				if (key is null) break;
				_toWarm.Remove(key);
				_ = WarmAsync(site, key, _site.Token);
			}
		}

		private (float Angle, TiltSet Set, string Key, bool IsShown)? NextCut(RadarTiltLoop loop)
		{
			(float, TiltSet, string, bool)? best = null;
			var bestPlace = int.MaxValue;
			foreach (var (angle, set) in _sets)
			{
				var slots = SlotsOf(angle, loop);
				for (var i = 0; i < slots.Length; i++)
				{
					var place = i >= loop.ShownIndex ? i - loop.ShownIndex : i - loop.ShownIndex + slots.Length; // play order
					if (place >= bestPlace || !loop.IsLoaded && (place > 0 || loop.IsBaseShown)) continue;
					if (slots[i].VolumeKey is not { } key || slots[i].LiveUrl is not null || set.Cuts.ContainsKey(key) || _fetching.Contains(key)) continue;
					best = (angle, set, key, place == 0);
					bestPlace = place;
				}
			}
			return best;
		}

		private async Task CutAsync(RadarSite site, float angle, TiltSet set, string key, bool isShown, CancellationToken ct)
		{
			_fetching.Add(key);
			var clock = Stopwatch.StartNew();
			RadarVolume? volume = null;
			try
			{
				volume = await OffUiThread(() => _service.EnsureCachedAsync(site, key, angle, prioritized: isShown, cancellationToken: ct));
			}
			catch (OperationCanceledException) { return; } // the site was left, and its lists with it
			catch (Exception ex) { RadarDiagnostics.Log("tilt", "cut.fail", ("key", key), ("tilt", angle), ("error", ex.Message)); }
			if (ct.IsCancellationRequested) return;
			_fetching.Remove(key);
			RadarDiagnostics.Log("tilt", "cut", ("key", key), ("tilt", Math.Round(angle, 2)), ("shown", isShown), ("found", volume is not null),
				("ms", clock.ElapsedMilliseconds), ("bytes", volume?.NetworkBytes ?? 0));
			if (volume is not null)
			{
				set.Cuts[key] = volume.LocalUrl;
			}
			else if ((set.Failures[key] = set.Failures.GetValueOrDefault(key) + 1) >= 2)
			{
				// Twice nothing: the radar stopped below this tilt (AVSET), or the volume can't be had. Say so if it is what
				// the pane would open on; a gap further back in the loop is just an empty frame.
				set.Cuts[key] = string.Empty;
				if (!set.HasShown && _sets.GetValueOrDefault(angle) == set && IsShownVolume(angle, key))
				{
					_absent(angle);
					return;
				}
			}
			Sync();
		}

		private bool IsShownVolume(float angle, string key)
		{
			var loop = _loop();
			var slots = SlotsOf(angle, loop);
			return loop.ShownIndex >= 0 && loop.ShownIndex < slots.Length && slots[loop.ShownIndex] is { LiveUrl: null } slot && slot.VolumeKey == key;
		}

		private async Task WarmAsync(RadarSite site, string key, CancellationToken ct)
		{
			_fetching.Add(key);
			_warming++;
			try
			{
				await OffUiThread(async () =>
				{
					await _service.PrefetchRawVolumesAsync(site, new[] { key }, ct);
					return true;
				});
			}
			catch (OperationCanceledException) { return; }
			catch (Exception ex) { RadarDiagnostics.Log("vm", "tilt.prefetch.fail", ("error", ex.Message)); } // a tilt pick downloads it instead
			if (ct.IsCancellationRequested) return;
			_fetching.Remove(key);
			_warming--;
			_warmed.Add(key);
			Pump();
		}

		// A whole volume is 10 to 30 MB: reading it in must not come back to the UI thread for every block.
		private static Task<T> OffUiThread<T>(Func<Task<T>> work) => SynchronizationContext.Current is null ? work() : Task.Run(work);

		// -- The live cuts ---------------------------------------------------------------------------------------------

		private async Task RunLiveAsync(CancellationToken ct)
		{
			_liveRunning = true;
			try
			{
				while (_sets.Count > 0)
				{
					var loop = _loop();
					if (!loop.IsLive || loop.Site is not { } site) break;
					var wait = IdleCheck;
					if (loop.IsLoaded)
					{
						foreach (var (angle, set) in _sets.ToList())
						{
							if (LiveDue(angle, set, loop) is not { } due) continue;
							if (due <= _now())
							{
								await PollLiveAsync(site, angle, set, loop.LoopToken, ct);
								wait = TimeSpan.Zero; // plan again from what came back
							}
							else if (due - _now() < wait) wait = due - _now();
						}
					}
					if (wait > TimeSpan.Zero) await _wake.WaitAsync(wait, ct);
				}
			}
			catch (OperationCanceledException) { return; } // LeaveSite already reset the flag
			catch (Exception ex) { RadarDiagnostics.Log("tilt", "live.fail", ("error", ex.Message)); }
			if (!ct.IsCancellationRequested) _liveRunning = false;
		}

		/// <summary>When this tilt should be asked of the live feed next; null = nothing to ask for until the schedule moves on.</summary>
		private DateTimeOffset? LiveDue(float angle, TiltSet set, RadarTiltLoop loop)
		{
			if (_service.LiveSchedule is not { } schedule || schedule.SiteId != loop.Site?.Id) return null;
			var frames = LivePollPlanner.FrameEnds(schedule.Plan, angle);
			if (frames.Count == 0) return null;
			if (set.LiveVolume != schedule.VolumeStart)
			{
				set.LiveVolume = schedule.VolumeStart;
				set.LiveTries = 0;
				set.NextLiveTry = default;
			}
			if (set.LiveTries >= LiveTriesPerVolume) return null;
			DateTimeOffset? due;
			if (_live.TryGetValue(angle, out var live) && live.Count > 0)
			{
				var period = loop.VolumePeriod
					?? (schedule.PreviousVolumeStart is { } previous ? LivePollPlanner.Period(previous, schedule.VolumeStart) : null);
				due = LivePollPlanner.ExpectedNext(schedule, angle, period, live[^1].ScanTime) + LiveMargin;
			}
			else
			{
				// Until this volume has the cut, the newest archive volume's is shown.
				due = schedule.VolumeStart.AddSeconds(frames[0].EndSeconds + LivePollPlanner.UploadSlack) + LiveMargin;
			}
			return due is { } at && at < set.NextLiveTry ? set.NextLiveTry : due;
		}

		private async Task PollLiveAsync(RadarSite site, float angle, TiltSet set, CancellationToken loopToken, CancellationToken ct)
		{
			using var both = CancellationTokenSource.CreateLinkedTokenSource(loopToken, ct);
			var clock = Stopwatch.StartNew();
			RadarVolume? volume;
			long waitedMs;
			try
			{
				await _loopGate.WaitAsync(both.Token); // the service's live chunks are one shared store
				waitedMs = clock.ElapsedMilliseconds;
				try { volume = await _service.GetLiveFrameAsync(site, angle, both.Token); }
				finally { _loopGate.Release(); }
			}
			catch (OperationCanceledException) when (!ct.IsCancellationRequested)
			{
				set.NextLiveTry = _now().AddSeconds(1); // the loop is being reloaded on the same site
				return;
			}
			if (ct.IsCancellationRequested) return;
			if (!_live.TryGetValue(angle, out var live)) _live[angle] = live = new List<RadarLiveCut>();
			var isNew = volume is not null && (live.Count == 0 || volume.VolumeTime > live[^1].ScanTime);
			RadarDiagnostics.Log("tilt", "live", ("site", site.Id), ("tilt", Math.Round(angle, 2)), ("new", isNew),
				("scanZ", volume?.VolumeTime.ToUniversalTime().ToString("HH:mm:ss")), ("waitedMs", waitedMs), ("ms", clock.ElapsedMilliseconds));
			if (!isNew)
			{
				set.LiveTries++;
				set.NextLiveTry = _now().AddSeconds(LivePollPlanner.RetrySeconds * set.LiveTries);
				return;
			}
			set.LiveTries = 0;
			set.NextLiveTry = default;
			var schedule = _service.LiveSchedule;
			var start = schedule is null || volume!.VolumeTime >= schedule.VolumeStart - RadarTiltSlots.SameVolumeSlack
				? schedule?.VolumeStart ?? volume!.VolumeTime
				: schedule.PreviousVolumeStart ?? volume.VolumeTime;
			live.Add(new RadarLiveCut(start, volume!.VolumeTime, volume.LocalUrl));
			if (live.Count > LiveCutsKept) live.RemoveAt(0);
			Sync();
		}
	}
}
