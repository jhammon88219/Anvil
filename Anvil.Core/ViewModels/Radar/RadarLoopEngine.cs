using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;

namespace Anvil.ViewModels
{
	public sealed partial class RadarViewModel
	{
		// The radar loop ENGINE, extracted from the VM into its own collaborator class: site load, the
		// live-frame poll, playback, the ~5-min archive refresh, the incremental reload, and past-event
		// replay. It owns the loop lifecycle; the VM owns the bindable frame-state + presentation. Nested
		// so it can reach the VM's private frame-state fields through `_vm` without widening them - an
		// explicit seam (every VM touch is a `_vm.` call), not yet a fully decoupled service.
		private sealed class RadarLoopEngine
		{
			private readonly RadarViewModel _vm;
			internal RadarLoopEngine(RadarViewModel vm) => _vm = vm;

		// Appends one free-form radar diagnostic note. High-value events (session start, frame
		// timings, live polls, frame sources) use the typed RadarDiagnostics methods directly so
		// they also feed the rolling report; this is for the incidental lines.
		private static void Diag(string message) => Services.RadarDiagnostics.Log("vm", "note", ("msg", message));

		// Maps a loaded volume to its on-disk .V06 (the radarlevel2 host serves CacheDirectory),
		// so a suspect frame's source can be quarantined.
		private string FrameCacheFile(Models.RadarVolume v) =>
			System.IO.Path.Combine(_vm._radarService.CacheDirectory, v.LocalUrl.Substring(v.LocalUrl.LastIndexOf('/') + 1));

		// Loads a fresh loop for the site (or clears for "None"): recenters immediately, shows
		// the newest frame first, then backfills older frames; also starts the playback and
		// auto-refresh loops tied to this selection. Cancels the previous selection's work.
		internal async Task StartRadarLoopAsync(RadarSite? site)
		{
			Services.RadarDiagnostics.BeginSession(site?.Id);
			_vm.LoopGate.Dismiss(); // the holding gate is PastCast-only; any held replay load is being replaced
			_vm._loopCts?.Cancel();
			_vm._loopCts = null;
			_vm.IsPlaying = false;      // a freshly (re)loaded loop is stopped
			_vm.IsLoopReady = false;

			// Highlight the selected site marker (null clears it).
			if (_vm._isMapReady)
			{
				await _vm._mapService.SetSelectedRadarSiteAsync(site?.Id);
			}

			if (site is null)
			{
				ResetFrameState();
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
				_vm.RaiseRadarReadout();
				_vm.IsInspecting = false; // no loop to inspect - drop the crosshair + marker
				if (_vm._isMapReady)
				{
					await _vm._mapService.ClearRadarAsync();
				}
				return;
			}

			Services.FirstPaintTrace.LoadBegan(site.Id, past: false); // log only
			// Start the load timer for this click (frozen once the initial load fully renders).
			_vm._loopClickAt = DateTimeOffset.UtcNow;
			_vm._firstFrameElapsed = null;
			_vm._allFramesElapsed = null;
			_vm._initialLoadDone = false;
			_vm._loadInProgress = true;
			// Until THIS loop has actually begun (BeginRadarLoopAsync below, which bumps the JS
			// loop token), any frame-ready is a leftover from the previous selection still draining
			// through the worker - the JS token only drops stale frames AFTER the bump, so the gap
			// during the keys fetch leaks them. Ignore them so they don't pollute first-frame timing
			// or the ready count of the new session.
			_vm._loopRenderBegun = false;
			_vm._liveModeText = null; // forget the previous site's mode; the new site's poll re-sets it
			_vm.ForgetLiveSchedule(); // regime-aware polling learns each site's volume period afresh

			// Note: no flyTo - load the radar at the user's current view; they pan/zoom freely.
			var cts = new CancellationTokenSource();
			_vm._loopCts = cts;
			_vm.BeginSiteLoad(site.Id, cts.Token); // the activity band follows this load to its first frame

			await LoadLoopAsync(site, cts.Token);

			// The frame set (incl. any live frame) is now final; record "all frames" timing once
			// every frame has reported ready (or as they finish, via OnRadarFrameReady).
			_vm._loadInProgress = false;
			MaybeRecordAllFramesLoaded();

			_ = RunPlaybackAsync(cts.Token);
			_ = RunRefreshAsync(site, cts.Token);
			_ = RunLiveFrameRefreshAsync(site, cts.Token);
			_ = RunDebugTickAsync(cts.Token);
		}

		// Zeroes all per-loop frame + live-poll state. Shared by the clear path (StartRadarLoopAsync)
		// and the Past Event Viewer's site-change clear (SelectPastSiteAsync). Callers raise the
		// relevant PropertyChanged / RaiseRadarReadout afterwards.
		private void ResetFrameState()
		{
			_vm._frameCount = 0;
			_vm._archiveCount = 0;
			_vm._hasLiveFrame = false;
			_vm._liveFrame = null;
			_vm._pendingLiveAppend = null;
			_vm._pendingLiveUpdate = null;
			_vm.AnnounceLiveDropped(); // a poll or new frame the slot is announcing will never finish
			_vm._liveModeText = null;
			_vm._frameTimes = Array.Empty<DateTimeOffset?>();
			_vm._frameModes = Array.Empty<string?>();
			_vm.Segments.Clear();
			_vm._loadedNewestKey = null;
			_vm._loadedKeys = Array.Empty<string>();
			_vm._lastLivePollAt = null;
			_vm._lastLivePollResult = null;
			_vm._nextLivePollAt = null;
			_vm._livePollCycleStart = null;
			_vm._lastLiveError = null;
			_vm._loopClickAt = null;
			_vm._firstFrameElapsed = null;
			_vm._allFramesElapsed = null;
		}

		/// <summary>
		/// Hard reset of the current loop: cancels the in-flight load/playback/refresh, dumps every
		/// frame, and reloads from scratch (re-list keys, re-decode, re-render - recovers a glitched
		/// loop without waiting for the ~5-min auto-refresh). No-op when no site is selected. Reuses
		/// the on-disk volume cache, so it's fast; it re-renders rather than re-downloading bytes.
		/// </summary>
		public void ResetRadarLoop()
		{
			if (_vm._selectedRadarOption?.Site is not { } site)
			{
				return;
			}

			Diag("manual loop reset");
			_ = StartRadarLoopAsync(site);
		}

		// Speculatively downloads the loop's volumes IN FULL in the background so that switching tilts
		// later costs no network - the tilt analogue of velocity prefetch, armed at the same moment (the
		// base loop has finished rendering, so nothing the user is watching competes with it).
		//
		// It prefetches whole VOLUMES rather than tilts because one download already contains every tilt;
		// fetching per tilt would re-pull the same bytes ~9 times over. The bargain is the same one
		// velocity prefetch makes - real cost paid speculatively - except the currency is bandwidth
		// (~10-30 MB per frame beyond the ~5 MB prefix the base tilt needed), not CPU. That's why it's
		// LIVE-LOOPS ONLY: a past-event replay can be far longer than the ~10-frame live loop, so the
		// same policy there could pull a gigabyte for a window the user may never re-cut. Replay still
		// supports every tilt - it just downloads on demand, and since a full download is retained as raw,
		// only the FIRST tilt switch on a replay frame pays.
		internal void StartTiltPrefetch()
		{
			if (_vm.IsPastEventMode || _vm._selectedRadarOption?.Site is null || _vm._loadedKeys.Length == 0)
			{
				return;
			}

			// The tilt loader downloads them, so a volume a pane's tilt is waiting for is never downloaded twice at once.
			_vm._tilts.Warm(_vm._loadedKeys.Where(k => !RadarFrameKey.IsHeld(k)).ToArray()); // a held frame names no S3 object
		}

		// Applies a newly-selected elevation to the loop (see the Tilt region in RadarViewModel.cs). A tilt
		// switch can't be served from the WebView's decoded frames the way a PRODUCT switch is: each cached
		// .V06 holds exactly one tilt, so the new elevation is genuinely different bytes and has to come
		// through the fetch path. That's cheap once PrefetchRawVolumesAsync has the raw volumes on disk -
		// each frame is then a local extract with no download - and _selectedTiltAngle is already set, so
		// the fetch path just picks it up. A LOADED loop is re-cut in place (RetileLoopAsync) rather than
		// reloaded; only a loop that isn't up yet takes the full load path.
		internal void ReloadForTiltChange()
		{
			var site = _vm._selectedRadarOption?.Site;

			// A loop is already up: RE-CUT IT IN PLACE (Rule 7 - never tear down a working loop). Same site,
			// same volumes, same frame times and count; only the elevation bytes differ, so there is nothing
			// to re-list and no reason to blank the map. RetileLoopAsync re-decodes each slot behind the image
			// that's already on screen. Both modes: a replay tilt switch used to re-run the whole Load.
			if (site is not null && _vm._frameCount > 0 && _vm._loadedKeys.Length > 0)
			{
				_retileGen++; // supersede any retile still running (a fast double tilt switch)
				_ = RetileOrReloadAsync(site, _retileGen);
				return;
			}

			// Nothing loaded yet. In replay the selection just applies to the next Load; live has nothing to
			// re-cut either (no site = the selection is remembered and applies to the next site picked).
			if (_vm.IsPastEventMode || site is null)
			{
				return;
			}

			Diag($"tilt -> {(_vm._selectedTiltAngle is { } a ? a.ToString("0.0") + "°" : "base")}");
			_ = StartRadarLoopAsync(site);
		}

		// Important: RESCANS CHANGE THE FRAME LIST, so they can't be re-cut in place: SAILS / MRLE rescans exist only at the BASE
		// tilt, so leaving it drops every rescan frame (a higher tilt has one cut per volume) and returning to it adds them
		// back. Either way the loop RELOADS (PastCast: the same window; NowCast: the site) - a re-cut would paint one
		// volume's higher cut under each of its rescan times. A loop with no rescans on either side re-cuts as before.
		// Important: HELD live frames (TryHoldLiveSlot) name no archive object yet, so they can't be re-cut either - the loop reloads.
		private async Task RetileOrReloadAsync(RadarSite site, int gen)
		{
			var hasHeld = _vm._loadedKeys.Any(RadarFrameKey.IsHeld);
			var hasRescans = _vm._loadedKeys.Any(k => RadarFrameKey.Pass(k) > 1);
			var gainsRescans = false;
			if (!hasHeld && !hasRescans && _vm._selectedTiltAngle is null)
			{
				var volumes = _vm._loadedKeys.Take(Math.Min(_vm._archiveCount, _vm._loadedKeys.Length)).ToList();
				try
				{
					var passes = await _vm._radarService.GetBasePassCountsAsync(site, volumes, _vm._loopCts?.Token ?? CancellationToken.None);
					gainsRescans = passes?.Values.Any(n => n > 1) == true;
				}
				catch (OperationCanceledException)
				{
					return;
				}
			}
			if (gen != _retileGen || !ReferenceEquals(_vm._selectedRadarOption?.Site, site))
			{
				return; // a newer tilt switch, or another site, took over
			}
			if (!hasHeld && !hasRescans && !gainsRescans)
			{
				await RetileLoopAsync(site, gen);
				return;
			}

			Diag($"tilt -> {(_vm._selectedTiltAngle is { } a ? a.ToString("0.0") + "°" : "base")} (reload: " +
				$"{(hasHeld ? "held live frames" : $"rescans {(hasRescans ? "leave" : "join")} the loop")})");
			if (_vm.IsPastEventMode)
			{
				await LoadSelectedPastEventAsync();
			}
			else
			{
				await StartRadarLoopAsync(site);
			}
		}

		// Bumped on every tilt change so a retile that's been superseded by a newer one bails instead of
		// finishing against a tilt the user has already moved off. (The gate serializes them, so the second
		// retile would otherwise sit behind the first one's whole backfill.)
		private int _retileGen;

		// Re-cuts the loaded loop at the newly-selected elevation, IN PLACE. Serialized under _loopGate
		// against the periodic refresh + live poll, which mutate the same frame state.
		private async Task RetileLoopAsync(RadarSite site, int gen)
		{
			var ct = _vm._loopCts?.Token ?? CancellationToken.None;
			try
			{
				await _vm._loopGate.WaitAsync(ct);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			try
			{
				await RetileLoopCoreAsync(site, gen, ct);
			}
			catch (OperationCanceledException)
			{
				// Site changed / app closing.
			}
			finally
			{
				_vm._loopGate.Release();
			}
		}

		// The actual re-cut (run under _loopGate). Every frame has to come back through the fetch path - each
		// cached .V06 holds exactly ONE tilt, so a different elevation is genuinely different bytes and can't
		// be served from the WebView's decoded frames the way a PRODUCT switch is. What this avoids is the
		// TEARDOWN: the JS keeps the frames it has (marked stale - they still render, so the map never blanks)
		// while each slot is re-decoded underneath, and the host keeps the keys, frame times, count and
		// playhead it already has. It's cheap on the network once PrefetchRawVolumesAsync has the raw volumes
		// on disk (each frame is then a local extract), and free of a bucket listing either way.
		private async Task RetileLoopCoreAsync(RadarSite site, int gen, CancellationToken ct)
		{
			var keys = _vm._loadedKeys;
			var count = _vm._frameCount;
			if (keys.Length == 0 || count <= 0 || gen != _retileGen || ct.IsCancellationRequested)
			{
				return;
			}

			var archiveCount = Math.Min(_vm._archiveCount, keys.Length);
			var tiltText = _vm._selectedTiltAngle is { } sel ? sel.ToString("0.0") + "°" : "base";
			Diag($"tilt -> {tiltText} (retile {count} frames in place)");
			Services.RadarDiagnostics.Log("vm", "tilt.retile", ("site", site.Id),
				("tilt", tiltText), ("frames", count), ("live", _vm._hasLiveFrame));

			// Rule 1, generalized to a re-cut: the frame you are LOOKING AT is the one repainted first. On a
			// fresh load that's the newest (live) / oldest (replay) frame; here it's wherever the playhead
			// happens to be, so a tilt switch never makes you wait on frames you can't see. The reveal gate
			// (RefreshSegmentReadiness) exempts this index, so the rest still fills left-to-right (Rule 2).
			var current = Math.Clamp(_vm._currentFrameIndex, 0, count - 1);
			_vm._firstPaintIndex = current;

			// A deferred live append/update belongs to the OLD tilt - its decode is dropped by the JS token
			// bump below, so its completion callback would never fire. Drop it; the next poll re-fetches.
			_vm._pendingLiveAppend = null;
			_vm._pendingLiveUpdate = null;
			_vm.AnnounceLiveDropped(); // a poll or new frame the slot is announcing will never finish

			// Empty the scrubber: every cell is about to be re-decoded, and reporting the old cut as ready
			// would leave the loop looking finished while it re-cuts (and let playback run a mix of
			// elevations). The cells re-fill left-to-right as the new cut lands, exactly like a fresh load.
			_vm._readyCount = 0;
			_vm.IsLoopReady = false;
			foreach (var segment in _vm.Segments)
			{
				segment.IsDecoded = false;
			}
			_vm.RefreshSegmentReadiness();
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.RadarLoadingText));

			// Mark the JS frames stale + bump the loop token (dropping any in-flight old-tilt decode). The
			// layer and the on-screen image STAY UP - this is the whole point of the path.
			if (_vm._isMapReady)
			{
				await _vm._mapService.RetileRadarLoopAsync(count);
			}

			// The live (chunks) slot, if any, is re-cut from its own bucket - start that fetch NOW so it
			// overlaps whatever runs below.
			var liveRefetch = _vm._hasLiveFrame ? FetchLiveFrameAsync(site, ct) : null;

			// Important: ON A LIVE LOOP THE PLAYHEAD IS NORMALLY ON THE LIVE SLOT (index _archiveCount) - it's the
			// newest frame, where a fresh load leaves you. So Rule 1 for a re-cut usually means the LIVE
			// frame, not an archive one: re-cut it FIRST, before the archive backfill. Measured on the first
			// build of this path (KNQA, 2026-08-17), where the live slot was applied after the whole backfill
			// instead: the frame the user was looking at didn't repaint until 11.4 s after the click, while
			// the ten frames they couldn't see were all re-cut ahead of it - the whole point of the re-cut,
			// inverted. The archive backfill follows and fills the scrubber behind it.
			if (current >= archiveCount && liveRefetch is not null)
			{
				await ApplyRetiledLiveFrameAsync(liveRefetch, ct);
				liveRefetch = null;
			}
			// Otherwise the playhead is on an archive frame: that one first (prioritized - its prefix
			// downloads over parallel S3 streams), and the live slot is applied after the backfill.
			else if (current < archiveCount)
			{
				var painted = await EnsureAndAddFrameAsync(site, keys, current, ct, prioritized: true);

				// Same trap as LoadLoopCoreAsync: a VCP's designed elevation table can promise tilts the
				// volumes don't actually carry, so the chosen tilt may extract to null. Fall back to the base
				// tilt (always present) rather than leave a loop that can't re-cut. One level deep - the base
				// tilt can't fail this way.
				if (!painted && _vm._selectedTiltAngle is { } missing && !ct.IsCancellationRequested
					&& gen == _retileGen && ReferenceEquals(_vm._selectedRadarOption?.Site, site))
				{
					Diag($"tilt {missing:0.00}° not present in this volume -> falling back to base tilt");
					Services.RadarDiagnostics.Log("vm", "tilt.absent", ("lvl", "warn"),
						("angle", missing), ("site", site.Id));
					SetTiltToBase(missing);
					// Observe the live fetch we started for the tilt that turned out not to exist - the retry
					// below starts its own. Leaving it unawaited would surface as an unobserved task exception.
					if (liveRefetch is not null)
					{
						try { await liveRefetch; } catch { /* discarded with the abandoned tilt */ }
					}
					await RetileLoopCoreAsync(site, gen, ct);
					return;
				}
			}

			if (gen != _retileGen || ct.IsCancellationRequested)
			{
				// Superseded by a newer tilt change; it will re-cut everything itself. Observe the live fetch
				// on the way out so it can't surface as an unobserved task exception.
				if (liveRefetch is not null)
				{
					try { await liveRefetch; } catch { /* discarded with this superseded re-cut */ }
				}
				return;
			}

			// The rest of the archive frames, left-to-right, skipping the one already repainted above.
			var loadedArchive = await BackfillFramesAsync(site, keys, 0, archiveCount, ct,
				_vm.IsPastEventMode ? MaxParallelReplayBackfill : MaxParallelBackfill, skipIndex: current);

			// The live-first branch above had no archive frame to probe with, so the "VCP promises a tilt no
			// volume carries" case (see LoadLoopCoreAsync) can only show up here: NOTHING extracted. Fall back
			// to the base tilt, same as the archive branch does from its single probe. Important: The live slot has
			// usually been dropped by then (that tilt won't be in the chunks volume either), so the loop comes
			// back archive-only until the next poll re-appends it.
			if (loadedArchive == 0 && archiveCount > 0 && current >= archiveCount
				&& _vm._selectedTiltAngle is { } absent && !ct.IsCancellationRequested
				&& gen == _retileGen && ReferenceEquals(_vm._selectedRadarOption?.Site, site))
			{
				Diag($"tilt {absent:0.00}° not present in any volume -> falling back to base tilt");
				Services.RadarDiagnostics.Log("vm", "tilt.absent", ("lvl", "warn"),
					("angle", absent), ("site", site.Id), ("via", "retile-backfill"));
				SetTiltToBase(absent);
				if (liveRefetch is not null)
				{
					try { await liveRefetch; } catch { /* discarded with the abandoned tilt */ }
				}
				await RetileLoopCoreAsync(site, gen, ct);
				return;
			}

			if (liveRefetch is not null)
			{
				await ApplyRetiledLiveFrameAsync(liveRefetch, ct);
			}
		}

		// Re-cuts the trailing live slot at the new tilt. This deliberately BYPASSES ApplyLiveFrameAsync's
		// newer-than gate: that gate exists to stop a stale chunks volume overriding fresh data, but here we
		// are re-rendering a slot we already own at a new elevation, and the volume is usually the SAME one -
		// so "not newer" is the expected case, not a reason to skip.
		private async Task ApplyRetiledLiveFrameAsync(Task<Models.RadarVolume?> fetch, CancellationToken ct)
		{
			var live = await fetch;
			if (ct.IsCancellationRequested)
			{
				return;
			}

			if (live is null)
			{
				// The antenna hasn't reached this tilt in the in-progress volume (the documented
				// GetLiveFrameAsync null), so there IS no live frame at this elevation yet. Drop back to the
				// archive frames - the same state a fresh load at this tilt would have produced - and let the
				// next poll append it when the cut exists. The stale JS slot beyond the new count is inert
				// (nothing shows or measures it) and the append re-decodes over it.
				Services.RadarDiagnostics.Log("vm", "live.apply", ("action", "retile-drop"),
					("reason", "tilt not yet scanned in the in-progress volume"));
				_vm._liveFrame = null;
				_vm._hasLiveFrame = false;
				_vm._frameCount = _vm._archiveCount;
				if (_vm.Segments.Count > _vm._archiveCount)
				{
					_vm.Segments.RemoveAt(_vm.Segments.Count - 1);
				}
				_vm._firstPaintIndex = Math.Clamp(_vm._firstPaintIndex, 0, Math.Max(0, _vm._frameCount - 1));
				_vm.RefreshSegmentReadiness();
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
				// Re-assign through the public setter so a playhead that was ON the dropped frame clamps to the
				// new newest AND the map is told to show it - otherwise the loop would still be displaying the
				// stale slot we just stopped counting.
				_vm.CurrentFrameIndex = _vm._currentFrameIndex;
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
				_vm.RaiseRadarReadout();

				// The archive frames may have already finished reporting, in which case nothing else will
				// re-evaluate loop readiness (it's only raised from OnRadarFrameReady) and the transport would
				// stay disabled until the next poll.
				if (_vm.AllFramesSettled())
				{
					_vm.IsLoopReady = true;
				}
				return;
			}

			var index = _vm._archiveCount;
			_vm._liveFrame = live;
			if (index < _vm._frameTimes.Length) _vm._frameTimes[index] = live.VolumeTime;
			if (index < _vm._frameModes.Length) _vm._frameModes[index] = live.ModeText;
			Services.RadarDiagnostics.RegisterFrameSource(index, "live", FrameCacheFile(live), live.VolumeTime);
			Services.RadarDiagnostics.Log("vm", "live.apply", ("action", "retile"),
				("idx", index), ("volZ", live.VolumeTime.ToUniversalTime().ToString("HH:mm:ss")));

			// No announcement and no deferred swap: this is the same scan re-cut, not a new one arriving.
			if (_vm._isMapReady)
			{
				await _vm._mapService.AddRadarFrameAsync(live.LocalUrl, index);
			}
			_vm.RaiseRadarReadout();
		}

		// Past mode: a site pick clears any loaded replay and highlights the new site's marker, but
		// starts NOTHING - the user sets a window and hits Load. (Mirrors StartRadarLoopAsync's clear
		// path but keeps the marker on the chosen site so it reads as "armed" and runs no live loop.)
		internal async Task SelectPastSiteAsync(RadarSite? site)
		{
			_vm.LoopGate.Dismiss(); // the held load (if any) is for the site being left
			_vm._loopCts?.Cancel();
			_vm._loopCts = null;
			_vm.IsPlaying = false;
			_vm.IsLoopReady = false;
			_vm.IsInspecting = false;
			Services.RadarDiagnostics.BeginSession(null); // close any open session; Load opens the replay one
			ResetFrameState();
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
			_vm.RaiseRadarReadout();
			if (_vm._isMapReady)
			{
				await _vm._mapService.SetSelectedRadarSiteAsync(site?.Id);
				await _vm._mapService.ClearRadarAsync();
			}
		}

		/// <summary>
		/// Loads the historical loop for the selected site over the chosen window (the Load button).
		/// Lists the archive volumes in the window, builds the loop with the same machinery as the
		/// live path, then starts playback - but with NO live poll and NO auto-refresh.
		/// </summary>
		public async Task<bool> LoadSelectedPastEventAsync()
		{
			var ok = await LoadSelectedPastEventCoreAsync();
			// LOOP HOLDING GATE: every path that returns false without a Cancel (no data, archive unreachable,
			// superseded by another load) must drop the gate it raised. A Cancel owns the gate itself.
			if (!ok) _vm.LoopGate.Abandon();
			return ok;
		}

		private async Task<bool> LoadSelectedPastEventCoreAsync()
		{
			if (!_vm._isPastEventMode)
			{
				return false;
			}

			// Build the local date from the Year/Month/Day combos; clamp the day to the month's length
			// (so e.g. day 31 in a 30-day month just uses the 30th instead of throwing). Combine with
			// the time-of-day, then convert to UTC for the bucket query (DST-correct for that date).
			var year = _vm.PastEventYearOptions[_vm._pastEventYearIndex];
			var month = _vm._pastEventMonthIndex + 1;
			var day = Math.Min(_vm._pastEventDayIndex + 1, DateTime.DaysInMonth(year, month));
			var localMidnight = new DateTimeOffset(year, month, day, 0, 0, 0,
				TimeZoneInfo.Local.GetUtcOffset(new DateTime(year, month, day)));
			var localStart = localMidnight + _vm._pastEventTime;
			var startUtc = localStart.ToUniversalTime();
			var endUtc = startUtc.AddMinutes(RadarViewModel.PastEventMinutesByIndex[_vm._pastEventDurationIndex]);

			// Window is now set. PastCast checks only the sites you LOAD for it: a new window greys every site's dot,
			// and this load's own listing below marks its site (RadarViewModel "PASTCAST availability").
			_vm.BeginReplayWindowStatus(startUtc, endUtc);

			if (_vm._selectedRadarOption?.Site is not { } site)
			{
				// No site yet: just ARM the window (date/time/range) so any site you click next loads it,
				// and report success so the flyout closes and you can go site-surfing on the map.
				_vm.MarkReplayWindowLoaded();
				_vm.SetReplayReadout(caption: RadarViewModel.SelectASite, status: "Window set — click a radar site on the map to load it.");
				return true;
			}

			Services.FirstPaintTrace.LoadBegan(site.Id, past: true); // log only: the replay's clock from the click, its listing included
			// Highlight the loading site's on-map marker (deselecting any prior one). The not-armed path
			// does this via SelectPastSiteAsync; the armed "click another site" path comes straight here,
			// so set it here too or the previous site's marker stays lit.
			if (_vm._isMapReady)
			{
				await _vm._mapService.SetSelectedRadarSiteAsync(site.Id);
			}

			_vm.SetReplayReadout(caption: "Loading…", status: "Loading…");
			// LOOP HOLDING GATE up from the first moment (it reads "Finding volumes..." until the keys are listed).
			_vm.LoopGate.Begin(site.Id, $"{site.Id} · {UnitFormat.DateFull(startUtc)} · {UnitFormat.Clock(startUtc)}–{UnitFormat.Clock(endUtc)}",
				startUtc, (int)Math.Round((endUtc - startUtc).TotalMinutes));
			_vm._loopCts?.Cancel();
			var cts = new CancellationTokenSource();
			_vm._loopCts = cts;

			IReadOnlyList<string> keys;
			try
			{
				using (Services.FirstPaintTrace.Step("list")) // log only
				{
					keys = await _vm._radarService.GetKeysForWindowAsync(site, startUtc, endUtc, cts.Token);
				}
			}
			catch (OperationCanceledException)
			{
				return false;
			}
			catch (Exception ex)
			{
				_vm.SetReplayReadout(error: "Couldn't reach the radar archive", status: "Couldn't list volumes: " + ex.Message);
				return false;
			}

			if (cts.Token.IsCancellationRequested || !ReferenceEquals(_vm._selectedRadarOption?.Site, site))
			{
				return false;
			}
			_vm.MarkReplaySite(site, hasData: keys.Count > 0); // the site check IS this listing - no extra request
			if (keys.Count == 0)
			{
				_vm.SetReplayReadout(error: $"No {site.Id} data for timeframe",
					status: $"No {site.Id} data found for {UnitFormat.DateShort(startUtc)},{UnitFormat.Clock(startUtc)}.");
				return false;
			}
			// EVERY 0.5 deg PASS IS A FRAME: a SAILS / MRLE volume's rescans join its volume-start scan (ReplayFramePlan has
			// the rule - every pass, trimmed around the event when over the cap; overview windows one per volume). Rescans
			// are base-tilt only, so a higher tilt keeps one frame per volume. The pass counts are an 8 KB read per volume.
			var windowMinutes = RadarViewModel.PastEventMinutesByIndex[_vm._pastEventDurationIndex];
			IReadOnlyDictionary<string, int> passes = new Dictionary<string, int>();
			if (_vm._selectedTiltAngle is null)
			{
				try
				{
					using (Services.FirstPaintTrace.Step("passes")) // log only
					{
						passes = await _vm._radarService.GetBasePassCountsAsync(site, keys, cts.Token) ?? passes; // null (a fake service) = no rescans
					}
				}
				catch (OperationCanceledException)
				{
					return false;
				}
			}
			// The cap = the user's Radar memory budget at what the visible panes show (RadarMemoryBudget). DEV-ONLY: the
			// frame-cap experiment overrides it and keeps every pass in any window (DevFrameCap).
			var memoryCap = _vm.PastEventFrameCap();
			var (frameKeys, choice) = Services.DevFrameCap.IsOn
				? ReplayFramePlan.Choose(keys, passes, windowMinutes, _vm.ReplayFocusFor(startUtc, windowMinutes),
					Services.DevFrameCap.Frames, eventWindowMaxMinutes: int.MaxValue)
				: ReplayFramePlan.Choose(keys, passes, windowMinutes, _vm.ReplayFocusFor(startUtc, windowMinutes),
					memoryCap);
			Services.RadarDiagnostics.Log("vm", "replay.frames", ("site", site.Id), ("volumes", keys.Count),
				("frames", frameKeys.Count), ("choice", choice.ToString()), ("memoryCap", memoryCap),
				("budgetGb", _vm.Memory.BudgetGb), ("products", _vm.VisibleLoopProducts()), ("devCap", Services.DevFrameCap.Frames));
			keys = frameKeys;
			// Only volumes whose rescans are frames here download whole; an overview's volume starts take the fast prefix.
			_vm._radarService.NoteLoopFrames(keys);

			await LoadPastLoopAsync(site, keys, startUtc, cts.Token);
			if (cts.Token.IsCancellationRequested)
			{
				return false;
			}

			MaybeRecordAllFramesLoaded();
			_ = RunPlaybackAsync(cts.Token);
			_ = RunDebugTickAsync(cts.Token);

			var choiceNote = choice switch
			{
				ReplayFrameChoice.TrimmedAroundEvent => " (span shortened to keep every low-level scan)",
				ReplayFrameChoice.SampledVolumes => " (sampled)",
				ReplayFrameChoice.VolumeStarts => " (one per volume)",
				_ => "",
			};
			_vm.SetReplayReadout(count: keys.Count.ToString(System.Globalization.CultureInfo.CurrentCulture),
				caption: choice switch
				{
					ReplayFrameChoice.SampledVolumes => "frames sampled",
					ReplayFrameChoice.TrimmedAroundEvent => "frames, span shortened",
					_ => "frames loaded",
				},
				site: site.Id,
				status: $"Loaded {keys.Count} frames{choiceNote} · " +
					$"{UnitFormat.DateShort(startUtc)}, {UnitFormat.Clock(startUtc)} +{_vm.PastEventDurationOptions[_vm._pastEventDurationIndex]}");
			_vm.MarkReplayWindowLoaded();
			_vm.RaiseSiteLoaded(site, replay: true);
			return true;
		}

		// Builds the replay loop from the given keys - the live-free counterpart of LoadLoopCoreAsync.
		private async Task LoadPastLoopAsync(RadarSite site, IReadOnlyList<string> keys, DateTimeOffset startUtc, CancellationToken ct)
		{
			try
			{
				await _vm._loopGate.WaitAsync(ct);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			try
			{
				Services.RadarDiagnostics.BeginSession(site.Id);
				Services.RadarDiagnostics.Log("vm", "replay.load",
					("site", site.Id), ("startZ", startUtc.ToString("O")), ("frames", keys.Count));

				_vm._loopClickAt = DateTimeOffset.UtcNow;
				_vm._firstFrameElapsed = null;
				_vm._allFramesElapsed = null;
				_vm._initialLoadDone = false;
				_vm._loadInProgress = true;
				_vm._loopRenderBegun = false;

				_vm._archiveCount = keys.Count;
				_vm._frameCount = keys.Count;
				_vm._liveFrame = null;
				_vm._hasLiveFrame = false;
				_vm._pendingLiveAppend = null;
				_vm._pendingLiveUpdate = null;
				_vm.AnnounceLiveDropped(); // a poll or new frame the slot is announcing will never finish
				_vm._liveModeText = null;
				_vm._frameTimes = new DateTimeOffset?[_vm._frameCount];
				_vm._frameModes = new string?[_vm._frameCount];
				_vm.RebuildSegments(_vm._frameCount); // empty scrubber cells; they light as frames decode
				_vm._readyCount = 0;
				_vm._loadedKeys = keys.ToArray();
				_vm._loadedNewestKey = keys[^1];
				_vm.IsLoopReady = false;
				_vm._currentFrameIndex = 0; // start at the beginning of the event so play moves forward
				_vm._firstPaintIndex = 0;   // Rule 1: PastCast paints the oldest first - the fill is naturally left->right
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameIndex));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.RadarLoadingText));
				// The frame arrays are now THIS load's - the holding gate's counts are truthful from here.
				_vm.LoopGate.Arm();
				_vm.UpdateLoopGate();
				if (_vm._isMapReady) _ = _vm.RunLoopGateCellsAsync(ct); // the download cells fill between arrivals

				if (_vm._isMapReady)
				{
					await _vm._mapService.BeginRadarLoopAsync(site, keys.Count);
				}
				_vm._loopRenderBegun = true;

				// Oldest frame first (it's adopted + shown immediately) - prioritized so its prefix downloads
				// over parallel S3 streams (first paint), then the rest in parallel. A replay has NO live
				// frame competing for bandwidth and can be a LOT of frames (a 3 h window ~ 36), so its backfill
				// runs at the higher MaxParallelReplayBackfill - measured ~2x the aggregate throughput of the
				// live backfill's 6 on this link (12 was the sweet spot; 18 regressed).
				using (Services.FirstPaintTrace.Step("frame")) // log only
				{
					await EnsureAndAddFrameAsync(site, keys, 0, ct, prioritized: true);
				}

				// First paint is up. Same law as the live path: arm velocity+SRV building (Rule 3) and compute
				// the loop's one storm motion (Rules 4/5), both in parallel with the backfill. No live frame here.
				// Important: THE MOTION REFERENCE IS THE NEWEST VOLUME, NOT THE FIRST-PAINTED ONE. Replay paints
				// OLDEST-first, and this used to be keys[0] to match - but that tracked a RENDERING concern.
				// The loop has exactly ONE storm motion (Rule 5), so that single volume decides SRV for the
				// whole window, and a user framing an event naturally starts BEFORE it. Picking the oldest
				// therefore chose the volume LEAST likely to contain storms: measured on Moore 2013, a
				// 2 PM-5 PM window computed from the 2 PM clear-air volume returned "profile too shallow
				// (top 2.5 km)" and SRV stayed at base velocity for all three hours, including the 4 PM
				// supercell. The same window started at 3 PM resolved 63 deg@34kt Bunkers R.
				// Important: Known residual: a window that ENDS after the storms depart now picks clear air, where the
				// oldest would have worked. The real fix is to retry other volumes when the motion comes back
				// insufficient - see docs/radar/storm-motion.md section 4. Newest is the better DEFAULT, not a cure.
				_vm._motionRefKey = RadarFrameKey.VolumeKey(keys[^1]);
				_vm._lastVwpKey = null;
				if (_vm._isMapReady)
				{
					_ = _vm._mapService.PrefetchRadarVelocityAsync();
					_vm.RequestAutoStormMotion();
				}

				await BackfillFramesAsync(site, keys, 1, keys.Count, ct, MaxParallelReplayBackfill);
				_vm._loadInProgress = false;
				_vm.UpdateLoopGate(); // every volume is in: the gate may release now if the page is already done
			}
			finally
			{
				_vm._loopGate.Release();
			}
		}

		/// <summary>
		/// The LOOP HOLDING GATE's Cancel load: stop the replay load and KEEP the contiguous run of frames already
		/// lit from the left (option (a), the user's call 2026-10-01) - exactly the cells the scrubber shows, so
		/// the popup's count matches what you see. The window stays marked part-loaded so Load lights up to resume.
		/// </summary>
		/// <remarks>
		/// Important: ORDER: cancel the load's token FIRST, then take <c>_loopGate</c> - the load holds it until its
		/// backfill unwinds, so the truncation can't race a frame still being added. Frames the page is still
		/// decoding beyond the kept run are dropped by the remap (it bumps the page's loop token).
		/// Important: A cancel before the new loop began (still listing volumes) touches no frames: whatever was on the
		/// map stays. The storm motion is not this load's token's - it still lands (Rule 5's one motion).
		/// </remarks>
		internal async Task CancelPastLoadAsync()
		{
			var site = _vm._selectedRadarOption?.Site;
			var begun = _vm.LoopGate.IsArmed;
			var total = _vm._frameCount;
			_vm._loopCts?.Cancel();
			_vm._loopCts = null;

			if (!begun || site is null || !_vm._isPastEventMode)
			{
				_vm.SetReplayReadout(caption: "Load cancelled", status: "Load cancelled.");
				_vm.LoopGate.ShowCancelled(0, total);
				return;
			}

			await _vm._loopGate.WaitAsync();
			try
			{
				if (!ReferenceEquals(_vm._selectedRadarOption?.Site, site) || !_vm._isPastEventMode)
				{
					return; // the user moved on while the load unwound; that path already dismissed the gate
				}

				var kept = 0;
				while (kept < _vm.Segments.Count && _vm.Segments[kept].IsReady) kept++;
				total = _vm._frameCount;
				Services.RadarDiagnostics.Log("vm", "replay.cancel", ("site", site.Id), ("kept", kept), ("frames", total));

				if (kept == 0)
				{
					_vm.IsPlaying = false;
					_vm.IsLoopReady = false;
					ResetFrameState();
					_vm.ClearReplayWindowLoaded();
					_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
					_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
					_vm.RaiseRadarReadout();
					if (_vm._isMapReady)
					{
						await _vm._mapService.ClearRadarAsync();
					}
					_vm.SetReplayReadout(caption: "Load cancelled", status: "Load cancelled before any frame was complete.");
					_vm.LoopGate.ShowCancelled(0, total);
					return;
				}

				// Cut every per-frame array to the kept run. The kept cells are all lit, so all decoded.
				var decoded = new bool[kept];
				var noData = new bool[kept];
				for (var i = 0; i < kept; i++)
				{
					decoded[i] = _vm.Segments[i].IsDecoded;
					noData[i] = _vm.Segments[i].HasNoData;
				}
				var keys = _vm._loadedKeys.Take(kept).ToArray();
				_vm._loadedKeys = keys;
				_vm._loadedNewestKey = keys[^1];
				_vm._archiveCount = kept;
				_vm._frameCount = kept;
				_vm._frameTimes = _vm._frameTimes.Take(kept).ToArray();
				_vm._frameModes = _vm._frameModes.Take(kept).ToArray();
				_vm._readyCount = kept;
				_vm._loadInProgress = false;
				_vm._initialLoadDone = true; // a cancelled load records no "all frames" time
				_vm.RebuildSegments(kept, decoded);
				for (var i = 0; i < kept; i++) _vm.Segments[i].HasNoData = noData[i];
				_vm._currentFrameIndex = Math.Min(_vm._currentFrameIndex, kept - 1);

				var mapping = new List<int[]>(kept);
				for (var i = 0; i < kept; i++) mapping.Add(new[] { i, i });
				Services.RadarDiagnostics.Reindex(mapping);

				var cts = new CancellationTokenSource();
				_vm._loopCts = cts;
				if (_vm._isMapReady)
				{
					await _vm._mapService.RemapRadarFramesAsync(kept, System.Text.Json.JsonSerializer.Serialize(mapping));
					await _vm._mapService.ShowRadarFrameAsync(_vm._currentFrameIndex);
				}
				_vm.IsLoopReady = true;
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameIndex));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.RadarLoadingText));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.IsTransportEnabled));
				_vm.RaiseRadarReadout();
				_ = RunPlaybackAsync(cts.Token);
				_ = RunDebugTickAsync(cts.Token);

				_vm.SetReplayReadout(count: kept.ToString(System.Globalization.CultureInfo.CurrentCulture),
					caption: "frames kept", site: site.Id,
					status: $"Load cancelled · kept {kept} of {total} frames");
				_vm.MarkReplayWindowLoaded();  // the overlays follow the window on the map...
				_vm.MarkReplayIncomplete();    // ...but only part of it: Load stays lit to resume
				_vm.LoopGate.ShowCancelled(kept, total);
			}
			finally
			{
				_vm._loopGate.Release();
			}
		}

		// Ticks the debug card once a second so its ages stay current while a loop is active.
		private async Task RunDebugTickAsync(CancellationToken ct)
		{
			try
			{
				using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
				while (await timer.WaitForNextTickAsync(ct))
				{
					_vm.RaiseRadarReadout();
				}
			}
			catch (OperationCanceledException)
			{
				// Selection changed or app shutting down.
			}
		}

		// Lists the recent archive volumes, fetches the near-real-time live frame from the
		// chunks bucket, begins a loop, shows the newest, then backfills the rest. The live
		// frame (when available) is appended as an extra newest frame at index _archiveCount.
		private async Task LoadLoopAsync(RadarSite site, CancellationToken ct)
		{
			try
			{
				await _vm._loopGate.WaitAsync(ct);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			try
			{
				await LoadLoopCoreAsync(site, ct);
			}
			finally
			{
				_vm._loopGate.Release();
			}
		}

		// The actual load, run under _loopGate (see LoadLoopAsync). Ends by fetching the live
		// frame inline so the whole sequence is atomic w.r.t. the live poll.
		private async Task LoadLoopCoreAsync(RadarSite site, CancellationToken ct)
		{
			// HEAD START (2026-12-06): list the volumes, probe the NEWEST volume's pass count alone and start its fetch,
			// all in one chain OFF the UI thread. Two waits it removes, both measured on today's site clicks:
			//   - The first-paint frame waited for EVERY volume's pass-count probe; the slowest of those ten small reads
			//     cost 0.15-0.9 s before its download began. The newest frame needs only its own volume's count; the
			//     other probes (LiveFrameKeysAsync below) now run beside its download.
			//   - On the first click after launch the listing took 1.0-1.5 s against 0.2-0.4 s later, while perf.ui showed
			//     the UI thread up to 1.25 s late (the side panel building). Each await here resumed on that busy thread,
			//     so the download could not start until it was free. The chain doesn't need it.
			// EnsureAndAddFrameAsync below then finds the frame cached (or joins the same whole-volume download).
			IReadOnlyList<string> keys;
			Task? headStart;
			var loopLength = _vm.LoopLength;
			var baseTilt = _vm._selectedTiltAngle is null;
			try
			{
				(keys, headStart) = await Task.Run(async () =>
				{
					// The Step scopes (here and below) are log only: they name this load's requests for FirstPaintTrace.
					IReadOnlyList<string> listed;
					using (Services.FirstPaintTrace.Step("list"))
					{
						listed = await _vm._radarService.GetRecentKeysAsync(site, loopLength, ct).ConfigureAwait(false);
					}
					if (!baseTilt || listed.Count == 0) return (listed, (Task?)null);
					var newestVolume = listed[^1];
					IReadOnlyDictionary<string, int>? counts;
					using (Services.FirstPaintTrace.Step("passes"))
					{
						counts = await _vm._radarService.GetBasePassCountsAsync(site, new[] { newestVolume }, ct).ConfigureAwait(false);
					}
					var newestPasses = counts is not null && counts.TryGetValue(newestVolume, out var n) ? n : 1;
					var newestKey = RadarFrameKey.Of(newestVolume, newestPasses);
					_vm.NoteSiteLoadKey(newestKey); // a plain field write: the activity band reads its download meter
					using (Services.FirstPaintTrace.Step("frame", isTimed: false)) // not awaited here: fetch.tilt / fetch.passes time it
					{
						Task fetch = _vm._radarService.EnsureCachedAsync(site, newestKey,
							prioritized: true, cancellationToken: ct);
						return (listed, (Task?)fetch);
					}
				}, ct);
			}
			catch (OperationCanceledException)
			{
				return;
			}
			catch
			{
				if (ReferenceEquals(_vm._selectedRadarOption?.Site, site)) _vm.FailSiteLoad(SiteLoadStage.NotFound);
				return;
			}

			if (ct.IsCancellationRequested || keys.Count == 0 || !ReferenceEquals(_vm._selectedRadarOption?.Site, site))
			{
				Services.RadarDiagnostics.Log("vm", "loop.abort", ("keys", keys.Count), ("cancelled", ct.IsCancellationRequested));
				if (!ct.IsCancellationRequested && ReferenceEquals(_vm._selectedRadarOption?.Site, site))
				{
					_vm.FailSiteLoad(SiteLoadStage.NotFound); // no scans listed: say so instead of a silent empty map
				}
				return;
			}

			Services.RadarDiagnostics.Log("vm", "loop.keys", ("count", keys.Count), ("newest", keys[^1]));

			try
			{
				keys = await LiveFrameKeysAsync(site, keys, ct); // every 0.5 deg pass a frame; the loop length counts FRAMES
			}
			catch (OperationCanceledException)
			{
				return;
			}

			// Size the loop for the archive frames only; the live frame (if it turns out to be
			// fresher) is appended afterwards by RefreshLiveFrameAsync. Loading archive first
			// also means the newest archive frame paints immediately, before the chunks fetch.
			_vm._archiveCount = keys.Count;
			_vm._liveFrame = null;
			_vm._hasLiveFrame = false;
			_vm._pendingLiveAppend = null;
			_vm._pendingLiveUpdate = null;
			_vm.AnnounceLiveDropped(); // a poll or new frame the slot is announcing will never finish
			_vm._frameCount = _vm._archiveCount;
			_vm._frameTimes = new DateTimeOffset?[_vm._frameCount];
			_vm._frameModes = new string?[_vm._frameCount];
			_vm.RebuildSegments(_vm._frameCount); // empty scrubber cells; they light as frames decode
			_vm._readyCount = 0;
			_vm._loadedNewestKey = RadarFrameKey.VolumeKey(keys[_vm._archiveCount - 1]); // archive newest VOLUME drives the 5-min reload
			_vm._loadedKeys = keys.ToArray();               // baseline for the next incremental refresh
			_vm.IsLoopReady = false;
			_vm._currentFrameIndex = _vm._frameCount - 1; // newest archive frame
			_vm._firstPaintIndex = _vm._archiveCount - 1; // Rule 1: NowCast paints the newest first, then fills left->right
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameIndex));
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.RadarLoadingText));

			if (_vm._isMapReady)
			{
				await _vm._mapService.BeginRadarLoopAsync(site, keys.Count);
			}

			// The loop (and its JS token) is now (re)started - frame-ready events from here on
			// belong to this selection, so first-frame timing can trust them.
			_vm._loopRenderBegun = true;
			_vm.NoteSiteLoadLoopBegun(_vm._archiveCount - 1); // the activity band now watches this slot arrive and draw

			// Newest archive frame first (immediate display) - prioritized: its prefix downloads over several
			// parallel S3 streams, since it's fetched ALONE and gates first paint (a single stream is slow +
			// variable). The backfill below stays single-stream-per-frame (it already overlaps 6 frames).
			// The head start above already began it: let it land first, so the prefix isn't fetched twice. A failed
			// head start is ignored; the call below fetches the frame itself.
			if (headStart is not null)
			{
				try
				{
					await headStart;
				}
				catch (OperationCanceledException)
				{
					return;
				}
				catch
				{
				}
			}
			bool newestLoaded;
			using (Services.FirstPaintTrace.Step("frame")) // log only
			{
				newestLoaded = await EnsureAndAddFrameAsync(site, keys, _vm._archiveCount - 1, ct, prioritized: true);
			}

			// A VCP's designed elevation table can promise tilts the volumes don't actually contain, so a
			// tilt offered in the combo may have nothing behind it. Measured with tools/TiltCheck: KTLX in
			// VCP 212 designs 17 cuts up to 19.5 deg, but its volumes ship 12, topping out at 6.4 deg - every
			// tilt above that extracts to null. (KLOT in VCP 35 designs 12 and ships all 12, so this isn't
			// universal - we can't tell which case we're in without the whole volume, which the base tilt's
			// cheap prefix fetch never downloads.) Rather than leave the user staring at a blank loop,
			// fall back to the base tilt, which is always present. Recursion is one level deep: the base
			// tilt can't fail THIS way, so the retry can't re-trigger it.
			if (!newestLoaded && _vm._selectedTiltAngle is { } missing && !ct.IsCancellationRequested
				&& ReferenceEquals(_vm._selectedRadarOption?.Site, site))
			{
				Diag($"tilt {missing:0.00}° not present in this volume -> falling back to base tilt");
				Services.RadarDiagnostics.Log("vm", "tilt.absent", ("lvl", "warn"),
					("angle", missing), ("site", site.Id));
				SetTiltToBase(missing);
				await LoadLoopCoreAsync(site, ct);
				return;
			}
			if (!newestLoaded && !ct.IsCancellationRequested && ReferenceEquals(_vm._selectedRadarOption?.Site, site))
			{
				_vm.FailSiteLoad(SiteLoadStage.Failed); // the older frames still load below; the band says the newest didn't
			}

			// First paint is up (reflectivity). Per docs/radar-loop-flow.md, arm the loop to build COMPLETE
			// frames and compute the motion NOW, both in PARALLEL with the backfill below:
			//   Rule 3 - velocity+SRV build on every backfill decode (one pass per frame), not a second sweep.
			//   Rules 4/5 - the loop's ONE storm motion, from this newest first-paint volume; SRV rides the
			//   same pass once it lands (velocity stand-in until then).
			_vm._motionRefKey = RadarFrameKey.VolumeKey(keys[^1]);
			_vm._lastVwpKey = null;
			if (_vm._isMapReady)
			{
				_ = _vm._mapService.PrefetchRadarVelocityAsync(); // arms velocity+SRV building for the whole loop
				_vm.RequestAutoStormMotion();
			}

			// START the live (chunks) fetch NOW so its slow ~2-3 s chunk build OVERLAPS the archive backfill
			// below (both are independent network work - the backfill hits the archive bucket, the live path
			// the chunks bucket). Previously the live poll ran strictly AFTER the backfill, so the freshest
			// frame didn't even START fetching until ~6 s in and landed ~3 s late. We only start it here - the
			// state APPLY (ApplyLivePollAsync) still runs after the backfill, serially, so there's no
			// frame-state race. The selected tilt is passed through; a tilt the antenna hasn't reached yet in
			// the in-progress volume returns null and leaves the archive newest showing, same as always.
			var liveFetch = FetchLiveFrameAsync(site, ct);

			// Backfill the older archive frames IN PARALLEL (bounded) - each frame's cost is a full-volume AWS
			// download + bzip2 tilt extraction, so running them concurrently is the main lever for "load all
			// back frames faster".
			await BackfillFramesAsync(site, keys, 0, _vm._archiveCount - 1, ct);

			// Apply the (by now usually finished) live frame + scan mode; it appends at index _archiveCount
			// when fresher than the archive newest, and carries the scan-mode text for the card.
			await ApplyLivePollAsync(site, liveFetch, ct);
		}

		// Fetches the live (chunks) frame and, when it's newer than what's shown, applies it -
		// appending a new trailing frame or updating the existing live slot in place. Records the
		// outcome for the debug card. Best-effort: a null result just leaves the archive newest.
		// Important: The bar's activity slot shows EVERY one of these polls (Checking -> Unchanged/Failed, or -> Found ...); the
		// initial load's own live fetch is not one of them - it is part of "loading the loop".
		private async Task RefreshLiveFrameAsync(RadarSite site, CancellationToken ct)
		{
			_vm.BeginLiveCheck(site.Id);
			var progress = new Progress<(int Done, int Total)>(p => _vm.ReportLiveCheck(p.Done, p.Total));
			try
			{
				await ApplyLivePollAsync(site, FetchLiveFrameAsync(site, ct, progress), ct);
			}
			catch
			{
				_vm.AnnounceLiveDropped(); // cancelled (site change, app closing) or failed mid-apply
				throw;
			}
			_vm.EndLiveCheck(failed: _vm._lastLiveError is not null); // a no-op when it Found a newer scan
		}

		// A newer scan the slot announces. The page's paint report is armed BEFORE its decode starts, so the draw
		// that completes it can't slip past unreported. A loop's FIRST load is "loading the loop", not news.
		private async Task AnnounceFoundAsync(Models.RadarVolume live)
		{
			if (_vm._loadInProgress) return;
			_vm.AnnounceLiveFound(live);
			if (_vm._isMapReady) await _vm._mapService.WatchRadarPaintAsync(_vm._archiveCount);
		}

		// The bar's "check now" button: ONE live poll immediately instead of waiting out the timer. Same path
		// and same _loopGate as the periodic poll, so it can't interleave with a reload or retile. No timer
		// reset needed: RecordLivePoll stamps _lastLivePollAt, and RunLiveFrameRefreshAsync already reads that
		// to push its own next poll out rather than double-fetching. Live loops only (replay has no live slot);
		// skipped mid-initial-load, whose own inline live poll is already coming. Debounce lives on the VM.
		internal async Task ForceLiveFrameCheckAsync()
		{
			if (_vm.IsPastEventMode || _vm._loadInProgress
				|| _vm._selectedRadarOption?.Site is not { } site || _vm._loopCts is not { } cts)
			{
				return;
			}

			var ct = cts.Token;
			Services.RadarDiagnostics.Log("vm", "live.force", ("site", site.Id));
			try
			{
				await _vm._loopGate.WaitAsync(ct);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			try
			{
				if (ReferenceEquals(_vm._selectedRadarOption?.Site, site))
				{
					await RefreshLiveFrameAsync(site, ct);
				}
			}
			catch (OperationCanceledException)
			{
				// Site changed / app closing.
			}
			catch (Exception ex)
			{
				Services.RadarDiagnostics.Log("vm", "live.force.fail", ("lvl", "warn"), ("error", ex.Message));
			}
			finally
			{
				_vm._loopGate.Release();
			}
		}

		// Starts the live (chunks) frame fetch - the slow part (~2-3 s of chunk list + downloads + bzip2).
		// Split out from the apply so the INITIAL load can OVERLAP it with the archive backfill (both are
		// independent network work) rather than running it strictly afterwards. Best-effort: records the
		// error and returns null so the archive newest simply stays shown.
		private async Task<Models.RadarVolume?> FetchLiveFrameAsync(RadarSite site, CancellationToken ct,
			IProgress<(int Done, int Total)>? progress = null)
		{
			try
			{
				_vm._lastLiveError = null;
				return await _vm._radarService.GetLiveFrameAsync(site, _vm._selectedTiltAngle, ct, progress);
			}
			// Important: ONLY OUR token's cancel is a cancel. HttpClient's own Timeout throws TaskCanceledException too - let through,
			// it read as "site changed" and ENDED the poll loop for good (overnight run 2026-10-13: one stalled chunk list
			// at 22:07, no live poll for 10 h). A timeout is a failed poll; the next one tries again.
			catch (OperationCanceledException) when (ct.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				_vm._lastLiveError = ex.Message;
				return null;
			}
		}

		// Awaits a started live fetch and applies it (record + append/update the trailing live slot). Important: The
		// APPLY mutates frame-state (arrays, _frameCount, _currentFrameIndex, Segments), so it must run
		// SERIALLY with the archive load - never concurrently. The initial load starts the fetch early but
		// calls this only AFTER the backfill; the periodic poll runs both back-to-back.
		private async Task ApplyLivePollAsync(RadarSite site, Task<Models.RadarVolume?> fetch, CancellationToken ct)
		{
			var live = await fetch;
			RecordLivePoll(live);
			if (live is null || ct.IsCancellationRequested || !ReferenceEquals(_vm._selectedRadarOption?.Site, site))
			{
				return;
			}
			await ApplyLiveFrameAsync(live);
		}

		// Applies a live frame: updates the existing trailing live slot in place, or appends a new
		// one - but only when strictly newer than the current live / archive newest, so a stale
		// chunks volume can never override fresh data (the bug behind KVNX/KFDR old frames).
		private async Task ApplyLiveFrameAsync(Models.RadarVolume live)
		{
			if (_vm._hasLiveFrame)
			{
				if (_vm._liveFrame is not null && live.VolumeTime <= _vm._liveFrame.VolumeTime)
				{
					Services.RadarDiagnostics.Log("vm", "live.apply", ("action", "skip"),
						("reason", $"not newer than current live ({live.VolumeTime:HH:mm:ss}Z <= {_vm._liveFrame.VolumeTime:HH:mm:ss}Z)"));
					return;
				}

				// A NEWER scan: keep the one on the slot as its own frame and APPEND the new one (below) - the loop keeps
				// every scan, and the fold-in reuses held scans instead of re-fetching them. Falls through to the in-place
				// update only when the slot can't be held (see TryHoldLiveSlot).
				if (TryHoldLiveSlot(live))
				{
					await AppendLiveFrameAsync(live);
					return;
				}

				// DEFERRED update: _liveFrame is set eagerly so a poll during the decode window still skips
				// (dedup gate above), but the VISIBLE swap - frame time/mode and the readout - is held until the
				// geometry actually lands (CompleteLiveUpdate, from OnRadarFrameReady). Swapping here flipped the
				// timestamp ~3-6 s BEFORE the new returns decoded (the worker fetches the ~7 MB .V06 then
				// decodes), so the time led the picture. All the readout fields read _frameTimes/_frameModes (not
				// _liveFrame), so holding those writes keeps the readout consistent with what's on screen until
				// the swap. Mirrors the deferred append below.
				_vm._liveFrame = live;
				_vm._pendingLiveUpdate = live;
				await AnnounceFoundAsync(live);
				Services.RadarDiagnostics.Log("vm", "live.apply", ("action", "update"),
					("idx", _vm._archiveCount), ("volZ", live.VolumeTime.ToUniversalTime().ToString("HH:mm:ss")));
				if (_vm._isMapReady)
				{
					await _vm._mapService.AddRadarFrameAsync(live.LocalUrl, _vm._archiveCount); // JS re-decodes the live slot; CompleteLiveUpdate runs on frame-ready
				}
				else
				{
					CompleteLiveUpdate(live); // no WebView -> no frame-ready will fire; swap immediately
				}
				return;
			}

			await AppendLiveFrameAsync(live);
		}

		// No live slot (or the old one was just HELD): append the scan as the new live slot, deferred to its decode.
		private async Task AppendLiveFrameAsync(Models.RadarVolume live)
		{
			// Only append if the chunks volume is newer than the archive newest (a held scan counts - it is the newest).
			var archiveNewest = _vm._archiveCount > 0 && _vm._archiveCount - 1 < _vm._frameTimes.Length
				? _vm._frameTimes[_vm._archiveCount - 1]
				: null;
			if (archiveNewest is { } an && !LiveIsNewer(live.VolumeTime, an))
			{
				Services.RadarDiagnostics.Log("vm", "live.apply", ("action", "skip"),
					("reason", $"not newer than archive ({live.VolumeTime:HH:mm:ss}Z <= {an:HH:mm:ss}Z)"));
				return;
			}
			// A poll during the append's decode window found the same scan again - it's already on its way.
			if (_vm._pendingLiveAppend is { } pending && live.VolumeTime <= pending.VolumeTime)
			{
				Services.RadarDiagnostics.Log("vm", "live.apply", ("action", "skip"),
					("reason", $"append already pending ({pending.VolumeTime:HH:mm:ss}Z)"));
				return;
			}

			// DEFERRED append: kick off the decode NOW but hold the VISIBLE grow (new scrubber cell + playhead
			// promotion + display swap) until the frame has actually decoded - CompleteLiveAppend runs from
			// OnRadarFrameReady. Doing it up front showed an EMPTY last cell (and jumped the playhead) for the
			// frame's ~0.5-0.8 s decode window, since the freshest frame appends AFTER the archive loop is
			// already full. Registering the frame source + starting the decode is all that happens now; the
			// scrubber/display change atomically the instant the geometry lands.
			_vm._pendingLiveAppend = live;
			await AnnounceFoundAsync(live);
			Services.RadarDiagnostics.RegisterFrameSource(_vm._archiveCount, "live", FrameCacheFile(live), live.VolumeTime);
			if (_vm._isMapReady)
			{
				await _vm._mapService.AddRadarFrameAsync(live.LocalUrl, _vm._archiveCount); // JS decodes into the new slot; frame-ready completes it
			}
			else
			{
				CompleteLiveAppend(live); // no WebView -> no frame-ready will fire; append immediately
			}
		}

		// A live sweep within this of an archive volume's key stamp IS that volume's base scan (the key is the
		// volume start, the live time the cut's first radial - equal on every volume logged, slack for safety).
		// A SAILS re-scan lands minutes later, so it still counts as newer.
		private static readonly TimeSpan SameScanSlack = TimeSpan.FromSeconds(30);

		// The ONE "does the live frame earn its own slot" rule - the append guard and the archive fold-in both ask it.
		private static bool LiveIsNewer(DateTimeOffset live, DateTimeOffset archiveNewest) => live > archiveNewest + SameScanSlack;

		// HELD LIVE FRAMES (2026-10-09). The live slot used to be overwritten by each newer scan, so the in-progress
		// volume's earlier scans left the loop and came back ~5-10 min later as NEW archive frames - downloaded + built
		// again (the SAILS cells rebuilding between polls, and a hole in the newest minutes of the loop). Instead the
		// slot's scan is HELD: it joins the archive range (index _archiveCount, key RadarFrameKey.Held) and the new scan
		// appends after it, so "the live slot is index _archiveCount" stays true everywhere. Its JS frame is untouched -
		// same index, same geometry. The fold-in (ReloadLoopIncrementalAsync) swaps each held frame for its archive twin
		// WITHOUT a decode. Bounded: past MaxHeldLiveFrames (an archive outage) the slot updates in place, as before.
		private const int MaxHeldLiveFrames = 8;

		private bool TryHoldLiveSlot(Models.RadarVolume newer)
		{
			var index = _vm._archiveCount;
			var reason =
				_vm._pendingLiveUpdate is not null || _vm._pendingLiveAppend is not null ? "slot still decoding"
				: index >= _vm.Segments.Count || !_vm.Segments[index].IsDecoded ? "slot not decoded"
				: index >= _vm._frameTimes.Length || _vm._frameTimes[index] is null ? "slot has no time"
				: _vm._loadedKeys.Length != index ? "key list out of step"
				: !LiveIsNewer(newer.VolumeTime, _vm._frameTimes[index]!.Value) ? "same scan"
				: _vm._loadedKeys.Count(RadarFrameKey.IsHeld) >= MaxHeldLiveFrames ? "held cap"
				: null;
			if (reason is not null)
			{
				Services.RadarDiagnostics.Log("vm", "live.hold", ("action", "skip"), ("reason", reason));
				return false;
			}

			var time = _vm._frameTimes[index]!.Value;
			_vm._loadedKeys = _vm._loadedKeys.Append(RadarFrameKey.Held(time)).ToArray();
			_vm._archiveCount = index + 1; // _frameCount unchanged: the slot's cell IS the held frame's cell
			_vm._hasLiveFrame = false;
			_vm._liveFrame = null;
			Services.RadarDiagnostics.Log("vm", "live.hold", ("action", "hold"), ("idx", index),
				("volZ", time.ToUniversalTime().ToString("HH:mm:ss")),
				("held", _vm._loadedKeys.Count(RadarFrameKey.IsHeld)));
			return true;
		}

		// Completes a deferred live append (see ApplyLiveFrameAsync): grows the loop by the freshest frame and
		// promotes the display to it, in one motion - called from OnRadarFrameReady once that frame's geometry
		// has decoded, so the new scrubber cell appears already-filled instead of blinking through an empty
		// state. Also used directly when there's no WebView to decode/report.
		private void CompleteLiveAppend(Models.RadarVolume live)
		{
			_vm._pendingLiveAppend = null;

			var grown = new DateTimeOffset?[_vm._archiveCount + 1];
			Array.Copy(_vm._frameTimes, grown, Math.Min(_vm._archiveCount, _vm._frameTimes.Length));
			grown[_vm._archiveCount] = live.VolumeTime;
			_vm._frameTimes = grown;
			var grownModes = new string?[_vm._archiveCount + 1];
			Array.Copy(_vm._frameModes, grownModes, Math.Min(_vm._archiveCount, _vm._frameModes.Length));
			grownModes[_vm._archiveCount] = live.ModeText;
			_vm._frameModes = grownModes;
			// Grow the scrubber to include the live frame's cell (keeps Segments.Count == _frameCount, so the
			// playhead - which divides the track by Segments.Count - stays aligned). The caller
			// (OnRadarFrameReady) marks this cell decoded right after, so it appears filled.
			if (_vm.Segments.Count == _vm._archiveCount)
			{
				_vm.Segments.Add(new RadarFrameSegment());
			}
			_vm._liveFrame = live;
			_vm._hasLiveFrame = true;
			// Follow the newest only if you were ON the newest (the frame now held, or the archive newest on a first
			// load) - an append after a HOLD must not yank a playhead you scrubbed back, as the in-place update never did.
			var follow = _vm._currentFrameIndex >= _vm._archiveCount - 1;
			_vm._frameCount = _vm._archiveCount + 1;
			if (follow) _vm._currentFrameIndex = _vm._frameCount - 1; // show the live frame as the new newest
			Services.RadarDiagnostics.Log("vm", "live.apply", ("action", "append"),
				("idx", _vm._archiveCount), ("volZ", live.VolumeTime.ToUniversalTime().ToString("HH:mm:ss")),
				("frames", _vm._frameCount));
			if (_vm._loopClickAt is { } liveClick)
			{
				Services.RadarDiagnostics.Timing("live", (DateTimeOffset.UtcNow - liveClick).TotalSeconds);
			}
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameIndex));
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
			_vm.RaiseRadarReadout();

			if (_vm._isMapReady && follow)
			{
				_ = _vm._mapService.ShowRadarFrameAsync(_vm._archiveCount);   // promote display to the now-decoded live frame
			}
			_vm.AnnounceLiveBuilt(live, onScreen: follow); // the slot: painting (the display was just promoted to it), or ready
		}

		// Completes a DEFERRED in-place live UPDATE (see ApplyLiveFrameAsync): the freshest live volume we
		// re-decoded into the existing live slot has now landed, so publish the visible state - frame
		// time/mode and the readout - atomically WITH the geometry, never during the ~3 s the worker spends
		// fetching + decoding the volume. The display is already on this slot (it's the newest), so unlike
		// CompleteLiveAppend there's no grow/promote. Also called directly when there's no WebView to decode.
		private void CompleteLiveUpdate(Models.RadarVolume live)
		{
			_vm._pendingLiveUpdate = null;
			if (_vm._archiveCount < _vm._frameTimes.Length)
			{
				_vm._frameTimes[_vm._archiveCount] = live.VolumeTime;
			}
			if (_vm._archiveCount < _vm._frameModes.Length)
			{
				_vm._frameModes[_vm._archiveCount] = live.ModeText;
			}
			Services.RadarDiagnostics.RegisterFrameSource(_vm._archiveCount, "live", FrameCacheFile(live), live.VolumeTime);
			if (_vm._currentFrameIndex == _vm._archiveCount)
			{
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
			}
			_vm.RaiseRadarReadout();
			_vm.AnnounceLiveBuilt(live, onScreen: _vm._currentFrameIndex == _vm._archiveCount); // the slot: painting, or complete
		}

		// Records the latest live-frame poll outcome for the debug card.
		private void RecordLivePoll(Models.RadarVolume? live)
		{
			_vm._lastLivePollAt = DateTimeOffset.Now;
			_vm._lastLivePollResult = _vm._lastLiveError is not null
				? $"error: {_vm._lastLiveError}"
				: live is null
					? "null (no fresh tilt; using archive)"
					: $"ok · {live.VolumeTime.ToUniversalTime():HH:mm:ss}Z";
			// The decoded volume carries the scan mode regardless of whether it's fresh enough to
			// append as a new frame - capture it so the mode shows even for a stale/offline site.
			if (live?.ModeText is { } mode)
			{
				_vm._liveModeText = mode;
			}
			Services.RadarDiagnostics.LivePoll(_vm._lastLivePollResult, live?.VolumeTime, live?.ModeText);
			_vm.RaiseRadarReadout();
		}

		// Loads one archive frame at the current tilt and hands it to the map. Returns whether the frame
		// actually landed - the caller uses that to detect a tilt the volume doesn't contain (see
		// LoadLoopCoreAsync); a false is otherwise just a skipped frame, as before.
		private async Task<bool> EnsureAndAddFrameAsync(RadarSite site, IReadOnlyList<string> keys, int index, CancellationToken ct, bool prioritized = false)
		{
			try
			{
				var volume = await _vm._radarService.EnsureCachedAsync(site, keys[index], _vm._selectedTiltAngle, prioritized, ct);
				if (volume is null || ct.IsCancellationRequested || !ReferenceEquals(_vm._selectedRadarOption?.Site, site))
				{
					// No volume, still the same load: this scan isn't in the archive (a planned pass the volume never scanned,
					// or a failed fetch). Mark it so the scrubber's fill can pass it instead of stopping there for good.
					if (volume is null && !ct.IsCancellationRequested && ReferenceEquals(_vm._selectedRadarOption?.Site, site)
						&& index < _vm.Segments.Count)
					{
						_vm.Segments[index].IsMissing = true;
						Services.RadarDiagnostics.Log("vm", "frame.missing", ("idx", index), ("key", keys[index]));
						_vm.RefreshSegmentReadiness();
						// It may have been the last frame the loop was waiting on.
						if (_vm.AllFramesSettled())
						{
							_vm.IsLoopReady = true;
							_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
						}
						MaybeRecordAllFramesLoaded();
					}
					return false;
				}

				// Every cached tilt carries the VCP's full elevation table, so the tilt choices come free
				// with the frame we were fetching anyway - no extra request. Re-checked per frame because
				// a radar can change VCP mid-loop (precip <-> clear-air scan different tilts).
				_vm.UpdateTiltOptions(volume.Tilts);

				if (index < _vm.Segments.Count) _vm.Segments[index].IsMissing = false; // a retry that found it after all
				_vm._frameTimes[index] = volume.VolumeTime;
				if (index < _vm._frameModes.Length) _vm._frameModes[index] = volume.ModeText;
				_vm.LoopGate.NoteFrame(index, volume); // the load-time log: source, bytes, fetch time
				_vm.UpdateLoopGate(); // the gate's "downloaded" bar counts these slots
				_vm.RefreshSegmentFill(); // ...and the dot-matrix scrubber's dots fill their download half
				Services.RadarDiagnostics.RegisterFrameSource(index, "archive", FrameCacheFile(volume), volume.VolumeTime);
				if (_vm._isMapReady)
				{
					await _vm._mapService.AddRadarFrameAsync(volume.LocalUrl, index);
				}
				return true;
			}
			catch (OperationCanceledException)
			{
				// Selection changed; stop.
			}
			catch (Exception ex)
			{
				// Skip a bad frame; the rest of the loop still loads.
				Services.RadarDiagnostics.Log("vm", "frame.fail", ("idx", index), ("error", ex.Message));
			}
			return false;
		}

		// Drops back to the base tilt without triggering a reload (the caller is already loading).
		// Important: `absent` is the tilt that turned out not to be in the volume - it is recorded so the UI can
		// SAY SO (RadarViewModel.TiltUnavailableNotice). This is the ONE seam all three fallback sites
		// converge on, which is why the notice lives here rather than being set three times.
		private void SetTiltToBase(float? absent = null)
		{
			_vm._selectedTiltAngle = null;
			_vm._radarTiltIndex = 0;
			_vm.SetTiltUnavailable(absent);
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.RadarTiltIndex));
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.SelectedTiltLabel));
		}

		// How many archive volumes to download + extract concurrently during backfill. The per-frame cost is
		// network + bzip2 extraction. 6 for the LIVE loop: it's ~10 frames AND its backfill now overlaps the
		// ~8-stream live-chunk fetch, so 6+8~14 streams already fills the link (18+ measured as a regression).
		private const int MaxParallelBackfill = 6;
		// Higher cap for a REPLAY backfill: no live fetch competes, and a long window is many frames (a 3 h
		// event ~ 36), so more parallel S3 streams cut the bulk download. 12 measured ~2x the aggregate
		// throughput of 6 on a home link; beyond ~12-14 it plateaus/regresses (single-stream S3 tail + the
		// bzip2 extract is only ~0.3 s/frame, so download - not CPU - is what parallelism helps here).
		private const int MaxParallelReplayBackfill = 12;

		// Loads a run of frames [startInclusive, endExclusive) with BOUNDED PARALLELISM. The per-frame
		// cost is a network download + bzip2 tilt extraction (both off the UI thread), so overlapping
		// them cuts a ~10-frame backfill from tens of seconds to a few. Concurrency is safe: each frame
		// writes its own index and caches to its own file; only the light AddRadarFrameAsync posts
		// resume on the UI thread (WebView2 is UI-affine), which serializes them naturally. Runs under
		// the caller's _loopGate, so no live poll can interleave.
		// `skipIndex` omits one already-loaded frame from the run (the tilt re-cut paints the frame under the
		// playhead first, then backfills the rest around it) - re-issuing it would decode it twice and
		// double-count it toward _readyCount.
		// Returns how many frames actually loaded - the tilt re-cut uses it to detect a tilt the VCP promised
		// but no volume carries (every frame extracts to null) when it had no single-frame probe to learn it
		// from. Existing callers ignore it.
		private async Task<int> BackfillFramesAsync(RadarSite site, IReadOnlyList<string> keys, int startInclusive, int endExclusive, CancellationToken ct, int maxParallel = MaxParallelBackfill, int skipIndex = -1)
		{
			var loaded = 0;
			using var gate = new SemaphoreSlim(maxParallel);
			var tasks = new List<Task>();
			for (var i = startInclusive; i < endExclusive && !ct.IsCancellationRequested; i++)
			{
				if (i == skipIndex)
				{
					continue;
				}
				try
				{
					await gate.WaitAsync(ct); // cap frames in flight
				}
				catch (OperationCanceledException)
				{
					break;
				}
				var index = i;
				tasks.Add(BackfillOneAsync(index));
			}
			await Task.WhenAll(tasks);
			return loaded;

			async Task BackfillOneAsync(int index)
			{
				try
				{
					if (await EnsureAndAddFrameAsync(site, keys, index, ct))
					{
						Interlocked.Increment(ref loaded);
					}
				}
				finally
				{
					gate.Release();
				}
			}
		}

		/// <summary>Called by the view when a radar site marker is clicked (toggles selection).</summary>
		public void OnRadarSiteClicked(string? id)
		{
			if (string.IsNullOrEmpty(id))
			{
				return;
			}

			var option = _vm.RadarOptions.FirstOrDefault(o => o.Site?.Id == id);
			if (option is null)
			{
				return;
			}

			// Clicking the already-selected site clears it; otherwise select it.
			var toggleOff = ReferenceEquals(option, _vm._selectedRadarOption);
			Diag($"siteClick id={id} toggleOff={toggleOff}"); // trace: a spurious reload should show a click here (or NOT)
			_vm.SelectedRadarOption = toggleOff ? _vm.RadarOptions[0] : option;
		}

		/// <summary>Called by the view when the WebView reports a loop frame finished decoding.</summary>
		public void OnRadarFrameReady(int index, bool hasData)
		{
			// Drop frame-ready events that arrive before this selection's loop has begun - they're
			// stale leftovers from the previous site draining through the worker (see _loopRenderBegun).
			if (!_vm._loopRenderBegun)
			{
				return;
			}

			// Complete a DEFERRED live append: the freshest frame we kicked off has now decoded, so grow the
			// loop + promote the display in ONE motion (this must run BEFORE the Segments[index] access below
			// so the new cell exists to be marked decoded -> it appears filled immediately). See
			// ApplyLiveFrameAsync / CompleteLiveAppend.
			if (_vm._pendingLiveAppend is { } pendingLive && !_vm._hasLiveFrame && index == _vm._archiveCount)
			{
				CompleteLiveAppend(pendingLive);
			}

			// Complete a DEFERRED in-place live UPDATE: the freshest live volume we re-decoded into the
			// existing live slot has landed, so swap the readout + fire the sweep now (in sync with the new
			// returns) instead of ~3-6 s early on the poll path. Mutually exclusive with the append above
			// (that path runs only when there's no live frame yet; this one only when the slot exists).
			if (_vm._pendingLiveUpdate is { } pendingUpdate && index == _vm._archiveCount)
			{
				CompleteLiveUpdate(pendingUpdate);
			}

			_vm._readyCount++;
			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.IsTransportEnabled)); // PastCast enables the transport at a low refl count
			if (index >= 0 && index < _vm.Segments.Count)
			{
				// Mark decoded, then recompute displayed readiness for ALL cells: velocity still needs its
				// dealiased geometry (so a decoded cell may stay "loading" until the build reaches it), AND
				// Rule 2's left-to-right reveal gate depends on the whole run, not just this index.
				_vm.Segments[index].IsDecoded = true;
				_vm.Segments[index].HasNoData = !hasData; // never fills - the holding gate counts it settled
				_vm.RefreshSegmentReadiness();
			}
			Services.RadarDiagnostics.FrameReady(index, hasData, _vm._readyCount, _vm._frameCount);

			// First-frame timing: the moment the first frame of this click is decoded + shown.
			if (!_vm._initialLoadDone && _vm._firstFrameElapsed is null && _vm._loopClickAt is { } click)
			{
				_vm._firstFrameElapsed = DateTimeOffset.UtcNow - click;
				Services.RadarDiagnostics.Timing("first", _vm._firstFrameElapsed.Value.TotalSeconds);
				Services.FirstPaintTrace.FirstPicture(); // log only
				_vm.RaiseRadarReadout();
				_vm.RaiseFirstFrameShown();
			}
			_vm.NoteSiteLoadFrameReady(index); // the activity band's "on screen" (the newest frame only)

			_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
			if (_vm.AllFramesSettled())
			{
				_vm.IsLoopReady = true;
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
			}

			MaybeRecordAllFramesLoaded();
		}

		// Records the "all frames loaded + rendered" timing once, after the initial load has
		// settled on its final frame count (so the live frame is included) and every frame has
		// reported ready. Frozen by _initialLoadDone so later live refreshes don't overwrite it.
		private void MaybeRecordAllFramesLoaded()
		{
			if (_vm._initialLoadDone || _vm._loadInProgress || _vm._frameCount == 0 || !_vm.AllFramesSettled())
			{
				return;
			}
			if (_vm._loopClickAt is { } click)
			{
				_vm._allFramesElapsed = DateTimeOffset.UtcNow - click;
				Services.RadarDiagnostics.Timing("all", _vm._allFramesElapsed.Value.TotalSeconds);
				_vm.RaiseRadarReadout();
			}
			_vm._initialLoadDone = true;
		}

		// Advances the loop while playing + ready (~0.5s/frame, with a brief dwell on newest).
		private async Task RunPlaybackAsync(CancellationToken ct)
		{
			try
			{
				var dwell = 0;
				while (!ct.IsCancellationRequested)
				{
					// Variable per-frame delay so the playback-speed combo applies immediately.
					await Task.Delay(_vm.PlaybackIntervalMs, ct);
					if (!_vm._isPlaying || !_vm._isLoopReady || _vm._frameCount == 0)
					{
						continue;
					}

					// Pause a couple of ticks on the newest frame before looping back.
					if (_vm._currentFrameIndex >= _vm._frameCount - 1 && dwell < 2)
					{
						dwell++;
						continue;
					}

					// Hold at the built frontier: don't advance onto a frame whose velocity is still being
					// dealiased in the background (that would flash blank / stall ~1.5 s mid-playback). The
					// upgrade queue builds forward from the playhead, so playback resumes on its own as each
					// next frame becomes ready. Reflectivity/CC are always ready, so this never holds there.
					var next = (_vm._currentFrameIndex + 1) % _vm._frameCount;
					// A scan the archive lacks is passed over, never held at (it would hold forever).
					for (var hop = 0; hop < _vm._frameCount && _vm.IsMissingFrame(next); hop++) next = (next + 1) % _vm._frameCount;
					if (!_vm.IsFrameDisplayReady(next))
					{
						continue;
					}

					dwell = 0;
					_vm.CurrentFrameIndex = next;
				}
			}
			catch (OperationCanceledException)
			{
				// Selection changed or app shutting down.
			}
		}

		// Every ~5 min, if a newer volume exists, reloads the loop (keeps the hour current).
		private async Task RunRefreshAsync(RadarSite site, CancellationToken ct)
		{
			try
			{
				using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
				while (await timer.WaitForNextTickAsync(ct))
				{
					if (!ReferenceEquals(_vm._selectedRadarOption?.Site, site))
					{
						return;
					}

					// Important: Same rule as the live poll: an HttpClient timeout is a TaskCanceledException, and a tick that fails
					// any way must not end the loop - only our own token's cancel does. The next tick tries again.
					try
					{
						var keys = await _vm._radarService.GetRecentKeysAsync(site, _vm.LoopLength, ct);
						if (keys.Count > 0 && keys[keys.Count - 1] != _vm._loadedNewestKey)
						{
							Services.RadarDiagnostics.Log("vm", "refresh.archive", ("newKey", keys[^1]), ("oldKey", _vm._loadedNewestKey));
							// Predictive prefetch: pull the new volume's .V06 to disk FIRST, OFF the loop's
							// critical path (no _loopGate, no loop-state changes) - so the download (the slow
							// part) happens while the loop stays fully live, and the incremental fold-in below
							// is decode-only (its EnsureCachedAsync becomes an instant disk hit). Without this,
							// the fold ran the download while HOLDING _loopGate, stalling the live-frame poll.
							var frames = await LiveFrameKeysAsync(site, keys, ct); // the new volume's rescans are frames too
							var fetched = await PrefetchArchiveFramesAsync(site, frames, ct);
							// Incrementally fold in the new volume (reuse the unchanged decoded frames, no
							// layer teardown) instead of a full rebuild - that rebuild blanked the radar for
							// ~1.5-6 s and flashed a stale archive frame every 5 min.
							await ReloadLoopIncrementalAsync(site, frames, ct, fetched);
						}
					}
					catch (Exception ex) when (!ct.IsCancellationRequested)
					{
						Services.RadarDiagnostics.Log("vm", "refresh.fail", ("lvl", "warn"), ("error", ex.Message));
					}
				}
			}
			catch (OperationCanceledException)
			{
				// Selection changed or app shutting down.
			}
		}

		// Folds a newly-arrived archive volume into the loop WITHOUT a teardown: it diffs the new key
		// list against the loaded one, reindexes (in JS) the frames whose volumes are unchanged so
		// their decoded geometry is reused, and decodes only the genuinely-new volume(s). The live
		// frame is carried over too. Because the layer is never removed and the on-screen frame stays
		// up, the periodic reload no longer blanks the radar or flashes a stale archive frame.
		// Serialized under _loopGate against the live poll, like the full load.
		// `fetched` = the prefetch's volume per new frame key: its REAL scan time (a rescan frame's key only names its
		// volume start, and the live-slot retirement below must compare scans, not volumes) and its archive URL.
		private async Task ReloadLoopIncrementalAsync(RadarSite site, IReadOnlyList<string> newKeys, CancellationToken ct,
			IReadOnlyDictionary<string, Models.RadarVolume>? fetched = null)
		{
			fetched ??= new Dictionary<string, Models.RadarVolume>();
			try
			{
				await _vm._loopGate.WaitAsync(ct);
			}
			catch (OperationCanceledException)
			{
				return;
			}

			try
			{
				if (newKeys.Count == 0 || !ReferenceEquals(_vm._selectedRadarOption?.Site, site))
				{
					return;
				}

				var oldKeys = _vm._loadedKeys;
				var oldFrameTimes = _vm._frameTimes;
				var oldFrameModes = _vm._frameModes;
				var oldReady = new bool[_vm.Segments.Count]; // reused frames keep their DECODE state (relit per product)
				for (var i = 0; i < oldReady.Length; i++) oldReady[i] = _vm.Segments[i].IsDecoded;
				var oldArchiveCount = _vm._archiveCount;
				var oldFrameCount = _vm._frameCount;
				var hadLive = _vm._hasLiveFrame;
				var oldCurrent = _vm._currentFrameIndex;
				var wasNewest = oldCurrent == oldFrameCount - 1; // user following the latest frame

				// First old index for each archive key (the loop has no duplicate volumes in practice).
				var oldIndexByKey = new Dictionary<string, int>(oldArchiveCount);
				for (var i = 0; i < _vm._loadedKeys.Length && i < oldArchiveCount; i++)
				{
					oldIndexByKey.TryAdd(_vm._loadedKeys[i], i);
				}

				var newArchiveCount = newKeys.Count;

				// The live slot survives the fold-in only while it's still STRICTLY newer than the archive newest -
				// ApplyLiveFrameAsync's append rule. The volume that lands here is usually the very one the live
				// frame was cut from (the chunks volume finished, then reached the archive), so carrying it blindly
				// left the last two cells the SAME scan until the next volume's first sweep completed (~2 min on a
				// clear-air VCP, 2026-10-07). A SAILS re-scan is later than its volume's start, so it stays.
				var oldLiveTime = _vm._liveFrame?.VolumeTime
					?? (hadLive && oldArchiveCount < oldFrameTimes.Length ? oldFrameTimes[oldArchiveCount] : null);
				// Is a chunks scan (the live slot, a held frame) BEYOND what the archive now holds - carried after it - or
				// covered by it (HeldFrameMatch.BeyondArchive has the rule and the KTLH duplicate it prevents)? The archive
				// newest's REAL time: the prefetch's, the reused frame's, or a pass-1 key's own stamp (which IS its scan);
				// a rescan with none is unknown - then the live schedule's volume starts decide.
				var newestKnown = fetched.TryGetValue(newKeys[^1], out var newestVolume) ? newestVolume.VolumeTime
					: oldIndexByKey.TryGetValue(newKeys[^1], out var newestOld) && newestOld < oldFrameTimes.Length ? oldFrameTimes[newestOld]
					: RadarFrameKey.Pass(newKeys[^1]) == 1 ? Services.Level2RadarService.ParseVolumeTime(newKeys[^1])
					: null;
				var schedule = _vm._radarService.LiveSchedule is { } s && s.SiteId == site.Id ? s : null;
				var beyondArchive = HeldFrameMatch.BeyondArchive(newestKnown,
					Services.Level2RadarService.ParseVolumeTime(RadarFrameKey.VolumeKey(newKeys[^1])),
					new[] { schedule?.PreviousVolumeStart, schedule?.VolumeStart }, SameScanSlack, LiveIsNewer);
				// The retired slot's placeholder (below) only needs a best guess.
				var newestArchiveTime = newestKnown ?? Services.Level2RadarService.ParseVolumeTime(newKeys[^1]);
				var carryLive = hadLive && (oldLiveTime is not { } lt || beyondArchive(lt));

				// HELD live frames (TryHoldLiveSlot): chunks scans in the old archive range. One BEYOND the archive is
				// CARRIED after it (the live slot's own rule); the rest are matched to their archive twin below or dropped
				// (the archive now covers that time).
				var held = new List<(int Index, DateTimeOffset Time)>();
				for (var i = 0; i < oldKeys.Length && i < oldArchiveCount && i < oldFrameTimes.Length; i++)
				{
					if (RadarFrameKey.IsHeld(oldKeys[i]) && oldFrameTimes[i] is { } heldTime) held.Add((i, heldTime));
				}
				var carriedHeld = held.Where(h => beyondArchive(h.Time)).ToList();
				var archiveTotal = newArchiveCount + carriedHeld.Count; // the live slot's new index

				var newFrameCount = archiveTotal + (carryLive ? 1 : 0);
				var newTimes = new DateTimeOffset?[newFrameCount];
				var newModes = new string?[newFrameCount];       // scan mode, reused in lockstep with times
				var newReady = new bool[newFrameCount];           // lit scrubber cells, reused in lockstep
				var mapping = new List<int[]>(newFrameCount);     // [fromIndex, toIndex] reuses
				var newIndices = new List<int>();                  // new archive slots needing decode
				var rebind = new Dictionary<int, Models.RadarVolume>(); // new index -> the archive volume a reused chunks scan IS

				void Reuse(int from, int to)
				{
					mapping.Add(new[] { from, to });
					newTimes[to] = oldFrameTimes[from];
					if (from < oldFrameModes.Length) newModes[to] = oldFrameModes[from];
					if (from < oldReady.Length) newReady[to] = oldReady[from];
				}

				for (var j = 0; j < newArchiveCount; j++)
				{
					if (oldIndexByKey.TryGetValue(newKeys[j], out var oi) && oi < oldFrameTimes.Length)
					{
						Reuse(oi, j);
					}
					else
					{
						newIndices.Add(j); // brand-new volume -> decode
					}
				}

				// The new archive frames that ARE scans already on screen - the held frames, and a live slot this fold-in
				// retires - take that picture with NO download and NO decode (matched by real scan time; only decoded
				// pictures qualify). The page re-points each at its archive file (rebind), so a later upgrade (dual-pol,
				// a product switch) reads a file that stays, not the pruned live one. Unmatched frames decode as before.
				var candidates = held.Where(h => !carriedHeld.Contains(h) && h.Index < oldReady.Length && oldReady[h.Index]).ToList();
				if (hadLive && !carryLive && oldArchiveCount < oldFrameTimes.Length && oldFrameTimes[oldArchiveCount] is { } retiring
					&& oldArchiveCount < oldReady.Length && oldReady[oldArchiveCount])
				{
					candidates.Add((oldArchiveCount, retiring));
				}
				var arrivals = newIndices
					.Select(j => (j, fetched.TryGetValue(newKeys[j], out var v) ? v.VolumeTime : (DateTimeOffset?)null))
					.ToList();
				var matched = HeldFrameMatch.Match(candidates, arrivals, SameScanSlack);
				foreach (var (from, to) in matched)
				{
					Reuse(from, to);
					rebind[to] = fetched[newKeys[to]];
					newIndices.Remove(to);
				}
				var liveMatched = hadLive && matched.Any(m => m.Old == oldArchiveCount);

				// Held scans still newer than the archive keep their place after it, oldest first.
				for (var k = 0; k < carriedHeld.Count; k++)
				{
					Reuse(carriedHeld[k].Index, newArchiveCount + k);
				}

				// The live (chunks) frame persists across an archive reload - carry it to the new top.
				if (carryLive && oldArchiveCount < oldFrameTimes.Length)
				{
					Reuse(oldArchiveCount, archiveTotal);
				}
				else if (hadLive && !liveMatched && newIndices.Count > 0 && newIndices[^1] == newArchiveCount - 1
					&& oldArchiveCount < oldFrameTimes.Length && oldFrameTimes[oldArchiveCount] is { } retired
					&& newestArchiveTime is { } newest && (retired - newest).Duration() <= SameScanSlack)
				{
					// Retired live slot = the same scan as the new archive newest, but the match above couldn't prove it
					// (no prefetched time): lend its decoded picture to that slot as a PLACEHOLDER (still decoded below,
					// which replaces it in place, as a live update does). Without it the display fell back one frame and
					// the newest cell blinked empty for the decode.
					Reuse(oldArchiveCount, newArchiveCount - 1);
				}

				// Where the displayed frame lands after the reindex (so we can keep it on screen).
				var newCurrent = -1;
				foreach (var m in mapping)
				{
					if (m[0] == oldCurrent) { newCurrent = m[1]; break; }
				}

				// Commit VM state. Don't touch IsLoopReady: most frames are already decoded, so the
				// loop stays "ready" (scrubber/playback uninterrupted). _readyCount = reused count;
				// the new frames bring it back up to newFrameCount as they decode.
				_vm._loadedKeys = newKeys.Concat(carriedHeld.Select(h => oldKeys[h.Index])).ToArray();
				_vm._loadedNewestKey = RadarFrameKey.VolumeKey(newKeys[^1]); // the archive's newest - never a held key
				_vm._archiveCount = archiveTotal;
				_vm._frameCount = newFrameCount;
				if (_vm._pendingLiveAppend is not null)
				{
					// The remap below bumps the page's loop token, which DROPS that append's decode - its frame-ready will
					// never come. Forget it so the next poll re-appends the scan (AppendLiveFrameAsync skips a pending one).
					_vm._pendingLiveAppend = null;
					_vm.AnnounceLiveDropped();
				}
				if (hadLive && !carryLive)
				{
					// Back to "no live slot": the next poll re-appends once a sweep is newer than the archive.
					_vm._hasLiveFrame = false;
					_vm._liveFrame = null;
					_vm._pendingLiveUpdate = null;
					_vm.AnnounceLiveDropped(); // a poll or new frame the slot is announcing will never finish
				}
				_vm._frameTimes = newTimes;
				_vm._frameModes = newModes;
				_vm._firstPaintIndex = newFrameCount - 1; // a refresh folds new volumes in at the newest end
				_vm.RebuildSegments(newFrameCount, newReady); // reindex scrubber cells; reused frames stay lit
				_vm._readyCount = mapping.Count;
				_vm._currentFrameIndex = wasNewest ? newFrameCount - 1
					: newCurrent >= 0 ? newCurrent
					: newFrameCount - 1;

				Services.RadarDiagnostics.Log("vm", "refresh.incremental",
					("reused", mapping.Count), ("new", newIndices.Count),
					("frames", newFrameCount), ("newest", newKeys[^1]), ("liveRetired", hadLive && !carryLive),
					("held", held.Count), ("heldReused", matched.Count), ("heldCarried", carriedHeld.Count));
				// Reused frames were reindexed in place (no re-decode), so RegisterFrameSource never fired
				// for them - re-map the diagnostics records in lockstep so the report's per-frame table and
				// whole-loop-age stat track the slid window instead of showing the load-time frames forever.
				Services.RadarDiagnostics.Reindex(mapping);
				foreach (var (index, volume) in rebind)
				{
					Services.RadarDiagnostics.RegisterFrameSource(index, "archive", FrameCacheFile(volume), volume.VolumeTime);
				}

				if (_vm._isMapReady)
				{
					// [from, to] or [from, to, url]: a url re-points a reused chunks scan at its archive file (see rebind).
					var mappingJson = System.Text.Json.JsonSerializer.Serialize(mapping.Select(m =>
						rebind.TryGetValue(m[1], out var v) ? new object[] { m[0], m[1], v.LocalUrl } : new object[] { m[0], m[1] }));
					await _vm._mapService.RemapRadarFramesAsync(newFrameCount, mappingJson);
					// Target the desired frame: if undecoded (a just-arrived newest), JS records it as
					// pending and keeps the current frame on screen until it decodes (no blank).
					await _vm._mapService.ShowRadarFrameAsync(_vm._currentFrameIndex);
					// Live loop advanced -> track the motion to the new newest (Rule 5: still ONE per loop,
					// just following "now"). gateToDoppler: on the periodic reload, only RECOMPUTE while SRV/
					// velocity is actually in view - browsing reflectivity keeps the pre-warmed motion and skips
					// the per-reload whole-loop SRV re-warm (the churn). First paint already computed it eagerly.
					_vm._motionRefKey = RadarFrameKey.VolumeKey(newKeys[^1]);
					_vm.RequestAutoStormMotion(gateToDoppler: true);
				}

				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.MaxFrameIndex));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameIndex));
				_vm.RaisePropertyChangedFor(nameof(RadarViewModel.CurrentFrameTimeText));
				_vm.RaiseRadarReadout();

				// Decode only the genuinely-new volumes (newest-first so the top updates first).
				for (var k = newIndices.Count - 1; k >= 0 && !ct.IsCancellationRequested; k--)
				{
					await EnsureAndAddFrameAsync(site, newKeys, newIndices[k], ct);
				}
			}
			finally
			{
				_vm._loopGate.Release();
			}
		}

		// Predictive prefetch: warm the on-disk .V06 cache for the volumes a reload is about to fold in,
		// WITHOUT _loopGate and WITHOUT touching loop state - so the download happens with the loop fully
		// live, and the subsequent ReloadLoopIncrementalAsync only decodes (EnsureCachedAsync then returns
		// the already-cached file instantly). Bounded parallelism like the backfill; already-cached keys
		// are a cheap File.Exists no-op inside EnsureCachedAsync, and every failure is per-frame + non-fatal
		// (the fold-in will just download that one itself, as before).
		// Returns each fetched frame's volume: its real scan time (a rescan's is later than its volume key says) and URL.
		private async Task<Dictionary<string, Models.RadarVolume>> PrefetchArchiveFramesAsync(RadarSite site, IReadOnlyList<string> newKeys, CancellationToken ct)
		{
			var times = new Dictionary<string, Models.RadarVolume>(StringComparer.Ordinal);
			var loaded = new HashSet<string>(_vm._loadedKeys, StringComparer.Ordinal);
			var toPrefetch = newKeys.Where(k => !loaded.Contains(k)).ToList();
			if (toPrefetch.Count == 0)
			{
				return times;
			}

			using var gate = new SemaphoreSlim(MaxParallelBackfill);
			var tasks = toPrefetch.Select(async key =>
			{
				try
				{
					await gate.WaitAsync(ct);
				}
				catch (OperationCanceledException)
				{
					return;
				}
				try
				{
					if (await _vm._radarService.EnsureCachedAsync(site, key, _vm._selectedTiltAngle, cancellationToken: ct) is { } v)
					{
						lock (times) times[key] = v;
					}
				}
				catch (OperationCanceledException)
				{
					// Selection changed; stop.
				}
				catch (Exception ex)
				{
					Services.RadarDiagnostics.Log("vm", "prefetch.fail", ("key", key), ("error", ex.Message));
				}
				finally
				{
					gate.Release();
				}
			});
			await Task.WhenAll(tasks);
			Services.RadarDiagnostics.Log("vm", "prefetch", ("count", toPrefetch.Count), ("newest", newKeys[^1]));
			return times;
		}

		// NowCast's frame list: every 0.5 deg pass of the recent volumes (SAILS / MRLE rescans are frames), and the loop length
		// is a FRAME count - the newest N scans, the span shrinking as the radar scans faster (AWIPS's frame count). A
		// higher tilt has one cut per volume, so it keeps the volume keys. The counts are an 8 KB read per new volume.
		private async Task<IReadOnlyList<string>> LiveFrameKeysAsync(RadarSite site, IReadOnlyList<string> volumeKeys, CancellationToken ct)
		{
			if (_vm._selectedTiltAngle is not null || volumeKeys.Count == 0)
			{
				return volumeKeys;
			}
			var passes = await _vm._radarService.GetBasePassCountsAsync(site, volumeKeys, ct) ?? new Dictionary<string, int>();
			var frames = RadarFrameKey.Expand(volumeKeys, passes);
			var length = Math.Max(volumeKeys.Count, _vm.LoopLength);
			var chosen = frames.Count > length ? frames.GetRange(frames.Count - length, length) : frames;
			// Only volumes whose rescans are frames here download whole (see ILevel2RadarService.NoteLoopFrames).
			_vm._radarService.NoteLoopFrames(chosen);
			return chosen;
		}

		// Pulls the freshest chunks-bucket frame and (when newer) updates the trailing live slot
		// in place - or appends one if the loop didn't have a live frame yet - keeping the newest
		// frame ~1-2 min old between the slower (~5 min) archive reloads. Polls fast until the
		// first live frame lands (LiveFrameRetrySeconds), then settles to LiveFrameRefreshSeconds.
		private async Task RunLiveFrameRefreshAsync(RadarSite site, CancellationToken ct)
		{
			try
			{
				while (true)
				{
					double wait;
					// REGIME-AWARE (AppSettings.RegimeAwarePolling, docs/regime-aware-polling.md): wait until the next
					// frame of the watched tilt should be in the bucket, per the live volume's own plan. It re-plans from
					// NOW after every poll, so its wait is already relative to the last poll.
					// Important: NOT gated on _hasLiveFrame: an archive reload that catches up to the live frame RETIRES the slot
					// (liveRetired), and gating here dropped the next frame onto the blind 20 s retry - ~10 s late on about
					// one frame in five (live-poll-timing.jsonl, 2026-10-08). The plan is still valid without a live slot.
					if (_vm.PlanNextLiveCheck(site.Id, DateTimeOffset.UtcNow) is { } planned)
					{
						wait = planned;
					}
					else
					{
						var interval = _vm._hasLiveFrame || _vm._pendingLiveAppend is not null ? _vm.RefreshIntervalSeconds : RadarViewModel.LiveFrameRetrySeconds;
						// Schedule relative to the LAST poll, whoever ran it - an archive reload runs its
						// own inline live poll (LoadLoopCoreAsync -> RefreshLiveFrameAsync), so anchoring on
						// _lastLivePollAt pushes this timer out instead of double-fetching ~3s later.
						var sinceLast = _vm._lastLivePollAt is { } last ? (DateTimeOffset.Now - last).TotalSeconds : interval;
						wait = Math.Max(1.0, interval - sinceLast);
					}
					_vm._livePollCycleStart = DateTimeOffset.Now;
					_vm._nextLivePollAt = _vm._livePollCycleStart.Value.AddSeconds(wait);
					_vm.RaisePropertyChangedFor(nameof(RadarViewModel.RadarNextFrameProgress)); // reset the bar at the cycle start
					var pollBeforeWait = _vm._lastLivePollAt;
					await Task.Delay(TimeSpan.FromSeconds(wait), ct);

					if (!ReferenceEquals(_vm._selectedRadarOption?.Site, site))
					{
						return;
					}

					// If a poll snuck in during our wait (e.g. a reload's inline poll), don't double
					// up - loop to recompute the next deadline from that poll instead.
					if (_vm._lastLivePollAt != pollBeforeWait)
					{
						continue;
					}

					// Gate against a concurrent archive (re)load mutating the same frame state.
					await _vm._loopGate.WaitAsync(ct);
					try
					{
						if (ReferenceEquals(_vm._selectedRadarOption?.Site, site))
						{
							await RefreshLiveFrameAsync(site, ct);
						}
					}
					// Important: A poll that FAILS must never end the loop - nothing restarts it (the bar sat on "Next check in 0:00"
					// all night). Only our own token's cancel leaves; anything else is logged and the next poll runs.
					catch (Exception ex) when (!ct.IsCancellationRequested)
					{
						Services.RadarDiagnostics.Log("vm", "live.poll.fail", ("lvl", "warn"), ("error", ex.Message));
					}
					finally
					{
						_vm._loopGate.Release();
					}
				}
			}
			catch (OperationCanceledException)
			{
				// Selection changed or app shutting down.
			}
		}
			}
	}
}
