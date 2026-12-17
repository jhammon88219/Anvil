using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>Freshness of a radar site's newest frame, driving the card's status dot.</summary>
	public enum RadarFreshness
	{
		/// <summary>No loop / not yet ready.</summary>
		None,
		/// <summary>Newest frame within ~12 min - current.</summary>
		Live,
		/// <summary>~12-30 min old.</summary>
		Recent,
		/// <summary>Over ~30 min old - the site looks stale/offline.</summary>
		Stale
	}

	/// <summary>
	/// View model for the radar subsystem: site selection + on-map markers, the animation loop
	/// (live + past-event replay), the near-real-time live frame, the radar card,
	/// color-scale legend, and the inspector. Extracted from MapViewModel; the transport-bar
	/// section controls bind slices of this. Drives the map through <see cref="IMapService"/>.
	/// </summary>
	public sealed partial class RadarViewModel : ObservableObject
	{
		private readonly IMapService _mapService;
		private readonly IRadarSiteProvider _radarSiteProvider;
		private readonly ILevel2RadarService _radarService;
		private readonly ISettingsService _settings;   // persisted app settings (the three site-marker toggles, ...)

		// The loop engine (site load, live poll, playback, refresh, incremental reload, past-event replay).
		// Extracted into its own collaborator class (RadarLoopEngine.cs); this VM owns the bindable
		// frame-state + presentation and delegates the loop lifecycle to it. Built in the ctor.
		private readonly RadarLoopEngine _engine;

		// The higher tilts the panes show, beside the loop (which is always the base tilt's). See the Tilt region.
		private readonly RadarTiltLoader _tilts;

		// Bridges the nested engine to the base ObservableObject's protected OnPropertyChanged.
		internal void RaisePropertyChangedFor(string propertyName) => OnPropertyChanged(propertyName);

		// Appends one free-form radar diagnostic note (incidental lines; high-value events use the typed
		// RadarDiagnostics methods). Mirrors the engine's own Diag helper for the VM-side callers.
		private static void Diag(string message) => Services.RadarDiagnostics.Log("vm", "note", ("msg", message));

		// Public loop API: thin forwarders onto the engine (the loop logic lives in RadarLoopEngine).
		// Kept on the VM because the view/router bind these names (WebMessageRouter, PastEventInput).

		/// <summary>Called by the view when a radar site marker is clicked (toggles selection).</summary>
		public void OnRadarSiteClicked(string? id) => _engine.OnRadarSiteClicked(id);

		/// <summary>Called by the view when the WebView reports a loop frame finished decoding.</summary>
		public void OnRadarFrameReady(int index, bool hasData)
		{
			_engine.OnRadarFrameReady(index, hasData);
			_tilts.Sync();
		}

		/// <summary>Hard reset of the current loop: cancels the in-flight load and reloads from scratch.</summary>
		public void ResetRadarLoop() => _engine.ResetRadarLoop();

		/// <summary>The bar's refresh button: poll the live (chunks) frame NOW instead of waiting for the timer.
		/// Debounced - ignored while a check is running and until <see cref="ForceLiveCheckCooldown"/> has passed
		/// since the press, so a double-click or a hammered button is one fetch. The button's IsEnabled binds
		/// <see cref="CanForceLiveCheck"/>, which is the visible cooldown.</summary>
		public async Task ForceLiveFrameCheckAsync()
		{
			if (!CanForceLiveCheck) return;
			_forceLiveBusy = true;
			OnPropertyChanged(nameof(CanForceLiveCheck));
			var pressedAt = DateTimeOffset.UtcNow;
			try
			{
				await _engine.ForceLiveFrameCheckAsync();
				var left = ForceLiveCheckCooldown - (DateTimeOffset.UtcNow - pressedAt);
				if (left > TimeSpan.Zero) await Task.Delay(left);
			}
			finally
			{
				_forceLiveBusy = false;
				OnPropertyChanged(nameof(CanForceLiveCheck));
			}
		}

		/// <summary>True when the refresh button can fire: a LIVE site is selected and no check is in its
		/// run-or-cooldown window. Re-raised by RaiseRadarReadout (selection changes + the 1 s tick).</summary>
		public bool CanForceLiveCheck => !_forceLiveBusy && !IsPastEventMode && _selectedRadarOption?.Site is not null;

		private static readonly TimeSpan ForceLiveCheckCooldown = TimeSpan.FromSeconds(2);
		private bool _forceLiveBusy;

		/// <summary>Loads the historical loop for the selected site over the chosen window (the Load button).</summary>
		public Task<bool> LoadSelectedPastEventAsync() => _engine.LoadSelectedPastEventAsync();

		// Readiness guard: radar commands only run once the map page has reported 'mapReady'
		// (set by OnMapsReadyAsync, called from MapViewModel.OnMapsReadyAsync).
		private bool _isMapReady;

		// Selected radar site option ("None" clears the layer) + radar layer opacity.
		private RadarOption? _selectedRadarOption;
		private double _radarOpacity = 0.80;
		private bool _showRadarLayer = true;

		// ShowNexradSites / ShowResearchRadars / ShowTdwrs are PERSISTED - backed by _settings.Settings, not local fields.

		// Radar loop state. The loop is a sequence of recent volumes (newest last).
		// _frameTimes[i] is set as each frame's volume caches; _readyCount tracks how many
		// have decoded in the WebView; _loadedNewestKey detects a new volume on refresh.
		// _loopCts cancels the load + auto-refresh + playback for the current selection.
		// Loop length (frame count) - user-selectable in the Radar Loop tool window via discrete
		// presets (so each change rebuilds the loop at most once). Capped at 30: memory + initial
		// decode cost grow with length, though steady-state stays cheap via the incremental reload.
		private static readonly int[] LoopLengthByIndex = { 6, 10, 15, 20, 25, 30 };
		private int _loopLengthIndex = 1; // default 10 frames
		private int LoopLength => LoopLengthByIndex[Math.Clamp(_loopLengthIndex, 0, LoopLengthByIndex.Length - 1)];
		private DateTimeOffset?[] _frameTimes = Array.Empty<DateTimeOffset?>();
		// Per-frame scan mode ("VCP 212, precip"), parallel to _frameTimes. Populated for every
		// frame (archive via EnsureCachedAsync, live via the poll) but only SHOWN in replay, where
		// there's no live poll to drive the single _liveModeText. null = unknown for that frame.
		private string?[] _frameModes = Array.Empty<string?>();
		// -- The kinds of "ready" (one frame, four questions; docs/radar-loop-flow.md) --
		//   DECODED      Segments[i].IsDecoded - reflectivity landed in the page (counted by _readyCount; all of them
		//                = IsLoopReady, the DECODE count, nothing about velocity).
		//   FILL-READY   IsFrameFillReady - decoded AND fill-built (refl + velocity, + visible dual-pol; never SRV,
		//                "Duo fills, Trio completes"). Lights the scrubber cell, left to right (Rule 2).
		//   ACTIVE-READY IsFrameDisplayReady - every visible pane's product built. Playback's frontier: it won't
		//                advance onto a frame a pane would draw blank.
		//   BUILT        IsFrameBuiltForGate - fill-built or no data, NOT left-to-right. The loading screen's count.
		private int _frameCount;
		private int _readyCount;
		private int _currentFrameIndex;
		// The one frame painted first (Rule 1): the newest in NowCast, the oldest in PastCast. It's shown
		// the instant it decodes, exempt from the left-to-right reveal gate (see RefreshSegmentReadiness).
		private int _firstPaintIndex;

		/// <summary>One cell per loop frame for the segmented scrubber; each <see cref="RadarFrameSegment.IsReady"/>
		/// flips true as that frame decodes (see <see cref="OnRadarFrameReady"/>). Rebuilt on every (re)load
		/// via <see cref="RebuildSegments"/>. The scrubber cells + playhead render from this.</summary>
		public System.Collections.ObjectModel.ObservableCollection<RadarFrameSegment> Segments { get; } = new();

		// Rebuilds Segments to `count` cells (a new loop / a remap). `readyFrom` optionally carries the
		// DECODE state to seed each new index (used by the incremental remap to keep reused frames lit);
		// null seeds all not-decoded. Each cell's displayed readiness is then derived for the active
		// product. Runs on the UI thread (load/remap resume there).
		private void RebuildSegments(int count, bool[]? readyFrom = null)
		{
			Segments.Clear();
			for (var i = 0; i < count; i++)
			{
				Segments.Add(new RadarFrameSegment { IsDecoded = readyFrom is { } r && i < r.Length && r[i] });
			}
			RefreshSegmentReadiness();
		}

		// Recomputes every scrubber cell's DISPLAYED readiness (RadarFrameSegment.IsReady).
		//
		// A cell is fill-ready once its reflectivity + velocity are built (IsFrameFillReady), regardless of the
		// product on screen - the two products that build PER FRAME during the backfill, so cells light one-by-
		// one as it progresses. SRV is NOT part of this: it rides the loop's ONE storm motion (a single loop-wide
		// event that lands last), so gating on it would flip the whole scrubber at once instead of incrementally;
		// SRV trails per docs/radar-loop-flow.md Rule 4 and doesn't hold the fill. (Playback uses a separate,
		// active-product gate - IsFrameDisplayReady - so browsing reflectivity never stalls on velocity.)
		//
		// docs/radar-loop-flow.md Rule 2 - the scrubber fills LEFT-TO-RIGHT toward completion. The backfill
		// decodes frames in PARALLEL (MaxParallelBackfill), so they finish out of order; lighting each cell the
		// instant it finishes makes the scrubber fill in a jumble. So we compute each cell's fill-readiness, then
		// REVEAL only a contiguous run growing from the left. The exceptions are the frames Rule 1 shows
		// immediately regardless of the backfill: the first-paint frame (newest in NowCast, oldest in PastCast)
		// and the appended live frame. Once the whole loop is built the frontier reaches the end and every cell
		// is revealed, so this only orders the transient fill - nothing stays hidden.
		private void RefreshSegmentReadiness()
		{
			var n = Segments.Count;
			// Contiguous-from-left frontier: the largest index whose cell AND every cell before it is fill-ready.
			// Important: Immediate frames (first-paint, live) must NOT BLOCK the frontier. In PastCast the first-paint
			// frame is index 0 (leftmost) and decodes REFLECTIVITY-ONLY - its velocity backfills LATE (behind the
			// loop's parallel backfill in the shared decode pool). Treating that incomplete duo as a blocker
			// pinned the ENTIRE frontier until the late velocity landed, so the whole scrubber lit AT ONCE
			// instead of left-to-right (Rule 2) - making a slow load look stuck/broken. Skipping immediate frames
			// lets the frames after them reveal as they complete. (Live avoids this only because its refl-only
			// first-paint frame is the RIGHTMOST cell, so it never blocked the left-growing frontier.)
			// Important: A frame that will NEVER fill (its scan isn't in the archive, or it decoded empty) doesn't block it either:
			// it stays a dim cell, an honest gap, and the frames after it reveal. Without this, TTUL 2026-04-24 (two volumes
			// cut short at a VCP switch, 6 planned scans missing) left every cell after the first gap dark for good.
			var frontier = -1;
			for (var i = 0; i < n; i++)
			{
				if (IsFrameFillReady(i) || IsImmediateFrame(i) || Segments[i].NeverFills) frontier = i;
				else break;
			}
			for (var i = 0; i < n; i++)
			{
				// Rule 1: an immediate frame (first-paint / live) is shown the instant it's decoded, so its cell
				// lights on decode - even before its duo completes (it's the frame you're already looking at).
				// Every other cell lights on its duo (refl+velocity) once the left-to-right frontier reaches it.
				Segments[i].IsReady = IsImmediateFrame(i)
					? Segments[i].IsDecoded
					: IsFrameFillReady(i) && i <= frontier;
			}
			RefreshSegmentFill();
			UpdateLoopGate(); // the gate's "built" bar is these lit cells
		}

		private bool IsFrameFillReady(int i) => Segments[i].IsDecoded && IsFrameFillBuilt(i);
		private bool IsImmediateFrame(int i) => i == _firstPaintIndex || (_hasLiveFrame && i >= _archiveCount);
		private bool _isPlaying;
		private bool _isLoopReady;
		private string? _loadedNewestKey;
		// The ordered archive keys currently loaded (parallel to archive frame indices 0.._archiveCount-1).
		// Lets a periodic refresh diff old vs new keys and reuse the unchanged decoded frames instead
		// of rebuilding the whole loop (which blanked the layer + re-decoded everything).
		private string[] _loadedKeys = Array.Empty<string>();
		private CancellationTokenSource? _loopCts;

		// -- Past Event Viewer (replay a historical window instead of the live loop) --
		// Start of the decodable archive. 2008+ is Message-31 super-res; 1991-2007 is legacy AR2V0001
		// Message 1 (single-pol, no CC), now decoded by the vendored Message-1 path. The calendar's floor is
		// the archive's first DAY (Level2RadarService.ArchiveFirstDay, KTLX 1991-06-05); this year is only
		// the base the year INDEX counts from. Most sites start 1994-1998; empty days simply list nothing.
		private const int PastEventStartYear = 1991;
		private bool _isPastEventMode;
		// The selected window, as the indices the pickers bind to: year 1991-based, month 0-based,
		// day 0-based. Important: These initializers are the FALLBACK, not the default the user gets: the ctor
		// restores the last chosen timeframe from settings (RestorePastCastSelection) and every picker
		// change persists it again (PersistPastCastSelection). They still matter - a missing or
		// unparseable persisted value lands back here (2011-05-24 17:00 +2 h, a revisited event).
		private int _pastEventYearIndex = 2011 - PastEventStartYear;
		private int _pastEventMonthIndex = 5 - 1;
		private int _pastEventDayIndex = 24 - 1;
		private TimeSpan _pastEventTime = new(17, 0, 0); // 5:00 PM
		private int _pastEventDurationIndex = 3; // 2 hours (index into PastEventDurationOptions: 30 min steps)
		private string _pastEventStatus = string.Empty;

		// Serializes loop mutation so the archive (re)load and the live-frame poll can't
		// interleave at await points and corrupt the frame arrays / VM<->JS index state.
		private readonly System.Threading.SemaphoreSlim _loopGate = new(1, 1);

		// Near-real-time "live" frame from the chunks bucket, appended as an extra newest frame
		// (index _archiveCount) on top of the archive-bucket history. _hasLiveFrame says whether
		// that slot exists; _liveFrame holds the current one (its time gates in-place updates).
		// A faster poll (RunLiveFrameRefreshAsync) keeps it fresh between archive reloads; 30s
		// catches each new SAILS 0.5 deg re-scan (~every 1.5-3 min) soon after it finishes without
		// much wasted traffic (clear-air VCPs only scan ~every 10 min, the real floor there).
		// Live-frame poll cadence for the FIXED-TIME side of Settings -> Radar -> NowCast live polling (PERSISTED,
		// AppSettings.LivePollSeconds). RunLiveFrameRefreshAsync reads it each cycle, so a change takes effect on the next
		// poll with no reload. (The faster retry-until-first-frame cadence below is unaffected.)
		private static readonly double[] RefreshSecondsByIndex = { 20, 30, 45, 60 };
		private int CurrentIntervalIndex => Math.Max(0, Array.IndexOf(RefreshSecondsByIndex, (double)_settings.Settings.LivePollSeconds));
		internal double RefreshIntervalSeconds => RefreshSecondsByIndex[Math.Clamp(CurrentIntervalIndex, 0, RefreshSecondsByIndex.Length - 1)];

		/// <summary>Settings -> Radar -> NowCast live polling: the mode picker's segments.</summary>
		public IReadOnlyList<string> LivePollingModeLabels { get; } = new[] { "Regime-aware", "Fixed time" };

		/// <summary>0 = regime-aware, 1 = fixed time (AppSettings.RegimeAwarePolling).</summary>
		public int LivePollingModeIndex
		{
			get => IsRegimeAwarePolling ? 0 : 1;
			set
			{
				var regime = value == 0;
				if (regime == IsRegimeAwarePolling) return;
				_settings.Settings.RegimeAwarePolling = regime;
				if (!regime) ExpectedNextScanAt = null;
				OnPropertyChanged();
				OnPropertyChanged(nameof(IsFixedTimePolling));
			}
		}

		/// <summary>The fixed interval row works only in fixed-time mode (it stays visible, greyed, otherwise).</summary>
		public bool IsFixedTimePolling => !IsRegimeAwarePolling;

		/// <summary>The fixed interval's segments.</summary>
		public IReadOnlyList<string> LivePollIntervalLabels { get; } = new[] { "20 s", "30 s", "45 s", "60 s" };
		// Playback animation speed - user-selectable. RunPlaybackAsync reads ms-per-frame each tick,
		// so a change applies immediately (no restart).
		private static readonly int[] PlaybackMsByIndex = { 1000, 500, 333, 250 }; // 0.5x / 1x / 1.5x / 2x
		private int _playbackSpeedIndex = 1; // default 1x (500 ms)
		private int PlaybackIntervalMs => PlaybackMsByIndex[Math.Clamp(_playbackSpeedIndex, 0, PlaybackMsByIndex.Length - 1)];
		// While no live frame exists yet (the load-time poll often hits a still-scanning volume),
		// retry faster so the live data appears sooner; back to the normal cadence once we have one.
		private const double LiveFrameRetrySeconds = 20;
		private int _archiveCount;
		private bool _hasLiveFrame;
		private Models.RadarVolume? _liveFrame;
		// A live frame whose decode we've kicked off (AddRadarFrameAsync) but whose scrubber cell + display
		// promotion we DEFERRED until it actually decodes, so the new cell appears already-filled instead of
		// blinking through empty. OnRadarFrameReady completes it via CompleteLiveAppend; cleared on a new load.
		private Models.RadarVolume? _pendingLiveAppend;
		// The same deferral for an in-place live-frame UPDATE (the slot already exists): we've kicked off the
		// re-decode but hold the visible swap - frame time/mode and the readout - until the geometry lands, so the
		// time never leads the picture by the ~3 s the worker spends fetching + decoding the volume.
		// OnRadarFrameReady completes it via CompleteLiveUpdate.
		private Models.RadarVolume? _pendingLiveUpdate;

		// -- LIVE POLL announcements (the bar's activity slot; replaced the sweep pulse 2026-10-07) --
		// EVERY NowCast poll is shown (the user's call: "I like to see what's going on"): Checking (the chunk download,
		// done of total) -> Unchanged / Failed, or -> Found -> Decoding -> Painting -> Shown. Important: Shown = the page DREW the
		// new frame (radarPainted, armed by WatchRadarPaintAsync before its decode starts) - not merely decoded; when the
		// new frame is not the one on screen there is nothing to draw, so built = shown. A loop's FIRST load is not
		// announced (that is "loading the loop"), and PastCast has no live path.

		/// <summary>A NowCast live poll's progress, and a new frame's toward the screen. Raised on the UI thread.</summary>
		public event EventHandler<LiveFrameActivity>? LiveFrameActivity;

		private string? _liveCheckSite;              // a poll is checking (its chunk download), not yet resolved
		private Models.RadarVolume? _announcedLive;  // the new frame the slot is following, Found -> Shown
		private bool _announcedDecoding, _announcedPainting, _announcedPaintedEarly;

		private void RaiseLive(LiveFrameStage stage, string site, DateTimeOffset? time, int done = 0, int total = 0) =>
			LiveFrameActivity?.Invoke(this, new LiveFrameActivity(stage, site, time, done, total));

		internal void BeginLiveCheck(string siteId)
		{
			if (_announcedLive is not null) return; // a new frame is still on its way - it keeps the slot
			_liveCheckSite = siteId;
			RaiseLive(LiveFrameStage.Checking, siteId, null);
		}

		// From the chunk download (Progress<T> -> the UI thread). Late reports after the poll ended are ignored.
		internal void ReportLiveCheck(int done, int total)
		{
			if (_liveCheckSite is { } site) RaiseLive(LiveFrameStage.Checking, site, null, done, total);
		}

		internal void EndLiveCheck(bool failed)
		{
			if (_liveCheckSite is not { } site) return; // Found took over (or nothing was announced)
			_liveCheckSite = null;
			RaiseLive(failed ? LiveFrameStage.Failed : LiveFrameStage.Unchanged, site, NewestFrameTime());
		}

		internal void AnnounceLiveFound(Models.RadarVolume live)
		{
			_liveCheckSite = null;
			_announcedLive = live;
			_announcedDecoding = _announcedPainting = _announcedPaintedEarly = false;
			RaiseLive(LiveFrameStage.Found, live.Site.Id, live.VolumeTime);
		}

		// From SetBuildProgress: a worker picked up the live slot.
		private void AnnounceLiveDecoding()
		{
			if (_announcedLive is not { } live || _announcedDecoding || _announcedPainting) return;
			if (_archiveCount >= _decoding.Length || !_decoding[_archiveCount]) return;
			_announcedDecoding = true;
			RaiseLive(LiveFrameStage.Decoding, live.Site.Id, live.VolumeTime);
		}

		// From CompleteLiveAppend/Update: the frame is decoded and in the loop. On screen -> wait for the page to draw it.
		internal void AnnounceLiveBuilt(Models.RadarVolume live, bool onScreen)
		{
			if (!ReferenceEquals(_announcedLive, live)) return; // a first-load frame: never announced
			if (_announcedPaintedEarly)
			{
				AnnounceLiveShown(drawn: true);
				return;
			}
			if (!onScreen || !_isMapReady)
			{
				AnnounceLiveShown(drawn: false); // not the frame on screen: nothing to draw
				return;
			}
			_announcedPainting = true;
			RaiseLive(LiveFrameStage.Painting, live.Site.Id, live.VolumeTime);
			_ = PaintTimeoutAsync(live, ++_paintWatchToken);
		}

		/// <summary>How long a built frame waits for the page's paint report before it completes as NOT DRAWN. Important: A
		/// minimized or hidden window draws nothing at all - before this, every overnight frame (2026-10-08) stalled at
		/// "painting": the slot froze and none reached the timing log. Normal paints land ~3 s after the decode.</summary>
		internal int PaintTimeoutMs { get; set; } = 10_000;

		private int _paintWatchToken;

		private async Task PaintTimeoutAsync(Models.RadarVolume live, int token)
		{
			try { await Task.Delay(PaintTimeoutMs, _shutdown.Token); }
			catch (OperationCanceledException) { return; }
			if (token == _paintWatchToken && ReferenceEquals(_announcedLive, live)) AnnounceLiveShown(drawn: false);
		}

		/// <summary>The page drew frame <paramref name="index"/>'s newest geometry (radarPainted).</summary>
		public void OnRadarPainted(int index)
		{
			if (_announcedLive is null || index != _archiveCount) return;
			if (_announcedPainting) AnnounceLiveShown(drawn: true);
			else _announcedPaintedEarly = true; // drawn before frame-ready reached us - complete at Built
		}

		private void AnnounceLiveShown(bool drawn)
		{
			if (_announcedLive is not { } live) return;
			_announcedLive = null;
			LiveFrameActivity?.Invoke(this, new LiveFrameActivity(LiveFrameStage.Shown, live.Site.Id, live.VolumeTime, Drawn: drawn));
		}

		internal void AnnounceLiveDropped()
		{
			if (_announcedLive is { } live)
			{
				_announcedLive = null;
				RaiseLive(LiveFrameStage.Dropped, live.Site.Id, live.VolumeTime);
			}
			if (_liveCheckSite is { } site)
			{
				_liveCheckSite = null;
				RaiseLive(LiveFrameStage.Dropped, site, null);
			}
		}

		// Mode text (VCP/precip/SAILS) from the most recent successful live poll. Tracked
		// SEPARATELY from _liveFrame because the mode is known from any decoded live volume even
		// when we don't append it as a new frame - e.g. an offline/stale site (KVNX) whose newest
		// chunks volume merely equals the archive newest, so it's correctly not appended, yet we
		// still want to show its scan mode rather than "awaiting live frame" forever.
		private string? _liveModeText;

		// Debug card state: outcome of the most recent live-frame poll (for the on-map dev card).
		private DateTimeOffset? _lastLivePollAt;
		private string? _lastLivePollResult;
		private string? _lastLiveError;
		// When the next live-frame poll is scheduled (set by RunLiveFrameRefreshAsync before each
		// wait), so the card can show a countdown / progress to it. _livePollCycleStart is the start
		// of the current wait (the progress-bar denominator).
		private DateTimeOffset? _nextLivePollAt;
		private DateTimeOffset? _livePollCycleStart;

		// -- REGIME-AWARE POLLING (docs/regime-aware-polling.md; AppSettings.RegimeAwarePolling) --
		// The live volume's schedule after each poll, this site's learned volume period (start -> next start; AVSET makes
		// it shorter than the plan), and the resulting expected landing of the next frame. Reset per site.
		private LiveScanSchedule? _liveSchedule;
		private TimeSpan? _liveVolumePeriod;
		private DateTimeOffset? _expectedNextScanAt;

		/// <summary>When the next live frame of the watched tilt should be in the bucket (regime-aware polling); null when
		/// unknown or polling is on the fixed interval. The bar's activity slot's idle line reads it.</summary>
		public DateTimeOffset? ExpectedNextScanAt
		{
			get => _expectedNextScanAt;
			private set => SetProperty(ref _expectedNextScanAt, value);
		}

		internal bool IsRegimeAwarePolling => _settings.Settings.RegimeAwarePolling;

		/// <summary>A NowCast live loop is polling (a site, not PastCast, a next check scheduled) - the bar's activity
		/// slot shows its idle countdown only then.</summary>
		public bool IsLivePolling => !IsPastEventMode && _selectedRadarOption?.Site is not null && _nextLivePollAt is not null;

		/// <summary>When the live poll checks next (local clock), or null.</summary>
		public DateTimeOffset? NextLivePollAt => _nextLivePollAt;

		// For the live-poll timing log (LivePollTimingRecorder): the service's schedule AS OF the poll that just ran (the
		// planner's own copy lags one poll), and the watched tilt.
		internal LiveScanSchedule? LatestLiveSchedule => _radarService.LiveSchedule;
		internal float? WatchedTiltAngle => _selectedTiltAngle;

		// After a poll: take the service's schedule for THIS site, learn the volume period at a volume change, and
		// re-predict. Returns the wait before the next check (null = use the fixed interval).
		internal double? PlanNextLiveCheck(string siteId, DateTimeOffset now)
		{
			if (_radarService.LiveSchedule is { } s && s.SiteId == siteId)
			{
				if (_liveSchedule is { } prev && prev.SiteId == siteId && s.VolumeStart > prev.VolumeStart
					&& LivePollPlanner.Period(prev.VolumeStart, s.VolumeStart) is { } period)
				{
					_liveVolumePeriod = period;
				}
				_liveSchedule = s;
			}
			if (!IsRegimeAwarePolling || _liveSchedule is not { } sched || sched.SiteId != siteId)
			{
				ExpectedNextScanAt = null;
				return null;
			}
			// The volume length: the one SEEN here (a volume change) wins; until then, the previous volume in the bucket.
			var length = _liveVolumePeriod
				?? (sched.PreviousVolumeStart is { } prevStart ? LivePollPlanner.Period(prevStart, sched.VolumeStart) : null);
			// Held scan: one still DECODING into a new live slot (an append - after a held frame, there is no slot while it
			// decodes), the live slot's, or - once an archive reload has retired the slot - the loop's newest frame (the
			// same scan, now from the archive), so the planner never waits for a frame already on its way or on screen.
			ExpectedNextScanAt = LivePollPlanner.ExpectedNext(sched, _selectedTiltAngle, length,
				_pendingLiveAppend?.VolumeTime ?? _liveFrame?.VolumeTime ?? NewestLoadedFrameTime);
			return LivePollPlanner.NextWait(now, ExpectedNextScanAt);
		}

		internal void ForgetLiveSchedule()
		{
			_liveSchedule = null;
			_liveVolumePeriod = null;
			ExpectedNextScanAt = null;
		}


		// Load timing for the current selection: from the site click to the first frame ready,
		// and to ALL frames (final count, incl. the live frame) ready+rendered. Captured once per
		// click (frozen after the initial load, so the ~60s live refreshes don't overwrite them).
		private DateTimeOffset? _loopClickAt;
		private TimeSpan? _firstFrameElapsed;
		private TimeSpan? _allFramesElapsed;
		private bool _initialLoadDone;
		private bool _loadInProgress;
		// Set true once BeginRadarLoopAsync has (re)started the loop for the current selection; gates
		// OnRadarFrameReady so stale frames from the previous selection (arriving before the JS loop
		// token bumps) can't pollute this session's first-frame timing / ready count.
		private bool _loopRenderBegun;

		/// <param name="nwsStatus">The NWS radar-stations feed, polled for site status (required, not optional: a service
		/// wired to nothing would leave every site on the slow archive rule without a word - bugs.md Patterns 1).</param>
		public RadarViewModel(IMapService mapService, IRadarSiteProvider radarSiteProvider, ILevel2RadarService radarService, ISettingsService settings, IRadarNwsStatusService nwsStatus, StormMotionService? stormMotion, IStormCellService? stormCells = null)
		{
			_nwsStatus = nwsStatus;
			_mapService = mapService;
			_stormMotion = stormMotion;
			_stormCells = stormCells;
			_radarSiteProvider = radarSiteProvider;
			_radarService = radarService;
			_settings = settings;
			_engine = new RadarLoopEngine(this);
			_tilts = new RadarTiltLoader(radarService, _loopGate, TiltLoop,
				(tilt, urls) => _ = _mapService.SetRadarTiltFramesAsync(tilt, urls), OnTiltAbsent);

			// The loop holding gate: dims the map while a PastCast loop loads. Its Cancel is the engine's.
			// Built before anything below can reach ClearReplayWindowLoaded (which dismisses it).
			LoopGate = new LoopHoldingGateViewModel(() =>_engine.CancelPastLoadAsync());
			Memory = new RadarMemoryViewModel(settings);
			LoopGate.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(LoopHoldingGateViewModel.IsShown)) _ = ApplyLoopGateBlurAsync();
			};

			// Reopen PastCast on the timeframe the user last chose, not on the built-in default. Before any
			// binding exists, so it writes the fields directly and raises nothing.
			RestorePastCastSelection();

			// Range rings: which are drawn, how they look (Settings -> Radar Range Ring). Replayed at map-ready.
			RangeRings = new RangeRingsViewModel(mapService, settings);

			// Radar site selector: a leading "None" entry plus the curated sites.
			var radarOptions = new List<RadarOption> { new("None", null) };
			radarOptions.AddRange(_radarSiteProvider.GetSites().Select(s => new RadarOption($"{s.Id} \u2014 {s.Name}", s)));
			RadarOptions = radarOptions;
			_selectedRadarOption = RadarOptions[0];

			// FOUR panes always exist; the layout decides how many are VISIBLE. Keeping the hidden ones
			// alive means a pane remembers its product across a trip through single-pane, and it lets the
			// notches bind to fixed Pane0...Pane3 properties instead of an index into a mutating list.
			var panes = new RadarPaneViewModel[PaneLayoutInfo.MaxPanes];
			for (var i = 0; i < panes.Length; i++)
			{
				panes[i] = new RadarPaneViewModel(i, RadarProductOptions, OnPaneProductChanged, RadarTiltOptions, OnPaneTiltChanged)
				{
					IsVisible = i == 0, // Single is the launch layout
				};
			}

			Panes = panes;

			// Observable rows (site + availability) - the Atlas's list and the flyout's. Their availability is
			// written ONLY by the SITE AVAILABILITY block, which pushes the same state to the markers.
			RadarSiteRows = _radarSiteProvider.GetSites().Select(s => new RadarSiteRow(s)).ToList();
			RefreshSiteEra(); // retired sites start hidden (live); pushed to the markers at map-ready

			// A loaded loop's newest frame is EVIDENCE for its own site (SITE AVAILABILITY block): a site whose
			// loop just landed a fresh frame can't sit red for up to a 10-min pass. Important: It may only mark a site
			// ONLINE - a loop fills in older frames as it loads, so a transiently old "newest" must never flag a
			// healthy site down. Going DOWN is left to the pass and the Atlas's authoritative scan fetch.
			PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(NewestLoadedFrameTime)
					&& _selectedRadarOption?.Site is { } site
					&& NewestLoadedFrameTime is { } newest)
				{
					ReportSiteScan(site, newest, canMarkOffline: false);
				}
				// The higher tilts line up with the loop again whenever its frames, its shown frame or its readiness change.
				if (e.PropertyName is nameof(MaxFrameIndex) or nameof(CurrentFrameIndex) or nameof(IsLoopReady)) _tilts.Sync();
			};

			// Settings -> Units: DISPLAY ONLY - re-word the radar's clock / range / motion texts (user-approved engine
			// edit, 2026-10-22). Nothing about the loop, decode or polling reads these.
			UnitFormat.Changed += (_, _) =>
			{
				OnPropertyChanged(nameof(CurrentFrameTimeText));
				OnPropertyChanged(nameof(RadarCardTime));
				OnPropertyChanged(nameof(RadarLoopSpanText));
				OnPropertyChanged(nameof(PastEventRangeText));
				OnPropertyChanged(nameof(PastEventDateText)); // Settings -> Units -> Date (2026-11-16)
				OnPropertyChanged(nameof(RadarCardCoords));   // Settings -> Units -> Coordinates
				RaiseLoadedReplayReadouts();
				WordAutoStormMotion();
			};
		}

		// ===== Panes ====================================================================================

		/// <summary>The four panes. Only the first <see cref="VisiblePaneCount"/> are shown; the rest keep
		/// their state for when a layout brings them back.</summary>
		public IReadOnlyList<RadarPaneViewModel> Panes { get; }

		/// <summary>The MAIN pane - bottom-left in a quad, and the view you were already looking at
		/// before entering a layout. Named accessors so the notches can x:Bind directly.</summary>
		public RadarPaneViewModel Pane0 => Panes[0];
		public RadarPaneViewModel Pane1 => Panes[1];
		public RadarPaneViewModel Pane2 => Panes[2];
		public RadarPaneViewModel Pane3 => Panes[3];

		/// <summary>A pane's product changed (its notch). Only that pane re-renders in the WebView; the
		/// loop, the frames and every other pane are untouched - which is what makes a product change in a
		/// quad cost nothing for the other three.</summary>
		private void OnPaneProductChanged(RadarPaneViewModel pane)
		{
			// Re-derive the scrubber cells: the visible product SET changed, so the built frontier may
			// have moved. We deliberately do NOT blank the ready set - radar.js posts fresh build progress
			// synchronously from setProduct, so SetBuildProgress corrects it a moment later. With the trio
			// prefetched (Rule 3) it is usually already built, so the scrubber stays lit.
			RefreshSegmentReadiness();
			NoteLoopMemory("product");

			if (!_isMapReady)
			{
				return;
			}

			// A switch just re-renders bytes already decoded (velocity is prefetched; Rule 3) - instant.
			// (The pane's notch follows on its own: it is a XAML overlay bound to the pane view model.)
			_ = _mapService.SetRadarProductAsync(pane.Index, pane.ProductId);

			// The loop's storm motion is computed ON DEMAND - gated out while nothing Doppler is in view
			// (see IsDopplerProductActive) - so a pane switching INTO velocity/SRV must kick it if it has
			// not run for this loop yet. Deduped by _motionRefKey, so it is a no-op once computed; SRV
			// shows the velocity stand-in (Rule 4) until the motion lands.
			if (pane.IsDoppler)
			{
				RequestAutoStormMotion();
			}
		}

		/// <summary>
		/// Observable rows (site + offline state). The Radar Atlas filters a view over THESE instances
		/// (<c>RadarAtlasViewModel.FilteredSites</c>), and <c>SiteSweepViewModel</c> reads their
		/// <c>IsOffline</c> to skip dead sites - so a row is shared state, not a private list model.
		/// </summary>
		/// <remarks>
		/// Important: There is NO second list and no selection mirror. A <c>SelectedSiteRow</c> property, a
		/// <c>_syncingSelection</c> guard and a <c>_rowBySite</c> dictionary used to two-way bind the dock's
		/// "Radar Sites" ListView; that list is gone, the Radar Atlas owns its own <c>SelectedSite</c>,
		/// and all three were DELETED. Selection has one source of truth, <see cref="SelectedRadarOption"/>.
		/// </remarks>
		public IReadOnlyList<RadarSiteRow> RadarSiteRows { get; }

		/// <summary>Radar site options: a leading "None" entry plus the curated sites.</summary>
		public IReadOnlyList<RadarOption> RadarOptions { get; }

		/// <summary>
		/// The selected radar option. Setting a site recenters the map on it and loads a loop
		/// of recent Level II volumes (newest shown first, older backfilled); "None" clears the
		/// radar and stops the loop.
		/// </summary>
		public RadarOption? SelectedRadarOption
		{
			get => _selectedRadarOption;
			set
			{
				if (!SetProperty(ref _selectedRadarOption, value))
				{
					return;
				}

				// Trace every selection change. A spurious reload with NO preceding "siteClick" means the
				// setter was driven programmatically (mode toggle / Radar Atlas / a binding write-back).
				Services.RadarDiagnostics.Log("vm", "select",
					("to", value?.Site?.Id ?? "none"), ("mode", _isPastEventMode ? "past" : "live"));
				Services.FirstPaintTrace.SiteChosen(value?.Site?.Id, _isPastEventMode); // log only: the first-paint clock

				// Open every site switch in REFLECTIVITY. SRV (and velocity, until its dealias lands) can't be
				// instant on a fresh site - the storm motion isn't computed yet - so carrying SRV over from the
				// last site would show the motion-compute delay. Reflectivity paints immediately; the user can
				// switch back once the loop is complete (which by then is instant). Only on a real site pick.
				if (value?.Site is not null && Pane0.ProductIndex != 0)
				{
					// Rule 8 (docs/radar-loop-flow.md): a site switch opens in reflectivity, so a fresh
					// loop's velocity/motion latency hides behind an instant first paint. SCOPED TO
					// SINGLE PANE - in multi-pane the pane assignment is the user's explicit intent,
					// and resetting every pane to reflectivity on each site click would destroy it.
					if (IsSinglePane)
					{
						Pane0.ProductIndex = 0;
					}
				}
				OnPropertyChanged(nameof(HasRadarLoop));
				OnPropertyChanged(nameof(HasRadarDisplay));
				RaiseRadarReadout();
				// Past Event mode: before a window is armed, a site pick just targets it (Load drives the
				// first replay); once armed, a site pick auto-loads the same window for the new site (like
				// the live loop's click-to-load). Live mode always starts the live loop on a pick.
				if (_isPastEventMode)
				{
					if (_pastWindowLoaded && value?.Site is not null)
					{
						_ = _engine.LoadSelectedPastEventAsync();
					}
					else
					{
						// Kept (not discarded) so LoadReplayAtSiteAsync can wait for the clear to finish before
						// it loads - otherwise its ClearRadarAsync could land on top of the new loop.
						_pastSiteSelect = _engine.SelectPastSiteAsync(value?.Site);
						// The site was UNPICKED over a set timeframe: its loop is gone, so its count goes with it
						// and the prompt comes back (the window stays set - the next site loads it).
						if (_pastWindowLoaded && value?.Site is null)
						{
							SetReplayReadout(caption: SelectASite,
								status: "Window set — click a radar site on the map to load it.");
						}
					}
				}
				else
				{
					_ = _engine.StartRadarLoopAsync(value?.Site);
					if (value?.Site is { } site)
					{
						RaiseSiteLoaded(site, replay: false);
					}
				}
			}
		}

		// -- SITE USAGE seam (the Atlas's "Your use" strip; SiteUsageTracker listens) -----------------
		/// <summary>
		/// A loop the USER asked for: a live site pick (raised from <see cref="SelectedRadarOption"/>), or a
		/// PastCast replay window that actually loaded (raised by the engine's success path). Important: A PastCast site
		/// pick that only ARMS or targets the window is not a load. Silenced while <see cref="IsSiteUsageSuppressed"/>.
		/// </summary>
		public event EventHandler<SiteLoad>? SiteLoaded;

		/// <summary>Set by the Debug site sweep for the length of a run, so a machine cycling 200 sites doesn't
		/// read as the user's history.</summary>
		internal bool IsSiteUsageSuppressed { get; set; }

		internal void RaiseSiteLoaded(RadarSite site, bool replay)
		{
			if (!IsSiteUsageSuppressed)
			{
				SiteLoaded?.Invoke(this, new SiteLoad(site, replay));
			}
		}

		/// <summary>Whether a radar site is selected (drives the loop controls' visibility).</summary>
		public bool HasRadarLoop => _selectedRadarOption?.Site is not null;

		/// <summary>Whether a radar frame is currently displayed (a NEXRAD loop). Gates the product Inspect
		/// toggle and the Color Scale legend. (It was also true for a DOW frame until that feature was removed,
		/// 2026-11-11 - kept as its own name so its many bindings didn't move.)</summary>
		public bool HasRadarDisplay => HasRadarLoop;

		/// <summary>The range rings' preferences - which rings, their look, the label bearing.</summary>
		public RangeRingsViewModel RangeRings { get; }

		/// <summary>The loop holding gate - the map's loading screen during a PastCast load.</summary>
		public LoopHoldingGateViewModel LoopGate { get; }

		/// <summary>Settings -> Radar -> Radar memory: the PastCast loop's RAM budget (sizes the frame cap).</summary>
		public RadarMemoryViewModel Memory { get; }

		// -- LOOP HOLDING GATE: progress + release ------------------------------------------------
		// The gate reads the SAME state the scrubber does: downloaded = frames whose volume arrived (their
		// _frameTimes slot is set), built = lit scrubber cells (Rule 2's left-to-right run). It releases once
		// every frame that arrived has SETTLED - built (refl+velocity, the fill gate) or decoded with nothing
		// to draw - and the backfill is over. A frame whose volume never arrived is skipped, as the loop skips
		// it, so a bad volume can't hold the gate forever.
		internal void UpdateLoopGate()
		{
			if (!LoopGate.IsTracking) return;
			var downloaded = 0;
			for (var i = 0; i < _frameTimes.Length; i++) if (_frameTimes[i] is not null) downloaded++;
			var built = 0;
			for (var i = 0; i < Segments.Count; i++)
			{
				if (IsFrameBuiltForGate(i)) built++;
			}
			LoopGate.Report(_frameCount, downloaded, built);
			RefreshLoopGateCells();
			if (!_loadInProgress && _frameCount > 0 && AllArrivedFramesSettled())
			{
				LoopGate.Complete();
			}
		}

		// -- The loading screen's CELLS: one per frame, each filled by what is TRUE about that frame right now ------
		// Download cell: arrived = full; being fetched = bytes so far / the bodies it has started (the service's meter,
		// streamed per 64 KB); not started = empty. Build cell, in real steps only (the page can't report a decode's
		// middle): a worker decoding it = 13, reflectivity drawn (velocity still to come) = 23, built
		// (IsFrameBuiltForGate) = full - the same "built" the count above uses.
		internal const double DecodingStep = 1.0 / 3, LitStep = 2.0 / 3;

		// BUILT, for the loading screen's count and cells: filled (duo built) or decoded with nothing to draw.
		// Important: Not "lit": the first-paint cell lights on reflectivity alone (Rule 1) - counting lit cells read "10 of 10"
		// for 8 s on a 2024 replay while the gate still waited on that frame's velocity (2026-10-02). And not gated by
		// the scrubber's left-to-right reveal either: a finished frame behind a slower one IS built, and the loading
		// screen shows what is true, not the scrubber's tidy order (2026-10-04).
		private bool IsFrameBuiltForGate(int i) =>
			i < Segments.Count && Segments[i].IsDecoded && (IsFrameFillBuilt(i) || Segments[i].HasNoData);

		internal void RefreshLoopGateCells()
		{
			if (!LoopGate.IsTracking) return;
			var n = _frameCount;
			var download = new double[n];
			var build = new double[n];
			int downloading = 0, decoding = 0;
			string? downloadItem = null, buildItem = null;
			for (var i = 0; i < n; i++)
			{
				var key = i < _loadedKeys.Length ? _loadedKeys[i] : null;
				var progress = FrameProgressOf(i);
				download[i] = progress.Download;
				if (progress.Downloading)
				{
					downloading++;
					downloadItem ??= $"{ScanName(key!, i)} · {Mb(progress.Bytes)} of {(progress.ExpectedBytes > 0 ? Mb(progress.ExpectedBytes) : "?")} MB";
				}

				if (progress.Decoding) decoding++;
				build[i] = progress.Build;
				if (key is not null && progress.Build == LitStep) // reflectivity is drawn; velocity is not yet
				{
					buildItem ??= $"{ScanName(key, i)} · {(progress.Decoding ? "Building velocity" : "Velocity next")}";
				}
				else if (key is not null && progress.Build == DecodingStep)
				{
					buildItem ??= $"{ScanName(key, i)} · Decoding";
				}
			}
			LoopGate.ReportCells(download, build, downloading, decoding, downloadItem, buildItem);

			// "6:35 PM scan" - local time, like the rest of PastCast: the frame's REAL time once it has arrived; before
			// that its volume's start, and a SAILS / MRLE rescan says which one ("6:35 PM rescan 2").
			string ScanName(string key, int index)
			{
				if (index < _frameTimes.Length && _frameTimes[index] is { } real) return $"{UnitFormat.Clock(real)} scan";
				var pass = RadarFrameKey.Pass(key);
				return Level2RadarService.ParseVolumeTime(key) is { } t
					? $"{UnitFormat.Clock(t)} {(pass > 1 ? $"rescan {pass - 1}" : "scan")}"
					: "Scan";
			}
			static string Mb(long b) => (b / 1_000_000.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
		}

		// ONE frame's progress, the ONE rule both the loading screen's cells (above) and the dot-matrix scrubber's fill
		// (RefreshSegmentFill) read. Download: arrived 1, being fetched bytes / expected (< 1), not started 0. Build:
		// built (IsFrameBuiltForGate) 1, reflectivity drawn 23, a worker decoding it 13, else 0.
		private readonly record struct FrameProgress(double Download, double Build, bool Downloading, bool Decoding,
			long Bytes, long ExpectedBytes);

		private FrameProgress FrameProgressOf(int i)
		{
			var key = i < _loadedKeys.Length ? _loadedKeys[i] : null;
			double download = 0;
			bool downloading = false;
			long bytes = 0, expected = 0;
			if (i < _frameTimes.Length && _frameTimes[i] is not null)
			{
				download = 1;
			}
			else if (key is not null && _radarService.TryGetDownloadProgress(key, out bytes, out expected))
			{
				downloading = true;
				download = expected > 0 ? Math.Min(0.99, (double)bytes / expected) : 0;
			}

			var isDecoding = i < _decoding.Length && _decoding[i];
			var build = IsFrameBuiltForGate(i) ? 1
				: i < Segments.Count && Segments[i].IsDecoded ? LitStep
				: isDecoding ? DecodingStep
				: 0;
			return new FrameProgress(download, build, downloading, isDecoding, bytes, expected);
		}

		// -- DOT-MATRIX SCRUBBER FILL (Primitives/DotMatrixScrubber) ---------------------------------------------
		// Each cell's dots fill with its frame's progress: half download, half build, from FrameProgressOf. A LIT cell
		// (IsReady - Rule 2's left-to-right reveal) is exactly 1; anything else is capped just below, so a frame that
		// is built but not yet revealed never reads as lit. Runs after every readiness pass and on the loading
		// screen's byte tick (RunLoopGateCellsAsync); outside a PastCast load it steps on arrivals and decodes only.
		internal const double MaxUnlitFill = 0.9;

		private void RefreshSegmentFill()
		{
			for (var i = 0; i < Segments.Count; i++)
			{
				var segment = Segments[i];
				if (segment.IsReady)
				{
					segment.Fill = 1;
					continue;
				}
				var progress = FrameProgressOf(i);
				segment.Fill = Math.Min(MaxUnlitFill, 0.5 * progress.Download + 0.5 * progress.Build);
			}
		}

		// The download cells move between arrivals (bytes stream in), which nothing else announces - so while a load is
		// tracked, re-read them a few times a second. Only with a live page: without one nothing downloads for real.
		internal const int LoopGateCellsTickMs = 150;

		internal async Task RunLoopGateCellsAsync(CancellationToken ct)
		{
			try
			{
				while (LoopGate.IsLoading && !ct.IsCancellationRequested)
				{
					RefreshLoopGateCells();
					RefreshSegmentFill(); // the dot-matrix scrubber's dots fill with the same bytes
					await Task.Delay(LoopGateCellsTickMs, ct);
				}
			}
			catch (OperationCanceledException) { }
		}

		// The map's frosting follows the gate: on after the same delay as the dim (so a cached load never frosts),
		// off at once. The version drops a delayed "on" that the gate outlived.
		// Important: The CONTROLS LOCK rides the same clock (AreControlsLocked): on with the dim, off at once.
		private int _loopGateBlurVersion;
		private async Task ApplyLoopGateBlurAsync()
		{
			var version = ++_loopGateBlurVersion;
			if (!LoopGate.IsShown)
			{
				AreControlsLocked = false;
				if (_isMapReady) await _mapService.SetMapBlurAsync(0);
				return;
			}
			await Task.Delay(LoopHoldingGateViewModel.FadeInDelayMs);
			if (version == _loopGateBlurVersion && LoopGate.IsShown)
			{
				AreControlsLocked = true;
				if (_isMapReady) await _mapService.SetMapBlurAsync(LoopHoldingGateViewModel.MapBlurPx);
			}
		}

		private bool _areControlsLocked;
		/// <summary>
		/// The loading screen is up (holding, confirming, Ready waiting on "View event", or the cancelled popup), so the
		/// controls that act on the map or the loop are greyed (app note, done 2026-10-04): the transport, scrubber and each
		/// pane's product (all via <see cref="IsTransportEnabled"/>), each pane's tilt, and every tool on the map strip
		/// (Location included). Settings, the Atlas, the temporal keys, the caption key and the bar's activity slot stay live - they
		/// are exits or harmless. Turns on with the dim (after FadeInDelayMs, so a cached load never flickers the controls)
		/// and off at once; never on while holding is turned off (the gate stays hidden then).
		/// </summary>
		public bool AreControlsLocked
		{
			get => _areControlsLocked;
			private set
			{
				if (SetProperty(ref _areControlsLocked, value))
				{
					OnPropertyChanged(nameof(IsTransportEnabled));
					OnPropertyChanged(nameof(CanPickTilt));
				}
			}
		}

		/// <summary>The panes' tilt choosers: more than one tilt to pick, and the loading screen isn't up.</summary>
		public bool CanPickTilt => CanSelectTilt && !_areControlsLocked;

		private bool AllArrivedFramesSettled()
		{
			for (var i = 0; i < _frameCount && i < _frameTimes.Length; i++)
			{
				if (_frameTimes[i] is null) continue;                 // never arrived - the loop skips it too
				if (i >= Segments.Count || !Segments[i].IsDecoded) return false;
				if (!Segments[i].HasNoData && !IsFrameFillBuilt(i)) return false;
			}
			return true;
		}

		// -- Past Event Viewer --------------------------------------------------------------------
		// A second radar "mode": instead of the live loop (recent volumes + a near-real-time frame
		// that auto-refreshes), replay a fixed historical window the user picks. Same loop machinery
		// (decode/render/scrub/play), but no live poll and no auto-refresh. The site is picked in the
		// normal Radar Sites list; this just supplies the time window + a Load action.

		/// <summary>Durations offered for a past-event window (label + minutes).</summary>
		public IReadOnlyList<string> PastEventDurationOptions { get; } =
			PastEventMinutesByIndex.Select(LongLengthLabel).ToArray();
		// Important: Mirrored by SavedEventLeg.AllowedDurationMinutes (internal so the test can hold the two in step).
		// EVERY HALF HOUR from 30 min to 12 h (the user's call, 2026-12-07: the Timeframe window's strip and End picker
		// set any half-hour length). It was 30m, 1h, 2h, 3h, 6h, 12h; settings and saved events store MINUTES, so they map.
		internal static readonly int[] PastEventMinutesByIndex = Enumerable.Range(1, 24).Select(i => i * 30).ToArray();

		// "30 min", "1 hour", "1 h 30 min", "2 hours".
		private static string LongLengthLabel(int minutes) =>
			minutes < 60 ? $"{minutes} min"
			: minutes % 60 != 0 ? $"{minutes / 60} h {minutes % 60} min"
			: minutes == 60 ? "1 hour" : $"{minutes / 60} hours";

		// "30m", "1h", "1h30", "2h".
		private static string ShortLengthLabel(int minutes) =>
			minutes < 60 ? $"{minutes}m" : minutes % 60 != 0 ? $"{minutes / 60}h{minutes % 60}" : $"{minutes / 60}h";
		// The cap on frames loaded is NOT a constant any more: it is the user's Radar memory budget (Memory.FrameCap,
		// RadarMemoryBudget) at the panes' products - the old fixed 40 rested on a 4 GB heap wall that was measured not
		// to bind (2026-10-08). Event windows keep every pass up to it; longer windows are thinned to it (ReplayFramePlan).

		/// <summary>The PastCast frame cap for what the visible panes show now (Radar memory budget).</summary>
		internal int PastEventFrameCap() => Memory.FrameCap(VisibleLoopProducts());

		/// <summary>Products every loaded frame builds for the visible panes (trio + each distinct dual-pol product).</summary>
		internal int VisibleLoopProducts() =>
			RadarMemoryBudget.ProductsFor(Panes.Take(VisiblePaneCount).Select(p => p.ProductId));

		// "Pane change after a big load": the user's call is LOG ONLY (no prompt, no reload) - the next Load re-plans.
		// One line when the visible panes now cost more than the budget holds for the loaded PastCast loop.
		private void NoteLoopMemory(string why)
		{
			if (!IsPastEventMode || Segments.Count == 0) { return; }
			var products = VisibleLoopProducts();
			var mb = RadarMemoryBudget.EstimatedMb(Segments.Count, products);
			if (mb <= Memory.BudgetGb * 1024) { return; }
			RadarDiagnostics.Log("vm", "memory", ("event", "loop.overBudget"), ("why", why), ("frames", Segments.Count),
				("products", products), ("estMb", (int)mb), ("budgetMb", (int)(Memory.BudgetGb * 1024)));
		}

		/// <summary>Year choices for the date picker (1991 = start of the decodable WSR-88D archive).</summary>
		public IReadOnlyList<int> PastEventYearOptions { get; } =
			Enumerable.Range(PastEventStartYear, DateTime.Now.Year - PastEventStartYear + 1).ToList();

		// Important: There are no Month/Day OPTION lists: the form is a DatePicker bound through the PastEventDate
		// facade, so only the three INDEX properties below survive (the engine + the two overlay VMs read
		// them by name). A month/day combo would need its list back.

		/// <summary>Selected year index (into <see cref="PastEventYearOptions"/>).</summary>
		public int PastEventYearIndex
		{
			get => _pastEventYearIndex;
			set
			{
				var c = Math.Clamp(value, 0, PastEventYearOptions.Count - 1);
				if (SetProperty(ref _pastEventYearIndex, c)) { OnReplaySelectionChanged(); }
			}
		}

		/// <summary>Selected month index (0-11).</summary>
		public int PastEventMonthIndex
		{
			get => _pastEventMonthIndex;
			set
			{
				var c = Math.Clamp(value, 0, 11);
				if (SetProperty(ref _pastEventMonthIndex, c)) { OnReplaySelectionChanged(); }
			}
		}

		/// <summary>Selected day index (0-30).</summary>
		public int PastEventDayIndex
		{
			get => _pastEventDayIndex;
			set
			{
				var c = Math.Clamp(value, 0, 30);
				if (SetProperty(ref _pastEventDayIndex, c)) { OnReplaySelectionChanged(); }
			}
		}

		// Once a replay window has been loaded (Load pressed with data found), the window is "armed":
		// after that, picking another site auto-loads the SAME window for it (like the live loop's
		// click-to-load), instead of forcing the user back into the flyout. Reset on mode change.
		private bool _pastWindowLoaded;

		/// <summary>
		/// When true, the app is in historical-replay mode: live controls gray out, a site pick targets
		/// the Load action (until a window is armed, then it auto-loads), and toggling off clears to idle.
		/// </summary>
		public bool IsPastEventMode
		{
			get => _isPastEventMode;
			set
			{
				if (!SetProperty(ref _isPastEventMode, value))
				{
					return;
				}

				ClearReplayWindowLoaded(); // re-arm from scratch each time the mode is toggled
				RefreshSiteEra();          // retired sites: hidden live, dated in replay
				OnPropertyChanged(nameof(IsTransportEnabled)); // the transport gate differs by mode (PastCast enables earlier)
				OnPropertyChanged(nameof(CanForceLiveCheck));  // replay has no live frame to check
				// The offered tilts depend on the mode, not just the radar: a live loop shows only the
				// tilts the chunks feed can serve fresh, while replay (all-historical) offers the whole
				// VCP. Rebuild from the last-known VCP now rather than waiting for a frame to land.
				UpdateTiltOptions(null);
				// Both directions clear to a clean slate (entering: drop the live loop; leaving:
				// drop the replay loop and go idle). Setting "None" routes through the mode-aware
				// SelectedRadarOption setter, which clears the loop without starting anything.
				SelectedRadarOption = RadarOptions[0];
				SetReplayReadout(status: value ? NothingLoadedStatus : string.Empty);
				// Leaving replay: restore the LIVE site availability promptly (the status loop skips its
				// pushes while in past mode, so it wouldn't refresh the markers for up to ~10 min).
				// Important: The rows still hold the TIMEFRAME's availability - grey them first so PastCast dots are
				// never read as live ones, even if the live pass fails.
				// Entering: no site check at all - every site "Not checked" until you load it (PASTCAST availability).
				if (!value)
				{
					_ = ResetThenRefreshLiveSiteStatusAsync();
				}
				else
				{
					EnterPastCastSiteStatus();
				}
			}
		}

		/// <summary>Start time-of-day of the replay window (bound to a TimePicker, local time).</summary>
		public TimeSpan PastEventTime
		{
			get => _pastEventTime;
			set { if (SetProperty(ref _pastEventTime, value)) { OnReplaySelectionChanged(); } }
		}

		/// <summary>The replay window's UTC start, reconstructed from the Year/Month/Day/time controls
		/// (local midnight for the selected date + the start time-of-day, then to UTC; the day is clamped to
		/// the month's length). This VM owns the replay-date state, so overlays keyed to the replay date (the
		/// historical outlook, storm reports) read the instant from here rather than each re-deriving it.
		/// <see cref="LoadSelectedPastEventAsync"/> keeps its own inline copy because it also needs the end.</summary>
		internal DateTimeOffset ReplayStartUtc() => ReplayStartLocal().ToUniversalTime();

		/// <summary>The same instant in LOCAL time - what the Timeframe card shows, and the only form the
		/// user ever sees. <see cref="ReplayStartUtc"/> is this converted; both exist so the conversion
		/// happens in exactly one place.</summary>
		private DateTimeOffset ReplayStartLocal()
		{
			var year = PastEventYearOptions[_pastEventYearIndex];
			var month = _pastEventMonthIndex + 1;
			var day = Math.Min(_pastEventDayIndex + 1, DateTime.DaysInMonth(year, month));
			var localMidnight = new DateTimeOffset(year, month, day, 0, 0, 0,
				TimeZoneInfo.Local.GetUtcOffset(new DateTime(year, month, day)));
			return localMidnight + _pastEventTime;
		}

		/// <summary>Selected window-duration index (into <see cref="PastEventDurationOptions"/>).</summary>
		public int PastEventDurationIndex
		{
			get => _pastEventDurationIndex;
			set
			{
				var clamped = Math.Clamp(value, 0, PastEventMinutesByIndex.Length - 1);
				if (SetProperty(ref _pastEventDurationIndex, clamped)) { OnReplaySelectionChanged(); }
			}
		}

		// -- The replay window as ONE selection: the Timeframe card -------------------------------
		// The PastCast window shows a SUMMARY CARD above the pickers. The card previews what Load WILL do
		// (PastEventDateText / PastEventRangeText, both derived live from the pickers), and its footer
		// reports whether that is what is actually on the map (HasLoadedReplayWindow +
		// IsReplaySelectionDirty). Everything in this block feeds that card.
		//
		// Important: WHY THE CARD NEEDS A DIRTY FLAG. PastEventStatus is written once, by the load, and describes
		// the window that WAS loaded. Touch any picker afterwards and the card would be previewing one
		// window while claiming another is on screen. The dirty flag is what lets it say so instead.

		/// <summary>
		/// The replay date as a single value, for a calendar picker.
		/// </summary>
		/// <remarks>
		/// Important: THIS IS A FACADE OVER THE THREE INDEX PROPERTIES, NOT A REPLACEMENT FOR THEM. The indices are
		/// read directly by <c>RadarLoopEngine</c> and subscribed to BY NAME by both
		/// <c>StormReportsViewModel</c> and <c>PastOutlookViewModel</c>; swapping them for one date would
		/// reach into the parked radar engine for what is a form-layout change. The calendar writes a date
		/// here, and everything downstream still reads the indices exactly as it did.
		/// <para>Important: It raises ONLY the index properties that actually changed. Both overlay view models
		/// re-fetch on any of those three names, so raising all three for a one-day move would kick off
		/// three refreshes where one is needed.</para>
		/// <para>A null (a cleared picker) is IGNORED rather than treated as a date: there is no such thing
		/// as a replay with no date, and the last good one is a better answer than an empty control.</para>
		/// <para>Important: IT MUST HAND BACK THE SAME FRAME IT IS GIVEN - see <see cref="LocalMidnight"/>. This
		/// property STACK-OVERFLOWED the app when the getter emitted a zero offset: CalendarDatePicker works
		/// in LOCAL time, so a UTC-midnight value came back as the previous evening, the binding wrote the
		/// earlier day in, the getter emitted THAT at zero offset, and the two walked backwards a day per
		/// round trip - synchronously, through the binding, so it blew the stack rather than merely landing
		/// on the wrong date.</para>
		/// </remarks>
		public DateTimeOffset? PastEventDate
		{
			get
			{
				var local = ReplayStartLocal();
				return LocalMidnight(local.Year, local.Month, local.Day);
			}
			set
			{
				// Important: RE-ENTRANCY GUARD, and it is not belt-and-braces. Raising below makes the binding read
				// the getter and push the result straight back into this setter; if those two ever disagree
				// again the recursion is unbounded, and a StackOverflowException cannot be caught - it takes
				// the process with it. The frame fix above is the real answer; this is what keeps a future
				// mismatch to a picker that will not move.
				if (value is not { } date || _settingPastEventDate)
				{
					return;
				}

				_settingPastEventDate = true;
				try
				{
					ApplyPastEventDate(date);
				}
				finally
				{
					_settingPastEventDate = false;
				}
			}
		}

		private bool _settingPastEventDate;

		// Important: The incoming value's OWN date parts are used as-is, with no time-zone conversion: it is a
		// calendar day, not an instant. Converting a zero-offset midnight to local time would move it to the
		// previous day, which is exactly the shift that caused the overflow.
		private void ApplyPastEventDate(DateTimeOffset date)
		{
			var yearIndex = Math.Clamp(date.Year - PastEventStartYear, 0, PastEventYearOptions.Count - 1);
			var changed = false;

			if (_pastEventYearIndex != yearIndex)
			{
				_pastEventYearIndex = yearIndex;
				OnPropertyChanged(nameof(PastEventYearIndex));
				changed = true;
			}

			if (_pastEventMonthIndex != date.Month - 1)
			{
				_pastEventMonthIndex = date.Month - 1;
				OnPropertyChanged(nameof(PastEventMonthIndex));
				changed = true;
			}

			if (_pastEventDayIndex != date.Day - 1)
			{
				_pastEventDayIndex = date.Day - 1;
				OnPropertyChanged(nameof(PastEventDayIndex));
				changed = true;
			}

			if (changed)
			{
				OnReplaySelectionChanged();
			}
		}

		/// <summary>
		/// A calendar day as LOCAL midnight - the one frame every date this view model hands a picker is
		/// expressed in.
		/// </summary>
		/// <remarks>
		/// Important: THE OFFSET IS THE WHOLE POINT. CalendarDatePicker interprets and returns local time, so a date
		/// handed to it at any other offset comes back as a different calendar day; see the overflow note on
		/// <see cref="PastEventDate"/>. Min, Max and the selected date all go through here so they cannot
		/// disagree about which day they mean.
		/// <para>Important: Built from PARTS, never from a <see cref="DateTime"/>: the
		/// <c>DateTimeOffset(DateTime, TimeSpan)</c> constructor THROWS when the DateTime's Kind is Local and
		/// the offset is not the machine's own, which crashed the panel on open once already.</para>
		/// </remarks>
		private static DateTimeOffset LocalMidnight(int year, int month, int day) =>
			new(year, month, day, 0, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(year, month, day)));

		/// <summary>Earliest date the calendar offers - the archive's first day with a loadable volume.</summary>
		public DateTimeOffset PastEventMinDate
		{
			get
			{
				var first = Services.Level2RadarService.ArchiveFirstDay;
				return LocalMidnight(first.Year, first.Month, first.Day);
			}
		}

		/// <summary>Latest date the calendar offers: today. Important: Without a bound a calendar will happily
		/// offer 2087, which the three year/month/day combos could never express - the constraint used to
		/// live in the year list, so it has to be restated here.
		/// <para>Important: Goes through <see cref="LocalMidnight"/> like every other date here - same frame, same
		/// parts-based construction, same two traps avoided.</para></summary>
		public DateTimeOffset PastEventMaxDate
		{
			get
			{
				var today = DateTime.Today;
				return LocalMidnight(today.Year, today.Month, today.Day);
			}
		}

		/// <summary>Short labels for the same durations, for the Timeframe card's segmented picker.
		/// Important: Kept beside <see cref="PastEventDurationOptions"/> and <c>PastEventMinutesByIndex</c>: all
		/// three are indexed by <see cref="PastEventDurationIndex"/>, same order and same length, so they
		/// only stay in step if they stay together.</summary>
		public IReadOnlyList<string> PastEventDurationShortLabels { get; } =
			PastEventMinutesByIndex.Select(ShortLengthLabel).ToArray();

		/// <summary>The selected date, as the card's headline ("Tue May 24, 2011" - Settings -> Units -> Date).</summary>
		public string PastEventDateText => UnitFormat.Day(ReplayStartLocal().DateTime, weekday: true);

		/// <summary>The selected window, as the card's second line ("5:00 PM -> 7:00 PM"). Derived from the
		/// pickers, so it previews what Load will do rather than reporting what was loaded.</summary>
		public string PastEventRangeText
		{
			get
			{
				var start = ReplayStartLocal();
				var end = start.AddMinutes(PastEventMinutesByIndex[_pastEventDurationIndex]);
				return $"{UnitFormat.Clock(start)} → {UnitFormat.Clock(end)}";
			}
		}

		/// <summary>Whether a replay window has been loaded (or armed) this session.</summary>
		public bool HasLoadedReplayWindow => _pastWindowLoaded;

		/// <summary>
		/// Whether the pickers now describe a DIFFERENT window from the one that was loaded - so the card
		/// can offer Load again instead of reporting a frame count for a window you have since edited away.
		/// </summary>
		/// <remarks>Important: Also true for a load CANCELLED from the loop holding gate (<see cref="MarkReplayIncomplete"/>):
		/// the window on the map is the pickers' window, but only part of it - so Load stays lit ("Load again to
		/// resume").</remarks>
		public bool IsReplaySelectionDirty =>
			_pastWindowLoaded
			&& (_replayIncomplete || _loadedWindowDurationIndex != _pastEventDurationIndex || _loadedWindowStartUtc != ReplayStartUtc());

		// The loaded window is only PART-loaded (Cancel load kept the lit run). Cleared by any full load / clear.
		private bool _replayIncomplete;

		/// <summary>Cancel load kept a partial loop: Load stays enabled to resume it.</summary>
		internal void MarkReplayIncomplete()
		{
			_replayIncomplete = true;
			OnPropertyChanged(nameof(IsReplaySelectionDirty));
		}

		/// <summary>
		/// The UTC start of the window that was actually LOADED, or null if none has been. Distinct from
		/// <see cref="ReplayStartUtc"/>, which follows the PICKERS and so describes what Load would do next.
		/// </summary>
		/// <remarks>
		/// Important: Overlays keyed to the replay day (the storm reports) must read THIS, not the pickers: between
		/// editing a date and pressing Load the two disagree, and an overlay following the pickers would be
		/// describing a day that is not on the map.
		/// </remarks>
		public DateTimeOffset? LoadedReplayStartUtc => _loadedWindowStartUtc;

		/// <summary>The UTC end of the LOADED window (start + its duration), or null if none has been. Same
		/// rule as <see cref="LoadedReplayStartUtc"/> - the damage-survey overlay filters to this span.</summary>
		public DateTimeOffset? LoadedReplayEndUtc =>
			_loadedWindowStartUtc is { } start && _loadedWindowDurationIndex >= 0
				? start.AddMinutes(PastEventMinutesByIndex[_loadedWindowDurationIndex])
				: null;

		// What the last load actually loaded, for the comparison above.
		private DateTimeOffset? _loadedWindowStartUtc;
		private int _loadedWindowDurationIndex = -1;

		/// <summary>Record that the current selection is now the loaded (or armed) window. Called by the
		/// loop engine from both of its success paths - arming without a site, and a real load.</summary>
		internal void MarkReplayWindowLoaded()
		{
			_pastWindowLoaded = true;
			_replayIncomplete = false;
			_loadedWindowStartUtc = ReplayStartUtc();
			_loadedWindowDurationIndex = _pastEventDurationIndex;
			OnPropertyChanged(nameof(LoadedReplayStartUtc));
			OnPropertyChanged(nameof(LoadedReplayEndUtc));
			OnPropertyChanged(nameof(HasLoadedReplayWindow));
			OnPropertyChanged(nameof(IsReplaySelectionDirty));
			RaiseLoadedReplayReadouts();
			RefreshSiteEra();
		}

		// Forget the loaded window (leaving or re-entering replay mode). Nothing is loaded, so nothing can
		// be dirty.
		private void ClearReplayWindowLoaded()
		{
			LoopGate.Dismiss(); // mode toggle / Clear / a different site: no load is being held any more
			_pastWindowLoaded = false;
			_replayIncomplete = false;
			_loadedWindowStartUtc = null;
			_loadedWindowDurationIndex = -1;
			OnPropertyChanged(nameof(LoadedReplayStartUtc));
			OnPropertyChanged(nameof(LoadedReplayEndUtc));
			OnPropertyChanged(nameof(HasLoadedReplayWindow));
			OnPropertyChanged(nameof(IsReplaySelectionDirty));
			RaiseLoadedReplayReadouts();
			RefreshSiteEra();
		}

		// -- The PastCast HEADER: what is LOADED, never what the pickers say -----------------------------
		// The header row mirrors NowCast's (name over a date line). Its date line describes the LOADED window
		// (LoadedReplayStartUtc) - the pickers lock while one is loaded, and before one is, it shows a dimmed placeholder.

		/// <summary>The loaded window's date ("Tuesday May 24, 2011" - the date part per Settings -> Units -> Date), or the placeholder.</summary>
		public string LoadedReplayDateText =>
			_loadedWindowStartUtc is { } start
				? start.ToLocalTime().ToString("dddd") + " " + UnitFormat.Day(start.ToLocalTime().DateTime)
				: "No replay date";

		// (The window's times, LoadedReplayRangeDigits / Suffix, went 2026-12-08 with the header readout that showed them:
		// the Casting card already says what is loaded.)

		private void RaiseLoadedReplayReadouts()
		{
			OnPropertyChanged(nameof(LoadedReplayDateText));
		}

		/// <summary>
		/// PastCast's Clear: forget the loaded window (yours or a played saved event), drop its loop and its site,
		/// and unlock the pickers. <paramref name="keepPickers"/> (a CUSTOM window - the user's call, 2026-10-26)
		/// leaves the date + start where the user put them; otherwise (a played saved event) they go to NOW (the
		/// user's call, 2026-10-01). The window length is kept either way.
		/// </summary>
		/// <remarks>Important: Moving the pickers is also what un-picks a saved event (SavedEventsViewModel watches them).
		/// The start rounds DOWN to 5 minutes, the TimePicker's increment.</remarks>
		public void ClearReplay(bool keepPickers = false)
		{
			if (!_isPastEventMode)
			{
				return;
			}
			ClearReplayWindowLoaded();
			// Important: NO SITE after a Clear (the user's call, 2026-10-02): unselect it. With the window already cleared, the
			// setter's PastCast branch runs SelectPastSiteAsync(null) - loop gone, map marker unselected.
			if (_selectedRadarOption is null)
			{
				_pastSiteSelect = _engine.SelectPastSiteAsync(null);
			}
			else
			{
				SelectedRadarOption = null;
			}
			if (!keepPickers)
			{
				var now = DateTime.Now;
				ApplyPastEventDate(LocalMidnight(now.Year, now.Month, now.Day));
				PastEventTime = new TimeSpan(now.Hour, now.Minute - now.Minute % 5, 0);
			}
			SetReplayReadout(status: NothingLoadedStatus);
		}

		/// <summary>The status line with nothing loaded (mode entry, Clear).</summary>
		private const string NothingLoadedStatus = "Pick a site and a timeframe, then Set Timeframe.";

		// -- Saved events: the two seams SavedEventsViewModel drives ------------------------------
		// A saved event is the pickers' three values plus a site, so applying one is just writing those -
		// through the SAME setters a hand edit uses, so the card, the dirty flag and the persisted
		// selection all follow without a parallel path.

		/// <summary>
		/// Puts a saved window into the pickers. <paramref name="startUtc"/> is converted to local time HERE
		/// and nowhere else (the pickers are local; a saved event is UTC).
		/// </summary>
		/// <remarks>
		/// Important: The date goes through <see cref="LocalMidnight"/> like every other date handed to the calendar -
		/// see the stack-overflow note on <see cref="PastEventDate"/>.
		/// Important: A duration the picker doesn't offer leaves the window length ALONE rather than snapping to the
		/// nearest one; the library refuses such a leg, so this is only a guard.
		/// </remarks>
		internal void ApplyReplayWindow(DateTimeOffset startUtc, int durationMinutes, DateTimeOffset? focusUtc = null)
		{
			// The moment the window is FOR (a saved event's key), tied to THIS window: a load of any other window ignores it.
			_replayFocus = focusUtc is { } f ? (startUtc, durationMinutes, f) : null;
			var local = startUtc.ToLocalTime();
			ApplyPastEventDate(LocalMidnight(local.Year, local.Month, local.Day));
			PastEventTime = new TimeSpan(local.Hour, local.Minute, 0);
			var index = Array.IndexOf(PastEventMinutesByIndex, durationMinutes);
			if (index >= 0)
			{
				PastEventDurationIndex = index;
			}
		}

		// A saved event's key moment and the window it came with (ApplyReplayWindow). When a replay window has more 0.5 deg
		// passes than the frame cap, the loop keeps every pass and trims the span around this (ReplayFramePlan).
		private (DateTimeOffset StartUtc, int Minutes, DateTimeOffset FocusUtc)? _replayFocus;

		// The focus for a load of [startUtc, +minutes): the saved event's key if that is the window it came with, else null.
		internal DateTimeOffset? ReplayFocusFor(DateTimeOffset startUtc, int minutes) =>
			_replayFocus is { } f && f.StartUtc == startUtc && f.Minutes == minutes ? f.FocusUtc : null;

		// The not-armed site pick's clear (SelectPastSiteAsync), so a follow-up load can wait for it.
		private Task _pastSiteSelect = Task.CompletedTask;

		/// <summary>
		/// Selects a replay site (when given) and loads the pickers' window at it - EXACTLY ONE load.
		/// </summary>
		/// <remarks>
		/// Important: <b>Why this isn't just <c>SelectedRadarOption = option</c>:</b> that setter's behaviour depends on
		/// hidden state - once a window is loaded it auto-loads the new site, otherwise it only clears and
		/// highlights. So a DIFFERENT site first forgets the loaded window (always the clear-only path), the
		/// clear is AWAITED, and then one explicit load runs. Without the await, the clear's
		/// <c>ClearRadarAsync</c> could land after the new loop had begun drawing.
		/// Important: The SAME site skips straight to the load - which the engine treats as a fresh replay, the same as
		/// pressing Load. Loaded and already matching = nothing to do (the archive day is immutable).
		/// Important: The pickers must already hold the window: callers apply it FIRST.
		/// </remarks>
		internal async Task<bool> LoadReplayAtSiteAsync(RadarOption? option)
		{
			if (!_isPastEventMode)
			{
				return false;
			}

			if (option is not null && !ReferenceEquals(_selectedRadarOption, option))
			{
				ClearReplayWindowLoaded();
				SelectedRadarOption = option;
				await _pastSiteSelect;
			}
			else if (_pastWindowLoaded && !IsReplaySelectionDirty)
			{
				return true;
			}

			return await LoadSelectedPastEventAsync();
		}

		// Any change to date, start time or duration moves the card's preview AND can make it disagree with
		// what is loaded. One hook, called from every one of those setters, so a new field can never be
		// added that updates the pickers but not the card.
		private void OnReplaySelectionChanged()
		{
			// Changing the timeframe answers an error ("...or change timeframe"): Set Timeframe reads normally again.
			if (HasReplayError) { ReplayError = string.Empty; }
			OnPropertyChanged(nameof(PastEventDate));
			OnPropertyChanged(nameof(PastEventDateText));
			OnPropertyChanged(nameof(PastEventRangeText));
			OnPropertyChanged(nameof(IsReplaySelectionDirty));
			PersistPastCastSelection();
			RefreshSiteEra(); // dialling the date can bring a retired site into (or out of) range
		}

		// -- The chosen timeframe SURVIVES A RESTART ----------------------------------------------
		// Reopening PastCast offers the event you were last watching. The pair below is the whole feature:
		// the ctor restores, and the one selection hook above persists.
		//
		// Important: IT FOLLOWS THE PICKERS, NOT THE LOAD. Anything you dial in is remembered whether or not you
		// pressed Load - "chosen" is the selection, and a half-set window you were about to load is a
		// better thing to come back to than the one before it. Nothing about the loaded state is persisted:
		// a restored selection is NOT loaded, so the card correctly opens on "Not loaded yet".
		//
		// Important: Settings store VALUES (a calendar day, minutes past midnight, a window length), never the
		// picker INDICES - see the AppSettings block for why. So both directions convert.

		// Pull the last chosen timeframe out of settings, into the picker fields. Important: Ctor-time only: it
		// writes the FIELDS, not the properties, so nothing raises and nothing persists straight back.
		// Every value is validated independently - one unparseable entry falls back to that field's own
		// default rather than discarding the rest of the selection.
		private void RestorePastCastSelection()
		{
			var stored = _settings.Settings;

			if (DateOnly.TryParseExact(stored.PastCastDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
				DateTimeStyles.None, out var date))
			{
				// Clamp to what the calendar actually offers (PastEventMinDate...PastEventMaxDate). A persisted
				// date can only land outside it if the machine clock moved or the file was hand-edited.
				var earliest = Services.Level2RadarService.ArchiveFirstDay;
				var today = DateOnly.FromDateTime(DateTime.Today);
				if (date < earliest) { date = earliest; }
				if (date > today) { date = today; }

				_pastEventYearIndex = Math.Clamp(date.Year - PastEventStartYear, 0, PastEventYearOptions.Count - 1);
				_pastEventMonthIndex = date.Month - 1;
				_pastEventDayIndex = date.Day - 1;
			}

			if (stored.PastCastStartMinutes is >= 0 and < 24 * 60)
			{
				_pastEventTime = TimeSpan.FromMinutes(stored.PastCastStartMinutes);
			}

			// A length the picker no longer offers keeps the default duration - never the nearest match,
			// which would silently load a different window than the one that was saved.
			var durationIndex = Array.IndexOf(PastEventMinutesByIndex, stored.PastCastDurationMinutes);
			if (durationIndex >= 0)
			{
				_pastEventDurationIndex = durationIndex;
			}
		}

		// Write the current selection back. Cheap to call on every keystroke of a date scrub: the settings
		// service debounces its own save (~500 ms), so this only ever sets three properties.
		private void PersistPastCastSelection()
		{
			// Important: The DATE comes from ReplayStartLocal, not from the raw indices, because that is where the
			// day is clamped to the month's length - so what lands in settings is always a real calendar day.
			var local = ReplayStartLocal();
			var stored = _settings.Settings;
			stored.PastCastDate = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
			stored.PastCastStartMinutes = (int)_pastEventTime.TotalMinutes;
			stored.PastCastDurationMinutes = PastEventMinutesByIndex[_pastEventDurationIndex];
		}

		/// <summary>The load's full status sentence (loading / loaded N frames / errors) - the readouts below are
		/// what's SHOWN; this is their hover hint and the diagnostic record.</summary>
		public string PastEventStatus
		{
			get => _pastEventStatus;
			private set => SetProperty(ref _pastEventStatus, value);
		}

		// -- The load's READOUTS on PastCast's buttons (the user's design, 2026-10-01) ---------------------
		// An ERROR rides IN the Set Timeframe button (two lines: the error, then the retry hint) and only while
		// there is one; otherwise, once a window is loaded, the button carries the readout (2026-10-02): a NUMBER +
		// CAPTION + site ("28 frames loaded, KTLX"), or a caption alone ("Loading...", "Select a site"). Important: ONE setter writes all three
		// (SetReplayReadout), so no path can leave a stale error beside a fresh count.

		private string _replayError = string.Empty;
		/// <summary>The load's error, short ("No KTLX data for timeframe"); empty = none.</summary>
		public string ReplayError { get => _replayError; private set { if (SetProperty(ref _replayError, value)) { OnPropertyChanged(nameof(HasReplayError)); } } }

		/// <summary>Whether Set Timeframe is showing an error.</summary>
		public bool HasReplayError => _replayError.Length > 0;

		private string _replayCount = string.Empty;
		/// <summary>The space above Clear: the big number ("28"); empty = none.</summary>
		public string ReplayCount { get => _replayCount; private set => SetProperty(ref _replayCount, value); }

		private string _replayCaption = string.Empty;
		/// <summary>The space above Clear: the caption ("frames loaded", "Loading...", "Select a site"); empty = none.</summary>
		public string ReplayCaption { get => _replayCaption; private set => SetProperty(ref _replayCaption, value); }

		private string _replaySite = string.Empty;
		/// <summary>The space above Clear: the LOADED site under the count ("KTLX"); empty = none.</summary>
		public string ReplaySite { get => _replaySite; private set => SetProperty(ref _replaySite, value); }

		/// <summary>The space above Clear with a timeframe set and no site.</summary>
		internal const string SelectASite = "Select a site";

		/// <summary>Set the readouts together (and the status sentence when given).</summary>
		internal void SetReplayReadout(string error = "", string count = "", string caption = "", string site = "", string? status = null)
		{
			ReplayError = error;
			ReplayCount = count;
			ReplayCaption = caption;
			ReplaySite = site;
			if (status is not null) { PastEventStatus = status; }
		}

		// -- User-tunable loop settings. Important: The three OPTION LISTS these indices used to point into are
		//    GONE with the Radar Loop tool window that hosted the combos - only the index properties and
		//    their *ByIndex tables survive, so each setting sits at its default. Re-surfacing any of them
		//    means a new list beside its *ByIndex table (the two are indexed alike and must move together).

		/// <summary>Selected loop-length index; changing it rebuilds the loop at the new length.</summary>
		public int LoopLengthIndex
		{
			get => _loopLengthIndex;
			set
			{
				var clamped = Math.Clamp(value, 0, LoopLengthByIndex.Length - 1);
				if (SetProperty(ref _loopLengthIndex, clamped) && _selectedRadarOption?.Site is { } site)
				{
					_ = _engine.StartRadarLoopAsync(site);
				}
			}
		}

		/// <summary>Selected update-interval index; applied on the next live poll (no reload).</summary>
		public int RefreshIntervalIndex
		{
			get => CurrentIntervalIndex;
			set
			{
				var clamped = Math.Clamp(value, 0, RefreshSecondsByIndex.Length - 1);
				if (clamped == CurrentIntervalIndex) return;
				_settings.Settings.LivePollSeconds = (int)RefreshSecondsByIndex[clamped];
				OnPropertyChanged();
			}
		}

		/// <summary>Selected playback-speed index; applied on the next animation tick.</summary>
		public int PlaybackSpeedIndex
		{
			get => _playbackSpeedIndex;
			set
			{
				var clamped = Math.Clamp(value, 0, PlaybackMsByIndex.Length - 1);
				SetProperty(ref _playbackSpeedIndex, clamped);
			}
		}

		/// <summary>Whether all loop frames have finished decoding (enables play + scrubber).</summary>
		public bool IsLoopReady
		{
			get => _isLoopReady;
			private set
			{
				if (!SetProperty(ref _isLoopReady, value))
				{
					return;
				}

				OnPropertyChanged(nameof(RadarLoadingText));
				OnPropertyChanged(nameof(IsTransportEnabled)); // NowCast gates the transport on this

				// The whole loop is decoded. Velocity/SRV building and the storm-motion compute were already
				// armed right after first paint (see the load paths) - per docs/radar-loop-flow.md Rule 3
				// (a filled frame is complete) they ride the backfill's ONE decode per frame, not a second
				// pass here. All that's left is the tilt-switch raw prefetch.
				if (value && _frameCount > 0)
				{
					_engine.StartTiltPrefetch();
				}
			}
		}

		// PastCast enables the transport once this many reflectivity frames have decoded - replay loops can
		// be long (a 3 h window ~ 36 frames), so waiting for the WHOLE loop (as NowCast does) is too slow.
		// Safe because the scrubber is clamped to MaxReachableFrame (you can only reach decoded frames).
		private const int PastCastEarlyReadyFrames = 3;

		/// <summary>Whether the transport controls (play / prev / next, scrubber, product selector, inspect)
		/// are enabled. NowCast waits for the WHOLE reflectivity loop (<see cref="IsLoopReady"/>) since it's
		/// short; PastCast enables EARLY - once the first few refl frames decode - because replay loops can be
		/// long. Both gate on REFLECTIVITY readiness only (velocity/SRV/dual-pol build later and are handled
		/// per-frame by <see cref="MaxReachableFrame"/>).</summary>
		/// Important: False while the loading screen is up (<see cref="AreControlsLocked"/>).
		public bool IsTransportEnabled =>
			!_areControlsLocked && (_isPastEventMode
				? _frameCount > 0 && (_readyCount >= System.Math.Min(PastCastEarlyReadyFrames, _frameCount) || _isLoopReady)
				: _isLoopReady);

		/// <summary>The furthest frame the scrubber / step may reach: the contiguous-from-left frontier of
		/// frames that are decoded AND whose ACTIVE product is displayable (<see cref="IsFrameDisplayReady"/>),
		/// so you can't scrub onto a not-yet-built frame of a slower product. Reflectivity is always
		/// display-ready, so this is the decoded range; a slower product's range grows as it builds, and in
		/// PastCast the decoded range itself grows with the backfill. Never below the current frame (so the
		/// frame you're on - e.g. the first-paint frame - is never yanked back). Read on demand at seek/step.</summary>
		public int MaxReachableFrame
		{
			get
			{
				var frontier = -1;
				for (var i = 0; i < _frameCount; i++)
				{
					if (i < Segments.Count && Segments[i].IsMissing) continue; // a scan the archive lacks: step over it
					if (i < Segments.Count && Segments[i].IsDecoded && IsFrameDisplayReady(i)) frontier = i;
					else break;
				}
				var max = System.Math.Max(frontier, _currentFrameIndex);
				if (max < 0) max = 0;
				return System.Math.Min(max, MaxFrameIndex);
			}
		}

		/// <summary>Scrubber maximum: the last frame index (0-based).</summary>
		public int MaxFrameIndex => _frameCount > 0 ? _frameCount - 1 : 0;

		/// <summary>The loop frame currently shown (0 = oldest, MaxFrameIndex = newest).</summary>
		public double CurrentFrameIndex
		{
			get => _currentFrameIndex;
			set
			{
				var clamped = (int)Math.Round(value < 0 ? 0 : (value > MaxFrameIndex ? MaxFrameIndex : value));
				if (!SetProperty(ref _currentFrameIndex, clamped))
				{
					return;
				}

				OnPropertyChanged(nameof(CurrentFrameTimeText));
				// Refresh the card readouts (frame N/M, time) NOW rather than waiting for the 1s tick -
				// otherwise at fast playback (<=500ms/frame) the "frame N/M" line only updates every
				// other frame and visibly lags the actual loop.
				RaiseRadarReadout();

				if (_isMapReady)
				{
					_ = _mapService.ShowRadarFrameAsync(clamped);
				}
			}
		}

		/// <summary>The displayed frame's local time (shown beside the transport). Empty until that frame's
		/// time is known - load progress is conveyed by the segmented scrubber now, not text.</summary>
		public string CurrentFrameTimeText
		{
			get
			{
				var t = (_currentFrameIndex >= 0 && _currentFrameIndex < _frameTimes.Length)
					? _frameTimes[_currentFrameIndex]
					: null;
				return t is { } v ? UnitFormat.Clock(v) : ""; // Settings -> Units
			}
		}

		/// <summary>
		/// The displayed frame's volume time (UTC), or null until that frame's time is known. For overlays that
		/// follow the SCRUBBER rather than the clock (the storm cells). Raised with the radar readout - on
		/// every frame change and the readout tick - so a listener should act only when the value moves.
		/// </summary>
		public DateTimeOffset? DisplayedFrameTimeUtc =>
			_currentFrameIndex >= 0 && _currentFrameIndex < _frameTimes.Length ? _frameTimes[_currentFrameIndex] : null;

		/// <summary>Toggles loop playback (no-op until the loop is fully loaded).</summary>
		public void ToggleRadarPlay()
		{
			if (!IsTransportEnabled)
			{
				return;
			}

			IsPlaying = !_isPlaying;
		}

		/// <summary>Stops the loop: halts playback and returns to the newest frame. Important: The transport is ONE
		/// play/stop button gated on <see cref="IsTransportEnabled"/> - there is no separate Stop button to
		/// enable, so nothing tracks "engaged" (playing OR paused) as a state of its own.</summary>
		public void StopRadarLoop()
		{
			IsPlaying = false;
			CurrentFrameIndex = MaxFrameIndex; // snap back to the latest frame
		}

		/// <summary>Steps the shown frame by <paramref name="delta"/> (-1 = previous, +1 = next). Pauses
		/// playback so the step sticks (stepping is a manual seek), and keeps the loop engaged so Stop stays
		/// available. No-op until the loop is fully loaded. The CurrentFrameIndex setter clamps at the ends.</summary>
		public void StepFrame(int delta)
		{
			if (!IsTransportEnabled)
			{
				return;
			}

			if (_isPlaying)
			{
				IsPlaying = false; // pause in place so the manual step isn't immediately overwritten
			}

			// Stepping FORWARD can't pass the built frontier (onto a blank slower-product / undecoded frame);
			// stepping back is always allowed. The setter clamps to [0, MaxFrameIndex].
			var target = _currentFrameIndex + delta;
			while (target > 0 && target < MaxFrameIndex && IsMissingFrame(target)) target += delta; // step over a gap
			if (delta > 0) target = System.Math.Min(target, MaxReachableFrame);
			CurrentFrameIndex = target;
		}

		/// <summary>The archive doesn't hold this frame's scan (<see cref="RadarFrameSegment.IsMissing"/>): playback and
		/// stepping pass over it, and it counts as settled for <see cref="IsLoopReady"/>.</summary>
		internal bool IsMissingFrame(int i) => i >= 0 && i < Segments.Count && Segments[i].IsMissing;

		/// <summary>Every frame has decoded, or is known not to exist - the loop is as complete as it will get.</summary>
		internal bool AllFramesSettled()
		{
			if (_frameCount <= 0) return false;
			var missing = 0;
			for (var i = 0; i < Segments.Count && i < _frameCount; i++) if (Segments[i].IsMissing) missing++;
			return _readyCount + missing >= _frameCount;
		}

		/// <summary>Opacity (0-1) of the radar layer - the temporal windows' Radar slider. Kept while the
		/// layer is hidden, so showing it again restores this value.</summary>
		public double RadarOpacity
		{
			get => _radarOpacity;
			set
			{
				if (SetProperty(ref _radarOpacity, value) && _isMapReady)
				{
					_ = PushRadarOpacityAsync();
				}
			}
		}

		/// <summary>
		/// Show/hide the radar layer - the Radar header checkbox in the NowCast and PastCast windows. On by
		/// default; persisted (AppSettings.ShowRadarLayer, via TemporalPanePersistence).
		/// </summary>
		/// <remarks>
		/// Important: HIDING IS OPACITY 0, NOT AN UNLOAD. The loop keeps fetching and decoding underneath, so showing
		/// it again is instant - and it saves no memory. The same map command as the slider, so there is one
		/// radar opacity on the page and this VM is the only thing that decides it.
		/// </remarks>
		public bool ShowRadarLayer
		{
			get => _showRadarLayer;
			set
			{
				if (SetProperty(ref _showRadarLayer, value) && _isMapReady)
				{
					_ = PushRadarOpacityAsync();
				}
			}
		}

		// Important: The ONLY radar opacity push. The page keeps its own default (radar.js `opacity`), which is why
		// OnMapsReadyAsync pushes too: without it the page drew its default until the slider first moved,
		// and the window's readout would have described a value the map was not using.
		private Task PushRadarOpacityAsync() =>
			_mapService.SetRadarOpacityAsync(_showRadarLayer ? _radarOpacity : 0);

		// ===== Storm-Relative Velocity (SRV) storm motion ===============================================
		// SRV = base velocity - the storm motion's component along each beam, so a storm's own translation is
		// removed and rotation (mesocyclones) reads near zero. The motion is automatic - there is no manual
		// override. FIRST choice: the mean motion of the storm cells the radar tracked over the loop's span
		// (TrackedCellMotion - how the storms on screen actually moved). FALLBACK, when the span has too few
		// tracked cells (no storms, no IEM data, non-WSR-88D sites): the Bunkers right-mover from a wind
		// profile - Level III NVW, else our own FULL-VOLUME VAD in the decoder. Important: A single low tilt is too shallow for a correct
		// 0-6 km profile, so the VM hands the WebView a volume's bottom velocity tilts (EnsureVwpTiltsAsync)
		// whenever a Doppler product is in view; the WebView merges their VAD profiles -> Bunkers (per volume,
		// cached) and reports the result back via SetAutoStormMotion for the readout.
		private string _autoStormMotionText = "Auto — awaiting SRV";
		/// <summary>The wind-profile provider chain (doc 01 section 5). Null = no chain configured, in which case the
		/// local Level II VAD is used directly, exactly as before this existed.</summary>
		private readonly StormMotionService? _stormMotion;
		/// <summary>The radar's tracked storm cells (the motion's first choice). Null = skip straight to the
		/// wind-profile chain.</summary>
		private readonly IStormCellService? _stormCells;
		private string? _motionRefKey; // the FIRST-PAINT volume the loop's one storm motion is computed from
		private string? _lastVwpKey;   // the ref key we last asked the WebView to compute an auto motion for

		/// <summary>Human-readable readout of the current AUTOMATIC storm motion (e.g. "245 deg at 18 kt,
		/// Bunkers R"), updated from the decoder each time an SRV frame is built in Auto mode.</summary>
		public string AutoStormMotionText
		{
			get => _autoStormMotionText;
			private set => SetProperty(ref _autoStormMotionText, value);
		}

		/// <summary>Records the AUTOMATIC (VAD-derived) storm motion the WebView computed for a volume's
		/// full-volume wind profile - speed in m/s, direction = bearing the storm moves toward, plus the
		/// estimate's source ("Bunkers R" / "Mean wind"). When <paramref name="insufficient"/> the volume's
		/// merged profile was too shallow to trust (SRV stays at base velocity), shown as such. Refreshes the
		/// <see cref="AutoStormMotionText"/> readout.</summary>
		/// <summary>Plain-English form of the decoder's typed no-solution reason (doc 03 section 9: "storm motion is
		/// blank" must always be traceable to a named cause, never to a bare null). Unknown/empty reasons fall
		/// back to the generic wording rather than showing a raw token.</summary>
		public static string DescribeStormMotionFailure(string? why) => why switch
		{
			"shallow" => "profile too shallow",
			"foldSuspect" => "profile suspect (fold)",
			"noHead" => "no 5.5–6 km wind",
			"noTail" => "no 0–0.5 km wind",
			"fewPts" => "too few levels",
			"fewCuts" => "too few usable cuts",
			_ => "insufficient profile",
		};

		public void SetAutoStormMotion(double speedMs, double directionDeg, string? source, bool insufficient = false, string? why = null, string? tier = null)
		{
			if (insufficient)
			{
				_autoMotionWords = null;
				AutoStormMotionText = "Auto — " + DescribeStormMotionFailure(why);
				return;
			}
			// Provider and tier are different claims - see the pipeline console for the full note.
			var origin = string.IsNullOrWhiteSpace(source) ? "" : source;
			if (!string.IsNullOrWhiteSpace(tier) && !string.Equals(tier, source, StringComparison.Ordinal))
			{
				origin = string.IsNullOrEmpty(origin) ? tier! : origin + " · " + tier;
			}

			var src = string.IsNullOrWhiteSpace(origin) ? "" : " · " + origin;
			_autoMotionWords = (speedMs, directionDeg, src);
			WordAutoStormMotion();
		}

		// The last automatic motion, kept as NUMBERS so a Settings -> Units change can re-word it (display only).
		private (double SpeedMs, double DirectionDeg, string Source)? _autoMotionWords;

		private void WordAutoStormMotion()
		{
			if (_autoMotionWords is not { } m) { return; }
			AutoStormMotionText = $"{Math.Round(m.DirectionDeg)}° at {UnitFormat.SpeedFromMs(m.SpeedMs)}{m.Source}";
		}

		/// <summary>Asks the WebView to compute the loop's ONE auto storm motion (docs/radar-loop-flow.md
		/// Rules 4 & 5), from the FIRST-PAINT volume's bottom velocity tilts (<see cref="_motionRefKey"/> -
		/// newest in NowCast, oldest in PastCast, whichever we already fetched for first paint).
		///
		/// <para>Fired ONCE per loop, right after first paint (see the load paths), and again if the user turns
		/// Auto on. NOT gated on the viewed product - under the law the loop always builds velocity+SRV, so the
		/// motion always computes (Rule 3). NOT per-frame: storm motion barely varies over a loop, and a
		/// per-frame motion churned scrubbing. Until it lands the WebView renders base velocity as the SRV
		/// stand-in (Rule 4's asterisk). Guarded by <see cref="_motionRefKey"/> + the WebView's own cache so it
		/// computes at most once per loop.</para></summary>
		// True when the active product needs the loop's VAD storm motion (SRV subtracts it; velocity is its
		// always-built companion). Gates the periodic RELOAD recompute ONLY (see RequestAutoStormMotion):
		// first paint computes the motion regardless of product so SRV pre-warms in the background, but the
		// ~5-min reload skips the recompute while on reflectivity - otherwise it re-warmed the whole loop's
		// SRV every reload even with SRV off-screen (the churn: 200+ needless re-decodes a soak).
		// Important: MULTI-PANE: ANY visible pane showing velocity/SRV needs the motion - the loop has exactly
		// one (Rule 5), so one Doppler pane is enough to want it.
		private bool IsDopplerProductActive
		{
			get
			{
				for (var i = 0; i < VisiblePaneCount && i < Panes.Count; i++)
				{
					if (Panes[i].IsDoppler) return true;
				}

				return false;
			}
		}

		// gateToDoppler is set ONLY by the ~5-min reload: while browsing reflectivity we must not recompute the
		// motion + re-warm the whole loop's SRV on every reload (the churn). First paint + a switch INTO a
		// Doppler product pass false -> compute eagerly so SRV is PRE-WARMED off-screen and the switch is instant.
		// Deduped by _motionRefKey so it runs at most once per loop reference volume.
		private void RequestAutoStormMotion(bool gateToDoppler = false)
		{
			if (!_isMapReady)
			{
				return;
			}
			if (gateToDoppler && !IsDopplerProductActive)
			{
				return; // periodic reload while on reflectivity: don't recompute/churn SRV (it's not shown)
			}
			if (_selectedRadarOption?.Site is not { } site || string.IsNullOrEmpty(_motionRefKey))
			{
				return; // no reference volume yet (no loop loaded)
			}
			if (_motionRefKey == _lastVwpKey)
			{
				return; // already computed for this loop's reference volume
			}
			_lastVwpKey = _motionRefKey;
			_ = ComputeAutoStormMotionAsync(site, _motionRefKey);
		}

		/// <summary>
		/// Resolves the loop's ONE storm motion, following the provider chain of doc 01 section 5.
		/// </summary>
		/// <remarks>
		/// Important: ORDER IS THE SPEC'S, NOT A PREFERENCE. The NWS's own VAD (Level III NVW) is tried first: it is
		/// computed by the ORPG from dealiased velocity over the full volume, with QC we cannot match, and it
		/// costs ONE ~3 kB fetch. Our Level II VAD is the fallback.
		///
		/// <para>The fallback is not optional. The NVW bucket is REAL-TIME ONLY, so every PastCast replay -
		/// and any site or moment the product is missing - lands on our own retrieval.</para>
		///
		/// <para>Important: Skipping the local VAD when NVW answers is also the big perf win: it avoids
		/// EnsureVwpTiltsAsync's ~8 tilt extractions and the 8 dealiases that follow, which is the most
		/// expensive thing in the storm-motion path.</para>
		/// </remarks>
		private async Task ComputeAutoStormMotionAsync(RadarSite site, string key)
		{
			try
			{
				if (await TryTrackedCellMotionAsync(site, key))
				{
					return;
				}

				if (_stormMotion is not null)
				{
					// Important: Ask about the REFERENCE VOLUME's time, not whatever is loaded right now. In replay this
					// fires straight after first paint, and replay paints OLDEST-first - so the only loaded
					// frame is the far end of the window from the volume we are actually computing for. Using
					// the loaded time there would query the product ~3 h away, fall outside the provider's
					// age tolerance, and silently never use NVW on a recent replay.
					var when = Services.Level2RadarService.ParseVolumeTime(key)?.UtcDateTime
						?? NewestLoadedFrameTime?.UtcDateTime
						?? DateTime.UtcNow;
					var resolved = await _stormMotion.ResolveAsync(site.Id, when);
					if (resolved.HasSolution && resolved.RightMover is { } rm)
					{
						Diag($"storm-motion {key} from {resolved.ProfileSource}: "
							+ $"{rm.HeadingDeg:F0} deg @ {rm.SpeedKt:F0} kt");
						await _mapService.SetStormMotionAsync(
							rm.SpeedMs, rm.HeadingDeg, resolved.ProfileSource ?? "NVW",
							resolved.LevelCount, resolved.ProfileTopM, resolved.Tier);
						return;
					}

					// A named failure here is informative - it says the NWS product existed and why it was
					// unusable, rather than just "we fell back".
					Diag($"storm-motion {key}: chain declined ({resolved.Failure}) — using local VAD");
				}

				var urls = await _radarService.EnsureVwpTiltsAsync(site, key);
				if (urls.Count > 0)
				{
					await _mapService.ComputeStormMotionAsync(urls);
				}
			}
			catch (System.Exception ex)
			{
				Diag($"vwp storm-motion {key} failed: {ex.Message}");
			}
		}

		/// <summary>
		/// The motion's first choice: the mean of the storm cells tracked over the LOOP'S OWN SPAN (oldest to
		/// newest frame), pushed as an external motion. False = no answer, so the caller runs the
		/// wind-profile chain exactly as before.
		/// </summary>
		/// <remarks>
		/// Important: The span comes from the loop's keys, not <see cref="LoadedReplayStartUtc"/>: this runs at first
		/// paint, before a replay window is recorded as loaded, and the same rule then serves NowCast.
		/// <para>Important: Fetched as a HISTORICAL window (<c>live: false</c>) even in NowCast: the live fetch rewrites
		/// the ONE rolling file the storm-cell overlay serves to the page, over its own (longer) window.</para>
		/// <para>Only WSR-88D sites have cell attributes; TDWR and research radars go straight to the chain.</para>
		/// </remarks>
		private async Task<bool> TryTrackedCellMotionAsync(RadarSite site, string key)
		{
			if (_stormCells is null || site.Class != RadarSiteClass.Operational)
			{
				return false;
			}

			// Min/max over every key that names a volume: NowCast appends HELD slots (no volume) after the
			// fetched keys, so the ends of the array are not the ends of the span.
			if (Services.Level2RadarService.ParseVolumeTime(key) is not { } refTime)
			{
				return false;
			}
			DateTimeOffset start = refTime, end = refTime;
			foreach (var k in _loadedKeys)
			{
				if (Services.Level2RadarService.ParseVolumeTime(RadarFrameKey.VolumeKey(k)) is not { } t) { continue; }
				if (t < start) { start = t; }
				if (t > end) { end = t; }
			}
			// A one-frame loop still averages the scans just before it.
			if (end - start < MinCellMotionSpan)
			{
				start = end - MinCellMotionSpan;
			}

			var fetch = await _stormCells.FetchAsync(site.Id, start, end, live: false);
			if (_motionRefKey != key)
			{
				return true; // a newer loop took over while this fetched; its own request decides
			}
			if (!fetch.Found)
			{
				Diag($"storm-motion {key}: tracked cells unavailable ({fetch.Error}) — using the wind profile");
				return false;
			}

			if (TrackedCellMotion.Mean(fetch.Scans, start, end) is not { } m)
			{
				Diag($"storm-motion {key}: fewer than {TrackedCellMotion.MinSightings} moving cell sightings "
					+ $"{start:HH:mm}–{end:HH:mm}Z — using the wind profile");
				return false;
			}

			Diag($"storm-motion {key} from tracked cells: {m.HeadingDeg:F0} deg @ {m.SpeedMs / 0.514444:F0} kt "
				+ $"({m.Cells} cells, {m.Sightings} sightings, {start:HH:mm}–{end:HH:mm}Z)");
			await _mapService.SetStormMotionAsync(
				m.SpeedMs, m.HeadingDeg, TrackedCellsSource, m.Cells, 0, "Mean");
			return true;
		}

		/// <summary>The motion source name the readouts show for a tracked-cell mean (the console reads it to
		/// count CELLS rather than profile levels).</summary>
		public const string TrackedCellsSource = "Tracked cells";

		private static readonly TimeSpan MinCellMotionSpan = TimeSpan.FromMinutes(30);

		// ===== Pane layout ==============================================================================
		// A pane is a PRODUCT VIEW of one site: panes share the site, the camera and the time cursor, and
		// differ only in the moment they draw. So the layout lives on the RADAR view model - it decides how
		// many product views exist, which is what the notch grid mirrors and what the page lays its
		// maps out from. Two-pane is side-by-side only (see PaneLayout).
		private PaneLayout _paneLayout = PaneLayout.Single;

		/// <summary>How the map band is divided into panes. Setting it re-lays the page's maps out; the
		/// camera, the loaded loop and every overlay survive the change.</summary>
		public PaneLayout PaneLayout
		{
			get => _paneLayout;
			set
			{
				if (!SetProperty(ref _paneLayout, value))
				{
					return;
				}

				OnPropertyChanged(nameof(IsSinglePane));
				OnPropertyChanged(nameof(VisiblePaneCount));
				ApplyPaneLayout();
				NoteLoopMemory("layout");
			}
		}

		/// <summary>True while exactly one pane is shown. Rule 8 (a site switch resets the product to
		/// reflectivity, hiding a fresh loop's velocity/motion latency) is scoped to this: in multi-pane the
		/// pane assignment is the user's explicit intent, so a site click must not blow it away.</summary>
		public bool IsSinglePane => _paneLayout == PaneLayout.Single;

		/// <summary>How many panes the current layout shows (1, 2 or 4).</summary>
		public int VisiblePaneCount => _paneLayout.PaneCount();

		/// <summary>
		/// The product each pane opens on for a given layout: Ref/Vel for two, Ref/Vel/SRV/CC for
		/// four. That is the engine's OWN staging order - the trio (reflectivity, velocity, SRV) is
		/// built together per <c>docs/radar-loop-flow.md</c> Rule 3, and CC leads the dual-pol second
		/// wave - so the default quad asks for nothing the loop wasn't already going to build.
		/// <para>Pane 1 is deliberately left alone: entering multi-pane must not disturb the view you
		/// were already looking at.</para>
		/// </summary>
		private static readonly string[] DefaultPaneProducts = { "reflectivity", "velocity", "srv", "cc" };

		// Which panes have been revealed at least once. A pane gets its DEFAULT product the first time
		// it appears and its REMEMBERED one every time after, so a trip through single-pane doesn't
		// silently undo a product the user set.
		private readonly bool[] _paneEverShown = new bool[PaneLayoutInfo.MaxPanes];

		private int IndexOfProduct(string id)
		{
			for (var i = 0; i < RadarProductOptions.Count; i++)
			{
				if (RadarProductOptions[i].Id == id) return i;
			}

			return 0;
		}

		/// <summary>True when the visible panes on the base tilt show nothing but reflectivity - the one case where every
		/// frame is display-ready by construction, since reflectivity is always built. A pane on a higher tilt never holds
		/// the loop up, unless no pane is on the base.</summary>
		private bool AllVisiblePanesAreReflectivity()
		{
			var onBase = 0;
			for (var i = 0; i < VisiblePaneCount && i < Panes.Count; i++)
			{
				if (Panes[i].TiltAngle is not null) continue;
				if (!Panes[i].IsReflectivity) return false;
				onBase++;
			}

			return onBase > 0;
		}

		private void ApplyPaneLayout()
		{
			if (!_isMapReady)
			{
				return; // pushed on map-ready instead
			}

			_ = ApplyPaneLayoutAsync();
		}

		private async Task ApplyPaneLayoutAsync()
		{
			await _mapService.SetPaneLayoutAsync(
				_paneLayout.Columns(), _paneLayout.Rows(), PaneLayoutInfo.GutterPx);

			var count = _paneLayout.PaneCount();
			for (var i = 0; i < Panes.Count; i++)
			{
				Panes[i].IsVisible = i < count;
			}

			// A pane REVEALED for the first time opens on its default product; one that has been shown
			// before keeps whatever the user last put in it. Pane 0 is never reassigned - entering a
			// layout must not disturb the view you were already looking at.
			for (var i = 1; i < count && i < DefaultPaneProducts.Length; i++)
			{
				if (_paneEverShown[i])
				{
					continue;
				}

				_paneEverShown[i] = true;
				Panes[i].SetProductIndexSilently(IndexOfProduct(DefaultPaneProducts[i]));
				Panes[i].SetTiltIndexSilently(Pane0.TiltIndex); // the tilt already on screen, so a quad opens as one
			}

			// Push every visible pane's product. Done here rather than in the loop above so a pane that kept
			// a remembered product is re-pushed too - the page defaults a new view to reflectivity, so it
			// has to be told. (Watermarks need no push; they are a XAML overlay bound to the panes.)
			for (var i = 0; i < count; i++)
			{
				await _mapService.SetRadarProductAsync(i, Panes[i].ProductId);
			}
			ApplyPaneTilts();

			RefreshSegmentReadiness(); // the visible product SET changed, so the frontier may have moved
		}

		/// <summary>The radar products (moments) selectable in the Product combo - the single source the
		/// combo binds to, mirroring the JS registry in <c>radar-products.js</c>. <see cref="RadarProductOption.Id"/>
		/// must match the JS product id passed to <c>window.setRadarProduct</c>. Important: There is no per-product
		/// "expensive to build" flag any more - every product builds on demand, and the display-ready gate
		/// keys off reflectivity by id (see <c>IsFrameDisplayReady</c>).
		/// Adding a product = one entry here + the JS side (a build fn + ramp + registry entry).</summary>
		public IReadOnlyList<RadarProductOption> RadarProductOptions { get; } = new[]
		{
			new RadarProductOption("reflectivity", "Reflectivity", "Ref", "1"),
			new RadarProductOption("velocity", "Velocity", "Vel", "2"),
			new RadarProductOption("srv", "Storm-Rel Velocity", "SRV", "3"),
			new RadarProductOption("cc", "Correlation Coefficient", "CC", "4"),
			new RadarProductOption("kdp", "Specific Differential Phase", "KDP", "5"),
			new RadarProductOption("zdr", "Differential Reflectivity", "ZDR", "6"),
			new RadarProductOption("sw", "Spectrum Width", "SW", "7"),
		};

		/// <summary>
		/// Fans the WebView's full ramp table (radar-ramps.js, keyed by product id) onto the product
		/// options, so the Product combo can draw EVERY product's scale - not just the active one. Pushed
		/// once when the page loads; unknown ids are ignored and a product with no ramp simply draws none.
		/// </summary>
		public void SetAllRamps(IReadOnlyDictionary<string, RadarRampInfo>? ramps)
		{
			if (ramps is null) return;
			foreach (var option in RadarProductOptions)
			{
				option.Ramp = ramps.TryGetValue(option.Id, out var ramp) ? ramp : null;
			}

			// Each pane resolves its ramp from its selected option, so they all have to re-announce now
			// that the table has landed - otherwise a notch draws its product name with no scale beside it.
			foreach (var pane in Panes)
			{
				pane.RaiseProductDerived();
			}
		}

		// ===== Tilt (elevation) selection ===============================================================
		// Each PANE has its own tilt (RadarPaneViewModel.TiltIndex); the chain link ties them (AreTiltsLinked).
		//
		// The LOOP is always the base tilt's: the engine's _selectedTiltAngle stays null, so nothing about the loop's
		// loading, live poll or playback changes with a pane's tilt, and the base is instant to go back to. Each other tilt a
		// visible pane shows gets its own files beside it (RadarTiltLoader), cut from the same volumes; the map decodes only
		// the products those panes draw. Every pane on the base = the loader does nothing.
		//
		// The choices come from the VCP's designed elevation table, which rides in every cached tilt's
		// metadata - so the list populates from the newest frame with no extra fetch, and re-populates if
		// the radar changes VCP.

		// How many tilts the LIVE loop offers, counting up from the base.
		//
		// A radar scans bottom-up over a ~4.5-min volume, so a tilt's freshness floor is set by when the
		// antenna reaches it: the bottom ~4 are cut within the first ~2 min and the chunks feed can serve
		// them ~2-3 min old, but by 8 deg+ the tilt isn't scanned until ~4 min in and its best-case age has
		// converged on the archive's ~5-10 min - there's nothing left to win, so offering it would just
		// be shipping stale data behind a live-looking UI. 4 matches what RadarScope exposes.
		//
		// Past Event replay is NOT capped: every frame there is historical, so 19.5 deg from 2013 is exactly
		// as current as 0.5 deg from 2013 and there's no freshness to protect. See docs/radar-tilts.md.
		private const int LiveTiltCount = 4;

		// The full designed tilt list of the last-loaded volume's VCP, before the live cap. Retained so
		// the list can be rebuilt when the temporal mode flips (live <-> replay) without waiting for the
		// next frame to land.
		private IReadOnlyList<float> _vcpAngles = Array.Empty<float>();

		/// <summary>The tilts selectable for the current site + mode (base tilt first): the whole VCP in
		/// replay, the freshest <see cref="LiveTiltCount"/> in a live loop. Empty until the first frame
		/// loads, or when the VCP doesn't parse - the combo is then disabled rather than offering a
		/// guess.</summary>
		public ObservableCollection<RadarTiltOption> RadarTiltOptions { get; } = new();

		// The LOOP's tilt: always null (base) since the panes got their own tilts (2026-12-15). The engine still keys its
		// fetches, its re-cut (ReloadForTiltChange) and its fallback on it; nothing sets it any more. Kept as the way back.
		private float? _selectedTiltAngle;

		private int _radarTiltIndex;

		/// <summary>The loop's own place in <see cref="RadarTiltOptions"/>: the base tilt. A pane's is
		/// <see cref="RadarPaneViewModel.TiltIndex"/>.</summary>
		public int RadarTiltIndex => _radarTiltIndex;

		/// <summary>The loop's tilt, for the load-time log ("0.5 deg"). Empty with no loop.</summary>
		public string SelectedTiltLabel =>
			_radarTiltIndex >= 0 && _radarTiltIndex < RadarTiltOptions.Count
				? RadarTiltOptions[_radarTiltIndex].Label
				: string.Empty;

		/// <summary>Whether a tilt can be picked: a loop is up and its VCP offered more than one.</summary>
		public bool CanSelectTilt => RadarTiltOptions.Count > 1;

		/// <summary>The chain link: every pane shows the same tilt, so a pick on one moves them all. PERSISTED
		/// (<see cref="AppSettings.RadarTiltsLinked"/>), off by default. Set through <see cref="SetTiltsLinked"/>.</summary>
		public bool AreTiltsLinked => _settings.Settings.RadarTiltsLinked;

		/// <summary>Closes or opens the chain link. Closing it moves every pane to <paramref name="pane"/>'s tilt; opening it
		/// leaves them where they are.</summary>
		public void SetTiltsLinked(bool linked, int pane)
		{
			if (AreTiltsLinked == linked) return;
			_settings.Settings.RadarTiltsLinked = linked; // persists (auto-save)
			OnPropertyChanged(nameof(AreTiltsLinked));
			if (linked) OnPaneTiltChanged(Panes[pane]);
		}

		// A pane's tilt was picked (its header, the Radar menu, a key).
		private void OnPaneTiltChanged(RadarPaneViewModel pane)
		{
			Diag($"tilt pane {pane.Index + 1} -> {pane.TiltLabel}{(AreTiltsLinked ? " (linked)" : "")}");
			if (AreTiltsLinked)
			{
				foreach (var other in Panes)
				{
					if (other != pane) other.SetTiltIndexSilently(pane.TiltIndex);
				}
			}
			ApplyPaneTilts();
		}

		// Tells the map which tilt each pane draws and the loader which tilts are wanted (the visible panes' own).
		private void ApplyPaneTilts()
		{
			foreach (var pane in Panes) _ = _mapService.SetRadarPaneTiltAsync(pane.Index, pane.TiltAngle);
			_tilts.SetTilts(Panes.Take(VisiblePaneCount).Select(p => p.TiltAngle).OfType<float>().Distinct().ToList());
			RefreshSegmentReadiness();
		}

		// The loader found no such cut in the shown volume (AVSET): the panes on it go back to the base tilt and say why.
		private void OnTiltAbsent(float tilt)
		{
			foreach (var pane in Panes)
			{
				if (pane.TiltAngle == tilt) pane.FallBackToBaseTilt(tilt);
			}
			ApplyPaneTilts();
		}

		// The loop as the tilt loader needs it, read fresh each time.
		private RadarTiltLoop TiltLoop() => new(_selectedRadarOption?.Site, _loadedKeys, _frameTimes, _frameCount, _currentFrameIndex,
			_isLoopReady, Panes.Take(VisiblePaneCount).Any(p => p.TiltAngle is null), !_isPastEventMode, _liveVolumePeriod,
			_loopCts?.Token ?? CancellationToken.None);

		/// <summary>The engine's own fallback seam (<c>SetTiltToBase</c>) reports here. The loop is always at the base tilt, so
		/// it never fires; a pane's fallback is <see cref="OnTiltAbsent"/>.</summary>
		internal void SetTiltUnavailable(float? angle) { }

		// Rebuilds the tilt list from a freshly-loaded volume's VCP elevation table, preserving the
		// current selection BY ANGLE (a VCP change reorders/renumbers tilts, so an index would silently
		// jump to a different elevation). Falls back to the base tilt when the loaded angle is gone from
		// the new VCP - e.g. the radar dropped from precip to clear-air, which scans fewer tilts. No-op
		// when the list is unchanged, so this can be called per frame.
		//
		// Pass null to rebuild from the last-known VCP (used when the temporal mode flips, which changes
		// the cap but not the radar).
		private void UpdateTiltOptions(IReadOnlyList<float>? angles)
		{
			if (angles is { Count: > 0 })
			{
				_vcpAngles = angles;
			}
			angles = _vcpAngles;

			// Live loops only offer tilts the chunks feed can serve FRESH; replay offers the lot.
			if (!IsPastEventMode && angles.Count > LiveTiltCount)
			{
				angles = angles.Take(LiveTiltCount).ToList();
			}

			var next = new List<RadarTiltOption>();
			if (angles is { Count: > 0 })
			{
				// The lowest angle IS the base tilt, so it takes a NULL angle rather than its own value -
				// that null is what routes it to the cheap prefix fetch and the live frame. Labels are the
				// designed angles rounded for display (0.88 deg reads "0.9 deg"), but the ANGLE carried is the
				// unrounded table value, which is what the extractor matches against.
				next.Add(new RadarTiltOption($"{angles[0]:0.0}°", null));
				for (var i = 1; i < angles.Count; i++)
				{
					next.Add(new RadarTiltOption($"{angles[i]:0.0}°", angles[i]));
				}
			}
			else
			{
				// No VCP table (a legacy/raw volume): we're showing the lowest tilt but can't know what
				// else exists, so offer only that. CanSelectTilt is then false and the combo is disabled -
				// no guessing at tilts we can't fetch.
				next.Add(new RadarTiltOption("0.5°", null));
			}

			if (next.Count == RadarTiltOptions.Count
				&& next.Zip(RadarTiltOptions).All(p => p.First.Label == p.Second.Label))
			{
				return; // same VCP, same tilts
			}

			RadarTiltOptions.Clear();
			foreach (var option in next)
			{
				RadarTiltOptions.Add(option);
			}

			// Keep showing the same ELEVATION across a VCP change where possible.
			var keep = RadarTiltOptions
				.Select((o, i) => (o, i))
				.FirstOrDefault(p => Nullable.Equals(p.o.Angle, _selectedTiltAngle));
			_radarTiltIndex = keep.o is not null ? keep.i : 0;
			_selectedTiltAngle = RadarTiltOptions[_radarTiltIndex].Angle;

			OnPropertyChanged(nameof(RadarTiltIndex));
			OnPropertyChanged(nameof(SelectedTiltLabel));
			OnPropertyChanged(nameof(CanSelectTilt));
			OnPropertyChanged(nameof(CanPickTilt));

			foreach (var pane in Panes) pane.RealignTilt();
			ApplyPaneTilts();
		}

		// ===== SITE MARKERS - three toggles, one per network (MapControlsStrip, left of the site picker) =====
		// Important: MAP MARKERS ONLY (2026-09-26). They used to be Settings checkboxes that switched TDWR / research off
		// APP-WIDE (Atlas list + site picker too); now every list shows every network and these hide keys on the
		// map, nothing else. All three off = no markers (the old "hide all sites" eye is gone). Each is
		// independent, PERSISTED, pushed at map-ready, and never touches a loaded loop.

		/// <summary>Whether the operational NEXRAD markers are shown. PERSISTED (<see cref="AppSettings.ShowNexradSites"/>).</summary>
		public bool ShowNexradSites
		{
			get => _settings.Settings.ShowNexradSites;
			set
			{
				if (_settings.Settings.ShowNexradSites == value) { return; }
				_settings.Settings.ShowNexradSites = value; // persists (auto-save)
				OnPropertyChanged();
				if (_isMapReady) { _ = _mapService.SetNexradSitesVisibleAsync(value); }
			}
		}

		/// <summary>
		/// Whether the research/test radar markers (e.g. KCRI) are shown. Off by default (an opt-in extra
		/// layer, mirroring RadarScope). A research site loads/renders through the same pipeline as an
		/// operational one. PERSISTED via <see cref="AppSettings.ShowResearchRadars"/> (auto-saved).
		/// </summary>
		public bool ShowResearchRadars
		{
			get => _settings.Settings.ShowResearchRadars;
			set
			{
				if (_settings.Settings.ShowResearchRadars == value) { return; }
				_settings.Settings.ShowResearchRadars = value; // persists (auto-save)
				OnPropertyChanged();
				if (_isMapReady) { _ = _mapService.SetResearchRadarsVisibleAsync(value); }
			}
		}

		// ===== SITE ERA - retired radar ids (moved / renamed: KLIX -> KHDC, TPBI -> TDJT) =====
		// A retired id has archive data only up to RadarSite.RetiredOn. It is useless live (it would sit red
		// forever beside its replacement), but it's the only way to replay the old radar - so it's hidden
		// live and shown in PastCast while the replay window starts on or before that day. The window is
		// the LOADED one once there is one, else the pickers (so dialling 2021 reveals KLIX before Load).
		// Important: Lists AND markers follow it: lists through IsInEra (+ SiteEraKey to re-filter), markers
		// through setRadarSitesOutOfEra. RefreshSiteEra runs wherever the mode or window can change.

		/// <summary>Whether <paramref name="site"/> existed in the era being viewed. Always true for a working site.
		/// Important: THE rule every site LIST follows (Atlas, site picker) - networks no longer hide from lists, only
		/// from the map (the three marker toggles). Lists re-filter on <see cref="SiteEraKey"/>.</summary>
		public bool IsInEra(RadarSite site) =>
			site.RetiredOn is null // skip the window maths for the ~200 working sites
			|| RadarSiteEra.IsInEra(site, _isPastEventMode ? _loadedWindowStartUtc ?? ReplayStartUtc() : null);

		private string _siteEraKey = "\0"; // never a real key, so the ctor's first refresh always lands

		/// <summary>The out-of-era site ids, joined - changes exactly when the set does. Lists listen for it
		/// the way they listen for the network toggles.</summary>
		public string SiteEraKey
		{
			get => _siteEraKey;
			private set => SetProperty(ref _siteEraKey, value);
		}

		private List<string> OutOfEraIds() =>
			_radarSiteProvider.GetSites().Where(s => !IsInEra(s)).Select(s => s.Id).ToList();

		private void RefreshSiteEra()
		{
			var hidden = OutOfEraIds();
			var key = string.Join(",", hidden);
			if (key == _siteEraKey)
			{
				return;
			}
			SiteEraKey = key;
			if (_isMapReady)
			{
				_ = _mapService.SetRadarSitesOutOfEraAsync(System.Text.Json.JsonSerializer.Serialize(hidden));
			}
		}

		/// <summary>
		/// Whether the TDWR markers (the FAA Terminal Doppler Weather Radar `T***` network) are shown. Off by
		/// default (an opt-in extra layer, mirroring RadarScope). A TDWR loads/renders through the same pipeline
		/// as an operational site. PERSISTED via <see cref="AppSettings.ShowTdwrs"/> (auto-saved).
		/// </summary>
		public bool ShowTdwrs
		{
			get => _settings.Settings.ShowTdwrs;
			set
			{
				if (_settings.Settings.ShowTdwrs == value) { return; }
				_settings.Settings.ShowTdwrs = value; // persists (auto-save)
				OnPropertyChanged();
				if (_isMapReady) { _ = _mapService.SetTdwrsVisibleAsync(value); }
			}
		}

		/// <summary>
		/// While a site is loaded, hide every other radar-site key; clicking the loaded site unloads it
		/// (<see cref="OnRadarSiteClicked"/>) and the rest come back. PERSISTED via
		/// <see cref="AppSettings.HideOtherSitesWhileLoaded"/>, default on; Settings -> Radar.
		/// </summary>
		public bool HideOtherSitesWhileLoaded
		{
			get => _settings.Settings.HideOtherSitesWhileLoaded;
			set
			{
				if (_settings.Settings.HideOtherSitesWhileLoaded == value) { return; }
				_settings.Settings.HideOtherSitesWhileLoaded = value; // persists (auto-save)
				OnPropertyChanged();
				if (_isMapReady) { _ = _mapService.SetSiteFocusAsync(value); }
			}
		}

		// -- SITE-REVEAL (experimental bolt-on; grep SITE-REVEAL to excise) --
		/// <summary>
		/// Show only the radar sites inside a ring round the cursor (plus the loaded site) - a less busy map.
		/// Layered ON the network toggles. PERSISTED via <see cref="AppSettings.RevealSitesNearCursor"/>; Settings -> Radar.
		/// </summary>
		public bool RevealSitesNearCursor
		{
			get => _settings.Settings.RevealSitesNearCursor;
			set
			{
				if (_settings.Settings.RevealSitesNearCursor == value) { return; }
				_settings.Settings.RevealSitesNearCursor = value; // persists (auto-save)
				OnPropertyChanged();
				if (_isMapReady) { _ = _mapService.SetSiteRevealAsync(value); }
			}
		}

		// Cancels the two APP-LIFETIME loops below when the window closes. Separate from _loopCts, which is
		// per-radar-loop and is re-created on every site click; this one is created once and never reset.
		private readonly CancellationTokenSource _shutdown = new();

		/// <summary>
		/// Stops every loop this subsystem owns. Called from <see cref="MapViewModel.Shutdown"/> on the main
		/// window's Closed.
		/// </summary>
		/// <remarks>
		/// Important: Cancels BOTH tokens, and they have different owners: <c>_shutdown</c> stops the two loops
		/// started by <see cref="OnMapsReadyAsync"/>, while <c>_loopCts</c> is the ENGINE's - cancelling it is
		/// exactly what a site switch already does, so the engine's playback / refresh / live-poll / debug-tick
		/// loops stop through the path they already have. Nothing in RadarLoopEngine changes for this.
		/// </remarks>
		public void Shutdown()
		{
			_shutdown.Cancel();
			_loopCts?.Cancel();
		}

		// App-lifetime 1s tick that advances the radar next-update progress bar.
		private async Task RunProgressTickAsync()
		{
			try
			{
				using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
				while (await timer.WaitForNextTickAsync(_shutdown.Token))
				{
					OnPropertyChanged(nameof(RadarNextFrameProgress));
					OnPropertyChanged(nameof(RadarNextFrameText));
				}
			}
			catch (OperationCanceledException)
			{
				// Window closed. This tick raises PropertyChanged straight at live bindings, so it must not
				// outlive the XAML tree it is notifying.
			}
		}

		/// <summary>Called by MapViewModel once the map page is ready: shows the radar site
		/// markers and starts the offline-status + progress loops.</summary>
		public async Task OnMapsReadyAsync()
		{
			_isMapReady = true;
			await PushRadarOpacityAsync();

			// Provide the radar sites as clickable on-map markers. `research`/`tdwr` flag the extra
			// networks so the page can gate them behind the "Show Research Radars" / "Show TDWRs" toggles.
			var sites = _radarSiteProvider.GetSites()
				.Select(s => new { id = s.Id, name = s.Name, lng = s.Longitude, lat = s.Latitude,
					research = s.Class == RadarSiteClass.Research, tdwr = s.Class == RadarSiteClass.Tdwr });
			await _mapService.ShowRadarSitesAsync(System.Text.Json.JsonSerializer.Serialize(sites));

			// Push the PERSISTED per-network marker visibility (the page's defaults are NEXRAD on, the two
			// opt-in networks off; apply the saved choices explicitly so the toggles and page never disagree).
			await _mapService.SetNexradSitesVisibleAsync(ShowNexradSites);
			await _mapService.SetResearchRadarsVisibleAsync(ShowResearchRadars);
			await _mapService.SetTdwrsVisibleAsync(ShowTdwrs);
			await _mapService.SetSiteFocusAsync(HideOtherSitesWhileLoaded);
			if (RevealSitesNearCursor) { await _mapService.SetSiteRevealAsync(true); } // SITE-REVEAL
			await _mapService.SetRadarSitesOutOfEraAsync(System.Text.Json.JsonSerializer.Serialize(OutOfEraIds()));

			// The PERSISTED range-ring colour and ruler anchor (every command this VM holds is replayed here).
			await PushScopePreferencesAsync();

			// Lay the panes out from the view model's layout (Single at launch). Pushed even when it IS
			// single so the page takes its groove width from PaneLayoutInfo rather than its own default,
			// and so a restored layout applies without the user touching the picker.
			await _mapService.SetPaneLayoutAsync(
				_paneLayout.Columns(), _paneLayout.Rows(), PaneLayoutInfo.GutterPx);

			// Pre-warm the decode + VWP workers now (creating them + loading the vendored decoder), so the
			// first site click doesn't pay their cold start on the first-paint critical path.
			await _mapService.PrewarmRadarAsync();

			// (The site checks start LATER - StartSiteChecks, after the session's modes are restored.)

			// Drive the next-update progress bar (radar live frame).
			_ = RunProgressTickAsync();
		}

		/// <summary>
		/// Flag sites with no recent data ("offline") and keep that refreshed. MapViewModel calls this at map-ready AFTER
		/// RestoreTemporalSession: started from OnMapsReadyAsync, a launch that restores PastCast ran (and announced,
		/// "Checking radar sites 1 / ...") a live pass for the moment before PastCast came back and cut it off (2026-10-04).
		/// Started after, a restored PastCast's first pass simply doesn't run (PastCast checks only the sites you load).
		/// Two loops: the archive pass (every 10 min) and the NWS live poll (every 2 min). The archive one starts first,
		/// so its "Checking radar sites" announcement is decided before a live poll can colour any site.
		/// </summary>
		internal void StartSiteChecks()
		{
			_ = RunSiteStatusLoopAsync();
			_ = RunLiveFeedLoopAsync();
		}

		private async Task RunSiteStatusLoopAsync()
		{
			try
			{
				while (!_shutdown.IsCancellationRequested)
				{
					await RefreshLiveSiteStatusAsync();
					await Task.Delay(TimeSpan.FromMinutes(10), _shutdown.Token);
				}
			}
			catch (OperationCanceledException)
			{
				// Window closed mid-wait; a 10-minute sleep is otherwise the longest-lived thing in the app.
			}
		}

		private async Task RunLiveFeedLoopAsync()
		{
			try
			{
				while (!_shutdown.IsCancellationRequested)
				{
					await RefreshLiveFeedStatusAsync();
					await Task.Delay(RadarSiteStatus.LivePollInterval, _shutdown.Token);
				}
			}
			catch (OperationCanceledException)
			{
				// Window closed mid-request or mid-wait.
			}
		}

		// One NWS live poll: note it (the grader's stall guard decides whether it counts), then re-grade every site.
		// Skipped in PastCast, like the archive pass. A failed request is logged and noted, never thrown: the archive
		// rule then grades alone until a poll is trusted again.
		private async Task RefreshLiveFeedStatusAsync()
		{
			if (_isPastEventMode)
			{
				return;
			}

			RadarNwsLatency? snapshot = null;
			string? failure = null;
			var polled = System.Diagnostics.Stopwatch.StartNew(); // logged: does this poll overlap a first paint?
			try
			{
				snapshot = await _nwsStatus.GetLatencyAsync(_shutdown.Token);
			}
			// Important: Only OUR cancel rethrows (the S1 rule): HttpClient's timeout is a TaskCanceledException too.
			catch (OperationCanceledException) when (_shutdown.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				failure = ex.GetType().Name;
			}

			if (_isPastEventMode)
			{
				return; // PastCast began mid-request: the rows are its now
			}
			if (failure is not null)
			{
				_siteGrader.NoteLiveFailed(failure);
			}
			else
			{
				_siteGrader.NoteLive(snapshot);
			}
			Services.RadarDiagnostics.Log("vm", "site.live", ("trusted", _siteGrader.IsLiveTrusted), ("note", _siteGrader.LiveNote),
				("ms", polled.ElapsedMilliseconds));
			await ApplySiteGradesAsync("live");
		}

		// ===== SITE AVAILABILITY - the ONE writer of RadarSiteRow.Availability + the marker status push =====
		// Everything that shows whether a site is up reads what this block writes: the on-map key's square, the
		// Atlas's dot / status pill / "Online only" filter, the site picker's dot, the dev sweep's skip list.
		// Evidence from four places lands in ONE grader (RadarSiteStatusGrader, rules in RadarSiteStatus): the NWS live
		// poll (2 min), the archive pass (10 min), a scan time the Atlas fetched, and a loaded loop's newest frame.
		// Every write grades from all of it, so no source can overrule another by landing last.

		private readonly IRadarNwsStatusService _nwsStatus;
		private RadarSiteStatusGrader _siteGrader = new();
		// Important: Don't write a row's availability anywhere else - two writers is how a list and the map disagree.

		/// <summary>Raised after availability changes (a pass, a reset, or one site's evidence), so filtered
		/// lists can re-filter.</summary>
		public event EventHandler? SiteAvailabilityChanged;

		/// <summary>A loop's FIRST frame (of a site pick / reload) is decoded and on the map. MapViewModel holds the launch's
		/// restored temporal windows until the home radar's is (their first layout froze the UI ~1-2 s - see LAUNCH WINDOWS).</summary>
		public event EventHandler? FirstFrameShown;

		internal void RaiseFirstFrameShown() => FirstFrameShown?.Invoke(this, EventArgs.Empty);

		// The running pass. Important: _sitePassId drops a result from a pass that has been superseded (a PastCast exit
		// starts a new one mid-loop; entering PastCast ends it) - and Progress<T> POSTS, so a report can land after its
		// pass returned.
		private int _sitePassId;
		private bool _isSiteCheckRunning;
		private int _sitesChecked;

		/// <summary>True while a live availability pass is running (the map is cascading).</summary>
		public bool IsSiteCheckRunning
		{
			get => _isSiteCheckRunning;
			private set => SetProperty(ref _isSiteCheckRunning, value);
		}

		/// <summary>Sites whose result has landed in the running pass, out of <see cref="SiteCheckTotal"/>. Sites
		/// with no archive folder at all aren't probed one by one, so this jumps to the total when the pass ends.</summary>
		public int SitesChecked
		{
			get => _sitesChecked;
			private set => SetProperty(ref _sitesChecked, value);
		}

		public int SiteCheckTotal => RadarSiteRows.Count;

		private bool _isSiteCheckAnnounced;

		/// <summary>Whether the running pass is worth ANNOUNCING (the map's site-check toast): it began with sites
		/// still unchecked - the launch pass, or the one after leaving PastCast. The 10-min refreshes run silently.</summary>
		public bool IsSiteCheckAnnounced
		{
			get => _isSiteCheckAnnounced;
			private set => SetProperty(ref _isSiteCheckAnnounced, value);
		}

		/// <summary>Sites currently known up / down (for the "site check complete" summary).</summary>
		/// <remarks>Out-of-era (retired) sites aren't counted - live, KLIX would be a permanent "offline". Delayed (orange)
		/// sites count as online: they are up, only late.</remarks>
		public int SitesOnline => RadarSiteRows.Count(r => IsInEra(r.Site)
			&& r.Availability is SiteAvailability.Online or SiteAvailability.Delayed);
		public int SitesOffline => RadarSiteRows.Count(r => IsInEra(r.Site) && r.Availability == SiteAvailability.Offline);

		/// <summary>Raised when a live pass ENDS: <c>true</c> = completed (counts are final), <c>false</c> = it
		/// failed or was cut short (a PastCast replay's availability replaced it).</summary>
		public event EventHandler<bool>? SiteCheckFinished;

		// One live pass. Skipped in PastCast, which checks only the sites you load (see PASTCAST availability below).
		// Each site lands the moment its probe does (OnSiteChecked -> one marker), then the whole set reconciles.
		// Important: A failed pass keeps what we already knew - the service throws on a total listing failure rather
		// than returning "nothing is live" and turning every site red.
		private async Task RefreshLiveSiteStatusAsync()
		{
			if (_isPastEventMode)
			{
				return;
			}

			var pass = ++_sitePassId;
			SitesChecked = 0;
			// Decided BEFORE IsSiteCheckRunning flips, so the toast sees it when it reacts to that flip.
			IsSiteCheckAnnounced = RadarSiteRows.Any(r => r.Availability == SiteAvailability.Unknown);
			IsSiteCheckRunning = true;
			var completed = false;
			// About 200 listings: the start and end lines show whether it overlaps a first paint (FirstPaintTrace).
			var checking = System.Diagnostics.Stopwatch.StartNew();
			Services.RadarDiagnostics.Log("vm", "site.check", ("phase", "start"), ("pass", pass));
			_siteGrader.BeginArchivePass();
			try
			{
				// Constructed HERE, on the UI thread, so every report is posted back to it.
				var progress = new Progress<SiteCheckResult>(result => OnSiteChecked(pass, result));
				var live = await _radarService.GetLiveSiteIdsAsync(progress);
				// A launch that restores PastCast flips the mode mid-pass: EnterPastCastSiteStatus supersedes the pass
				// (bumps _sitePassId), so its result is dropped and the sites stay "Not checked" - PastCast's state,
				// not a bug (this used to keep the live result on purpose; the user's call 2026-10-04 reversed that).
				if (pass == _sitePassId)
				{
					_siteGrader.EndArchivePass(RadarSiteRows.Select(r => r.Id), live);
					await ApplySiteGradesAsync("archive");
					completed = true;
				}
			}
			catch (Exception ex)
			{
				Services.RadarDiagnostics.Log("vm", "site.status.failed", ("error", ex.GetType().Name));
			}
			finally
			{
				Services.RadarDiagnostics.Log("vm", "site.check", ("phase", "end"), ("pass", pass), ("completed", completed),
					("ms", checking.ElapsedMilliseconds));
				if (pass == _sitePassId)
				{
					if (completed)
					{
						SitesChecked = SiteCheckTotal;
						OnPropertyChanged(nameof(SitesOnline));
						OnPropertyChanged(nameof(SitesOffline));
					}
					IsSiteCheckRunning = false;
					SiteCheckFinished?.Invoke(this, completed);
				}
			}
		}

		// One site's result, mid-pass: its row and its ONE marker, so the map cascades. Rows and marker change
		// together here exactly as they do in ApplySiteGradesAsync - the one-writer rule still holds.
		private void OnSiteChecked(int pass, SiteCheckResult result)
		{
			if (pass != _sitePassId || !_isSiteCheckRunning)
			{
				return;
			}
			SitesChecked++;

			_siteGrader.NoteArchiveProbe(result);
			var row = RadarSiteRows.FirstOrDefault(r => string.Equals(r.Id, result.SiteId, StringComparison.OrdinalIgnoreCase));
			if (row is null)
			{
				return;
			}
			var next = _siteGrader.Grade(row.Id);
			if (row.Availability == next && !row.IsReplayDay)
			{
				return;
			}
			row.SetAvailability(next, isReplayDay: false);
			if (_isMapReady)
			{
				_ = _mapService.SetRadarSiteStatusAsync(row.Id, MarkerState(next));
			}
		}

		// The state word the map's marker mirror reads (MapMarkersMirror.SetOneStatus).
		private static string MarkerState(SiteAvailability availability) => availability switch
		{
			SiteAvailability.Offline => "offline",
			SiteAvailability.Delayed => "delayed",
			SiteAvailability.Unknown => "unknown",
			_ => "online",
		};

		// PastCast is about to own the rows: drop any live pass still in flight (its results and its end), and end its
		// "running" state here since its own finally no longer will - the bar's "checking sites" goes with it.
		private void SupersedeLivePass()
		{
			_sitePassId++;
			if (IsSiteCheckRunning)
			{
				IsSiteCheckRunning = false;
				SiteCheckFinished?.Invoke(this, false);
			}
		}

		// Leaving PastCast: grey every site ("Checking...") until the live pass lands. The grader starts over too: its
		// evidence is as old as the PastCast visit, and the next live poll and archive pass replace it.
		private async Task ResetThenRefreshLiveSiteStatusAsync()
		{
			_siteGrader = new RadarSiteStatusGrader();
			foreach (var row in RadarSiteRows)
			{
				row.SetAvailability(SiteAvailability.Unknown, isReplayDay: false);
			}
			await PushSiteStatusAsync();
			SiteAvailabilityChanged?.Invoke(this, EventArgs.Empty);
			await RefreshLiveSiteStatusAsync();
		}

		// Every site re-graded from all the evidence (after an archive pass or a live poll). Live mode only.
		private async Task ApplySiteGradesAsync(string source)
		{
			if (_isPastEventMode)
			{
				return;
			}
			var changes = new List<string>();
			// These awaits resume on the UI thread, so updating the observable rows is safe.
			foreach (var row in RadarSiteRows)
			{
				var next = _siteGrader.Grade(row.Id);
				if (row.Availability != next)
				{
					changes.Add(DescribeChange(row.Id, row.Availability, next));
				}
				row.SetAvailability(next, isReplayDay: false);
			}
			await PushSiteStatusAsync();
			SiteAvailabilityChanged?.Invoke(this, EventArgs.Empty);
			OnPropertyChanged(nameof(SitesOnline));
			OnPropertyChanged(nameof(SitesOffline));

			// Important: Always NAME the ids (capped): the old "only when <= 20" gate left a 22-site outage unreadable.
			// Each change carries both times, so the log shows which evidence moved a site (bugs.md U16).
			var offline = RadarSiteRows.Where(r => r.IsOffline).Select(r => r.Id).ToList();
			var delayed = RadarSiteRows.Where(r => r.Availability == SiteAvailability.Delayed).Select(r => r.Id).ToList();
			Services.RadarDiagnostics.Log("vm", "site.status",
				("scope", "live"), ("source", source), ("liveTrusted", _siteGrader.IsLiveTrusted),
				("offline", offline.Count), ("ids", string.Join(",", offline.Take(80))),
				("delayed", delayed.Count), ("delayedIds", string.Join(",", delayed.Take(80))),
				("changes", string.Join(" ", changes.Take(80))));
		}

		// "KTBW Online>Delayed live=5.2m archive=13:42:16Z" for the log.
		private string DescribeChange(string id, SiteAvailability from, SiteAvailability to)
		{
			var live = _siteGrader.LiveAge(id) is { } a ? $"{a.TotalMinutes:0.0}m" : "-";
			var archive = _siteGrader.ArchiveNewest(id) is { } t ? t.ToString("HH:mm:ss'Z'") : "-";
			return $"{id} {from}>{to} live={live} archive={archive}";
		}

		/// <summary>
		/// One piece of evidence for one site: its newest scan time, noted as archive evidence and graded with everything
		/// else the grader holds. Live mode only (a replay-day status isn't about the live feed).
		/// <paramref name="canMarkOffline"/> is false for evidence that can be transiently old (a loop mid-load): a stale
		/// time from it is ignored, and it never writes Offline.
		/// </summary>
		internal void ReportSiteScan(RadarSite site, DateTimeOffset newestScanUtc, bool canMarkOffline)
		{
			if (_isPastEventMode)
			{
				return;
			}
			var row = RadarSiteRows.FirstOrDefault(r => r.Site == site);
			if (row is null)
			{
				return;
			}

			var now = DateTimeOffset.UtcNow;
			if (!RadarSiteStatus.IsFresh(newestScanUtc, now) && !canMarkOffline)
			{
				return;
			}
			_siteGrader.NoteArchiveScan(row.Id, newestScanUtc, now);
			var next = _siteGrader.Grade(row.Id);
			if (next == SiteAvailability.Offline && !canMarkOffline)
			{
				return;
			}
			if (row.Availability == next && !row.IsReplayDay)
			{
				return;
			}

			Services.RadarDiagnostics.Log("vm", "site.status.evidence",
				("site", site.Id), ("to", next.ToString()), ("scanUtc", newestScanUtc.ToString("O")));
			row.SetAvailability(next, isReplayDay: false);
			_ = PushSiteStatusAsync();
			SiteAvailabilityChanged?.Invoke(this, EventArgs.Empty);
		}

		// The markers get the SAME state the rows hold - offline, delayed, not-yet-checked, and which question it answers.
		private Task PushSiteStatusAsync()
		{
			if (!_isMapReady)
			{
				return Task.CompletedTask; // the first pass runs after map-ready and pushes then
			}
			var payload = new
			{
				offline = RadarSiteRows.Where(r => r.Availability == SiteAvailability.Offline).Select(r => r.Id).ToList(),
				delayed = RadarSiteRows.Where(r => r.Availability == SiteAvailability.Delayed).Select(r => r.Id).ToList(),
				unknown = RadarSiteRows.Where(r => r.Availability == SiteAvailability.Unknown).Select(r => r.Id).ToList(),
				replayDay = RadarSiteRows.Any(r => r.IsReplayDay),
			};
			return _mapService.SetRadarSitesStatusAsync(System.Text.Json.JsonSerializer.Serialize(payload));
		}

		// -- PASTCAST availability (the user's call, 2026-10-04) -------------------------------------------------
		// PastCast runs NO site check: the live feed says nothing about a past window, and a day-wide listing answered
		// "any data that UTC day", not "data in THIS window". So every site is "Not checked" (Unknown, replay scope) and
		// a site gets a status only when it's LOADED for the window - from the load's own listing of its scans (no
		// extra request). The dots describe one window: a load for a different window greys them all first.
		private (DateTimeOffset Start, DateTimeOffset End)? _replayStatusWindow;

		// Entering PastCast (or a launch that restores it): drop any live pass in flight - its announcement included -
		// and grey every site.
		private void EnterPastCastSiteStatus()
		{
			SupersedeLivePass();
			_replayStatusWindow = null;
			ResetReplayAvailability();
		}

		private void ResetReplayAvailability()
		{
			foreach (var row in RadarSiteRows)
			{
				row.SetAvailability(SiteAvailability.Unknown, isReplayDay: true);
			}
			_ = PushSiteStatusAsync();
			SiteAvailabilityChanged?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>A PastCast load (or arm) for this window: a different window from the one the dots describe greys
		/// them all.</summary>
		internal void BeginReplayWindowStatus(DateTimeOffset startUtc, DateTimeOffset endUtc)
		{
			if (!_isPastEventMode || _replayStatusWindow == (startUtc, endUtc)) return;
			_replayStatusWindow = (startUtc, endUtc);
			ResetReplayAvailability();
		}

		/// <summary>A PastCast load listed <paramref name="site"/>'s scans for the window: some = data, none = no data.</summary>
		internal void MarkReplaySite(RadarSite site, bool hasData)
		{
			if (!_isPastEventMode) return;
			var row = RadarSiteRows.FirstOrDefault(r => r.Site == site);
			if (row is null) return;
			row.SetAvailability(hasData ? SiteAvailability.Online : SiteAvailability.Offline, isReplayDay: true);
			_ = PushSiteStatusAsync();
			SiteAvailabilityChanged?.Invoke(this, EventArgs.Empty);
			Services.RadarDiagnostics.Log("vm", "site.status.replay", ("site", site.Id), ("data", hasData));
		}
	}
}
