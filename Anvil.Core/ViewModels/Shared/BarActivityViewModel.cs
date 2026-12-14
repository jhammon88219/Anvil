using System;
using System.ComponentModel;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>What the bar's activity readout can be showing. Important: DECLARATION ORDER IS PRIORITY - when several
	/// run at once the first one listed takes the slot and the rest wait behind a "+n" tag. A new activity is a
	/// member here (in its rank) plus a source that calls <see cref="BarActivityViewModel.Set"/>/<c>Clear</c>/<c>Flash</c>.
	/// Search ranks FIRST: it answers a gesture the user just made, so it must never wait behind a "+n". LiveFrame
	/// ranks LAST: it is news every few minutes, never a reason to hide anything else.</summary>
	/// Important: NO "Loop" (removed 2026-10-10): it carried a PastCast load escaped from the gate, and there is no escape now.
	/// SiteLoad (2026-12-14) is a NowCast site click's wait for its first frame: second, as it answers a click too, and it
	/// is the reason the map looks unfinished.
	public enum BarActivityKind { Search, SiteLoad, SiteCheck, LiveFrame }

	/// <summary>The readout's colour: the mark and the bar. Radar = loop work (the gate's built-bar blue),
	/// Housekeeping = app chores, Done = the finish flash, Failed = a flash that says something didn't work,
	/// Idle = the dimmed resting line (nothing active).</summary>
	public enum BarActivityTone { Radar, Housekeeping, Done, Failed, Idle }

	/// <summary>
	/// NOWCAST'S ACTIVITY (<c>MapViewModel.Activity</c> -> <c>Controls/TemporalPanes/TemporalPaneActivityExpander</c>, the NowCast
	/// window's ACTIVITY EXPANDER - it was the main bar's activity slot until 2026-10-16): what Anvil is WORKING ON right now, when
	/// knowing it explains why the map looks unfinished. (The "Bar" in the name is history.)
	/// </summary>
	/// <remarks>
	/// <para>Important: ONE SLOT, A PRIORITY STACK: each <see cref="BarActivityKind"/> holds one entry; the highest-ranked
	/// ACTIVE entry is shown, the others count into <see cref="QueuedText"/>. Nothing rotates (rotation reads as
	/// flicker). When an activity finishes it may <see cref="Flash"/> a result for <see cref="FlashMs"/>, then yields.</para>
	/// <para>Important: TRUTH ONLY, like the gate: every count is a source's own. No bar is drawn for work that has no real
	/// fraction.</para>
	/// <para>The sources today: the PLACE SEARCH's status (moved here from beside the search box, 2026-10-06 - a
	/// variable-width line there broke the left section's edge; UNHOOKED 2026-10-16, see MapViewModel); the announced SITE CHECK (moved here from the map's
	/// toast); and NowCast's NEW LIVE FRAME (replaced the map's sweep pulse, 2026-10-07). (The PastCast loop's line is
	/// GONE with the gate's escape, 2026-10-10: a PastCast load always shows on the gate itself.)</para>
	/// </remarks>
	public sealed class BarActivityViewModel : ObservableObject
	{
		/// <summary>How long a finish flash ("Site check complete", "New frame") holds before the slot yields.</summary>
		public const int FlashMs = 3000;

		private sealed class Entry
		{
			public bool Active, Flashing;
			public string Title = string.Empty, Detail = string.Empty, Line = string.Empty;
			public double Progress = -1, Secondary = -1; // < 0 = no such bar
			public BarActivityTone Tone;
			public int Version;
		}

		private readonly Entry[] _entries;
		private readonly Func<int, Task> _delay;
		private RadarViewModel? _radar;
		private bool _siteChecking;

		private BarActivityKind _kind;
		private bool _isShown, _hasProgress, _hasSecondary;
		private string _title = string.Empty, _detail = string.Empty, _queuedText = string.Empty;
		private double _progress, _secondary;
		private BarActivityTone _tone;

		/// <param name="delay">The flash timer (tests pass their own); defaults to <see cref="Task.Delay(int)"/>.</param>
		public BarActivityViewModel(Func<int, Task>? delay = null)
		{
			_delay = delay ?? Task.Delay;
			_entries = new Entry[Enum.GetValues<BarActivityKind>().Length];
			for (var i = 0; i < _entries.Length; i++) _entries[i] = new Entry();
		}

		// -- What the readout draws (the top-ranked active entry, flattened for x:Bind) ----------------

		public bool IsShown { get => _isShown; private set => SetProperty(ref _isShown, value); }
		public BarActivityKind Kind { get => _kind; private set => SetProperty(ref _kind, value); }
		public string Title { get => _title; private set => SetProperty(ref _title, value); }
		/// <summary>The right-hand count ("84 / 159", "3 of 9 chunks").</summary>
		public string Detail { get => _detail; private set => SetProperty(ref _detail, value); }

		private string _line = string.Empty;
		/// <summary>The COLLAPSED expander's ONE line (NowCast, 2026-12-11, canvas "Activity expander one-line summary"), in
		/// ForeCast's shape - what it is, its state, one time: "Radar current · next scan ~9:25:00 AM", "New scan · painting".
		/// The expanded state shows the same line (2026-12-11); <see cref="Title"/> + <see cref="Detail"/> are no longer drawn,
		/// kept as the activity's full words for the tests.</summary>
		public string Line { get => _line; private set => SetProperty(ref _line, value); }

		public bool HasProgress { get => _hasProgress; private set => SetProperty(ref _hasProgress, value); }
		/// <summary>0-1, the main bar.</summary>
		public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }
		public bool HasSecondary { get => _hasSecondary; private set => SetProperty(ref _hasSecondary, value); }
		/// <summary>0-1, the thin line under it (a live poll's chunks downloaded).</summary>
		public double Secondary { get => _secondary; private set => SetProperty(ref _secondary, value); }
		public BarActivityTone Tone { get => _tone; private set => SetProperty(ref _tone, value); }
		/// <summary>"+1" while other activities wait behind the one shown; empty otherwise.</summary>
		public string QueuedText { get => _queuedText; private set => SetProperty(ref _queuedText, value); }

		private string _lastFrameLine = string.Empty;
		/// <summary>The IDLE line's second row: how the last live frame did against its due time ("Last frame: on screen
		/// 3.0 s after due"); empty while an activity shows, on fixed-time polling, and before the first timed frame.</summary>
		public string LastFrameLine { get => _lastFrameLine; private set => SetProperty(ref _lastFrameLine, value); }

		private string _lastFrameText = string.Empty; // the newest timed frame's words, kept between idle repaints

		/// <summary>A live frame was timed (LivePollTimingRecorder): due = the planner's predicted end + its upload slack -
		/// the SAME moment the idle line's "Scan due ~" showed - against when the page drew it. Regime-aware frames only.</summary>
		internal void NoteLastFrame(LivePollTimingRecord r)
		{
			_lastFrameText = LastFrameWords(r);
			if (!_isShown) ApplyIdle();
			else UpdateIdleLines();
		}

		internal static string LastFrameWords(LivePollTimingRecord r)
		{
			if (r.Mode != "regime" || r.Drawn != true || r.PaintedUtc is not { } painted || r.PredictedEndUtc is not { } end)
				return string.Empty;
			var delta = (painted - end.AddSeconds(LivePollPlanner.UploadSlack)).TotalSeconds;
			var s = Math.Abs(delta).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
			return delta >= 0 ? $"Last frame: on screen {s} s after due" : $"Last frame: on screen {s} s before due";
		}

		// -- The stack ---------------------------------------------------------------------------------

		/// <summary>Show (or update) an activity in progress. A pending flash for the same kind is dropped. <paramref name="line"/>
		/// = the collapsed one-liner (<see cref="Line"/>); null = the title alone.</summary>
		internal void Set(BarActivityKind kind, string title, string detail, double progress = -1, double secondary = -1,
			BarActivityTone tone = BarActivityTone.Radar, string? line = null)
		{
			var e = _entries[(int)kind];
			if (e.Flashing) { e.Flashing = false; e.Version++; }
			e.Active = true; e.Title = title; e.Detail = detail; e.Line = line ?? title;
			e.Progress = progress; e.Secondary = secondary; e.Tone = tone;
			Recompute();
		}

		/// <summary>The activity ended with nothing to say.</summary>
		internal void Clear(BarActivityKind kind)
		{
			var e = _entries[(int)kind];
			if (!e.Active) return;
			e.Active = false; e.Flashing = false; e.Version++;
			Recompute();
		}

		/// <summary>The activity ended: hold a result line for <see cref="FlashMs"/>, then yield.</summary>
		internal void Flash(BarActivityKind kind, string title, string detail, BarActivityTone tone, bool fullBar, string? line = null)
		{
			var e = _entries[(int)kind];
			var version = ++e.Version;
			e.Active = true; e.Flashing = true; e.Title = title; e.Detail = detail; e.Line = line ?? title;
			e.Progress = fullBar ? 1 : -1; e.Secondary = -1; e.Tone = tone;
			Recompute();
			_ = ExpireAsync(e, version);
		}

		internal bool IsFlashing(BarActivityKind kind) => _entries[(int)kind].Flashing;

		private async Task ExpireAsync(Entry e, int version)
		{
			await _delay(FlashMs);
			if (e.Version != version) return; // replaced by a newer Set/Flash/Clear
			e.Active = false; e.Flashing = false;
			Recompute();
		}

		private void Recompute()
		{
			var top = -1; var active = 0;
			for (var i = 0; i < _entries.Length; i++)
			{
				if (!_entries[i].Active) continue;
				active++;
				if (top < 0) top = i;
			}
			QueuedText = active > 1 ? $"+{active - 1}" : string.Empty;
			if (top < 0)
			{
				IsShown = false; // the plate DIMS (it never disappears) and shows the idle line
				ApplyIdle();
				return;
			}
			var e = _entries[top];
			Kind = (BarActivityKind)top;
			Title = e.Title; Detail = e.Detail; Line = e.Line; Tone = e.Tone;
			LastFrameLine = string.Empty; // the idle line's; an activity's bars take its row
			HasProgress = e.Progress >= 0; Progress = Math.Clamp(e.Progress, 0, 1);
			HasSecondary = e.Secondary >= 0; Secondary = Math.Clamp(e.Secondary, 0, 1);
			IsShown = true;
		}

		// -- Source: NowCast's NEW LIVE FRAME (replaced the map's sweep pulse, 2026-10-07) -----------------

		/// <summary>Follow EVERY NowCast live poll (the user's call: "I like to see what's going on"), in the loop's look
		/// (variant A): the thin line is the poll's chunk download, the main bar the new frame's build in the gate's
		/// steps (13 a worker decoding it, 23 built and waiting to be drawn). A poll with nothing newer ends on a quiet
		/// "No new scan"; a new frame ends on "Complete" only once the page has DRAWN it - both hold for
		/// <see cref="FlashMs"/>.</summary>
		internal void WatchLiveFrame(RadarViewModel radar)
		{
			_liveRadar = radar;
			// The idle line follows the radar's 1 s countdown tick, and any change of mode / site / schedule.
			radar.PropertyChanged += (_, e) =>
			{
				// A new site: the last frame's timing was another radar's.
				if (e.PropertyName == nameof(RadarViewModel.SelectedRadarOption)) _lastFrameText = string.Empty;
				if (e.PropertyName is nameof(RadarViewModel.RadarNextFrameText) or nameof(RadarViewModel.ExpectedNextScanAt)
					or nameof(RadarViewModel.IsPastEventMode) or nameof(RadarViewModel.SelectedRadarOption)
					or nameof(RadarViewModel.LivePollingModeIndex))
				{
					if (_isShown) UpdateIdleLines(); // busy: keep the idle lines current for the expander's Full state
					else ApplyIdle();
				}
			};
			ApplyIdle();
			radar.LiveFrameActivity += (_, a) =>
			{
				var at = a.VolumeTime is { } t ? ClockTime(t) : null;
				var scan = $"{at} scan";
				// The radar's FEED row: a poll checking -> succeeded (nothing newer, or a new frame) / failed.
				switch (a.Stage)
				{
					case LiveFrameStage.Checking: Status.Checking(); break;
					case LiveFrameStage.Unchanged or LiveFrameStage.Found: Status.Succeeded(); break;
					case LiveFrameStage.Failed: Status.Failed(); break;
				}
				switch (a.Stage)
				{
					case LiveFrameStage.Checking:
						Set(BarActivityKind.LiveFrame, "Checking for a new scan",
							a.Total > 0 ? $"{a.Done} of {a.Total} chunks" : "Listing chunks",
							0, a.Total > 0 ? (double)a.Done / a.Total : 0);
						break;
					case LiveFrameStage.Unchanged:
						Flash(BarActivityKind.LiveFrame, "No new scan",
							at is null ? string.Empty : $"{scan} is the newest", BarActivityTone.Housekeeping, fullBar: false);
						break;
					case LiveFrameStage.Failed:
						Flash(BarActivityKind.LiveFrame, "Couldn't check for a new scan", "the next poll tries again",
							BarActivityTone.Failed, fullBar: false);
						break;
					case LiveFrameStage.Found:
						Set(BarActivityKind.LiveFrame, "New scan", $"{scan} · downloaded", 0, 1, line: "New scan · downloaded");
						break;
					case LiveFrameStage.Decoding:
						Set(BarActivityKind.LiveFrame, "New scan", $"{scan} · building", RadarViewModel.DecodingStep, 1,
							line: "New scan · building");
						break;
					case LiveFrameStage.Painting:
						Set(BarActivityKind.LiveFrame, "New scan", $"{scan} · painting", RadarViewModel.LitStep, 1,
							line: "New scan · painting");
						break;
					case LiveFrameStage.Shown:
						// "Complete" only once DRAWN (the user's rule); built but not drawn (scrubbed back, a hidden window) = "Ready".
						Flash(BarActivityKind.LiveFrame, $"New frame · {at}", a.Drawn ? "Complete" : "Ready", BarActivityTone.Done, fullBar: true,
							line: a.Drawn ? "New scan · complete" : "New scan · ready");
						break;
					default:
						if (!IsFlashing(BarActivityKind.LiveFrame)) Clear(BarActivityKind.LiveFrame);
						break;
				}
			};
		}

		// -- Source: a NowCast SITE LOAD (2026-12-14, canvas "Activity band site-load phases") ---------------------------
		// The click to the newest frame on screen. The main bar is the whole wait in fixed shares - finding 5%, the
		// download 5-70% by its real bytes, building 78% - and the thin line is the download alone. Building has no real
		// fraction (the page reports none), so its bar stands still rather than creep. Ends on a green "on screen in 2.3 s"
		// or a red line, held for FlashMs.

		internal const double SiteLoadFinding = 0.05, SiteLoadDownloadShare = 0.65, SiteLoadBuilding = 0.78;

		/// <summary>A site load began - the band's picker jumps back to the radar line so the click is answered where the
		/// user is looking.</summary>
		public event EventHandler? SiteLoadStarted;

		internal void WatchSiteLoad(RadarViewModel radar)
		{
			radar.SiteLoadActivity += (_, a) => ShowSiteLoad(a);
		}

		internal void ShowSiteLoad(SiteLoadActivity a)
		{
			var site = a.SiteId;
			var scan = a.ScanTime is { } t ? $"{site} {Models.UnitFormat.Clock(t)} scan" : site;
			switch (a.Stage)
			{
				case SiteLoadStage.Finding:
					// The feed row is left alone until the load ends: a "checking" row would stick if the load is dropped.
					Set(BarActivityKind.SiteLoad, $"Loading {site}", "finding the newest scan", SiteLoadFinding,
						line: $"{site} · finding the newest scan");
					SiteLoadStarted?.Invoke(this, EventArgs.Empty);
					break;
				case SiteLoadStage.Downloading:
				{
					var sized = a.ExpectedBytes > 0;
					var part = sized ? Math.Min(1, (double)a.Bytes / a.ExpectedBytes) : 0;
					var words = sized ? $"{Mb(a.Bytes)} of {Mb(a.ExpectedBytes)} MB" : "downloading";
					Set(BarActivityKind.SiteLoad, $"Loading {site}", words, SiteLoadFinding + SiteLoadDownloadShare * part,
						sized ? part : -1, line: $"{scan} · {words}");
					break;
				}
				case SiteLoadStage.Building:
					Set(BarActivityKind.SiteLoad, $"Loading {site}", "building", SiteLoadBuilding, 1, line: $"{scan} · building");
					break;
				case SiteLoadStage.Shown:
				{
					Status.Succeeded();
					var s = a.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
					Flash(BarActivityKind.SiteLoad, $"{site} loaded", $"on screen in {s} s", BarActivityTone.Done, fullBar: true,
						line: $"{scan} · on screen in {s} s");
					break;
				}
				case SiteLoadStage.NotFound:
					Status.Failed();
					Flash(BarActivityKind.SiteLoad, $"Couldn't load {site}", "couldn't find a recent scan", BarActivityTone.Failed,
						fullBar: false, line: $"{site} · couldn't find a recent scan");
					break;
				case SiteLoadStage.Failed:
					Status.Failed();
					Flash(BarActivityKind.SiteLoad, $"Couldn't load {site}", "the newest scan didn't load", BarActivityTone.Failed,
						fullBar: false, line: $"{site} · the newest scan didn't load");
					break;
				default:
					if (!IsFlashing(BarActivityKind.SiteLoad)) Clear(BarActivityKind.SiteLoad);
					break;
			}

			static string Mb(long b) => (b / 1_000_000.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
		}

		// -- IDLE: the slot never disappears (the user's call, 2026-10-07: "so the user always knows to look there") --
		// Nothing active -> the plate DIMS (the readout draws IsShown=false at 45%) and shows, while NowCast polls, the
		// countdown to the next check + the expected scan (regime-aware) or the interval (fixed time); otherwise empty.
		// No site id (the slot is narrow, and the site picker sits beside it).

		private RadarViewModel? _liveRadar;

		private void ApplyIdle()
		{
			UpdateIdleLines();
			Kind = BarActivityKind.LiveFrame;
			Tone = BarActivityTone.Idle;
			HasProgress = false;
			Title = IdleTitle;
			Detail = IdleDetail;
			Line = IdleLine;
			LastFrameLine = IdleLastFrame;
			if (_liveRadar is { IsLivePolling: true } r)
			{
				HasSecondary = true;
				Secondary = Math.Clamp(r.RadarNextFrameProgress / 100, 0, 1);
			}
			else
			{
				HasSecondary = false;
			}
		}

		// -- The IDLE LINES, kept current even while an activity shows (the activity expander's Full state shows them
		// under a busy scan, 2026-10-17). ApplyIdle copies them into the drawn lines when nothing is active. --

		private string _idleTitle = string.Empty, _idleDetail = string.Empty, _idleLastFrame = string.Empty;
		/// <summary>"Radar, next check 1:47:30 PM" while NowCast polls; <see cref="NoSiteTitle"/> with no site loaded; empty otherwise.</summary>
		public string IdleTitle { get => _idleTitle; private set => SetProperty(ref _idleTitle, value); }
		/// <summary>"Scan due ~1:47:12 PM" (regime-aware) or "every 30 s" (fixed time).</summary>
		public string IdleDetail { get => _idleDetail; private set => SetProperty(ref _idleDetail, value); }
		private string _idleLine = string.Empty;
		/// <summary>The collapsed one-liner at rest: "Radar current · next scan ~1:47:12 PM" (regime-aware), "Radar current ·
		/// checks every 30 s" (fixed time); <see cref="NoSiteTitle"/> with no site loaded; empty otherwise.</summary>
		public string IdleLine { get => _idleLine; private set => SetProperty(ref _idleLine, value); }
		/// <summary>"Last frame: on screen 3.0 s after due" (regime-aware, after the first timed frame).</summary>
		public string IdleLastFrame { get => _idleLastFrame; private set => SetProperty(ref _idleLastFrame, value); }

		private void UpdateIdleLines()
		{
			if (_liveRadar is { IsLivePolling: true, NextLivePollAt: { } next } r)
			{
				// A CLOCK TIME, never a countdown (the user's call, 2026-10-19): the line changes only when the poll does.
				IdleTitle = $"Radar · next check {ClockTime(next)}";
				IdleDetail = r.IsRegimeAwarePolling ? ScanDue(r.ExpectedNextScanAt) : $"every {r.RefreshIntervalSeconds:0} s";
				IdleLine = "Radar current · " + (r.IsRegimeAwarePolling ? NextScan(r.ExpectedNextScanAt) : $"checks every {r.RefreshIntervalSeconds:0} s");
				IdleLastFrame = r.IsRegimeAwarePolling ? _lastFrameText : string.Empty;
				Status.ScheduledAt(next, r.IsRegimeAwarePolling ? "scan" : FeedStatus.EveryWords(TimeSpan.FromSeconds(r.RefreshIntervalSeconds)));
			}
			else
			{
				IdleTitle = IdleDetail = IdleLine = IdleLastFrame = string.Empty;
				// No radar loaded in NowCast: the line says what to do instead of standing empty (the user's call, 2026-10-27).
				if (_liveRadar is { IsPastEventMode: false } lr && lr.SelectedRadarOption?.Site is null)
					IdleTitle = IdleLine = NoSiteTitle;
				Status.ScheduledAt(null, string.Empty);
			}
		}

		/// <summary>The idle line while NowCast has no radar site loaded.</summary>
		internal const string NoSiteTitle = "Select a radar site to view activity";

		/// <summary>The radar's row in the activity expander's FEED table: the live poll's last good check and next check
		/// (UI thread only - the live-frame events arrive there).</summary>
		public FeedStatus Status { get; } = new(Models.LayerOrder.Radar, "Radar", null);

		private static string ScanDue(DateTimeOffset? at) =>
			at is not { } t ? "No scan prediction yet"
			: t <= DateTimeOffset.Now ? "Scan due now"
			: $"Scan due ~{ClockTime(t)}";

		// The one-liner's half of the same prediction (IdleLine): "next scan ~1:47:12 PM", "scan due now".
		private static string NextScan(DateTimeOffset? at) =>
			at is not { } t ? "no scan prediction yet"
			: t <= DateTimeOffset.Now ? "scan due now"
			: $"next scan ~{ClockTime(t)}";

		// Live-poll times carry SECONDS (the user's call, 2026-10-08): "due ~4:42" read as late from 4:42:00 while the
		// scan was due 4:42:42, and SAILS / MESO-SAILS scans ~75 s apart can share a minute.
		private static string ClockTime(DateTimeOffset t) => Models.UnitFormat.ClockSeconds(t);

		// -- Source: the PLACE SEARCH's status (was a line beside the search box) -----------------------

		/// <summary>Follow the place search: the online geocoder RUNS in the slot (no bar - it has no real fraction), and
		/// its results FLASH ("No places match ..." as a failure, "Pick a place" as a prompt). An emptied status (typing,
		/// a pin landing) clears whatever is still up.</summary>
		internal void WatchPlaceSearch(PlaceSearchViewModel search)
		{
			search.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(PlaceSearchViewModel.StatusText)) return;
				if (search.IsSearchingOnline)
				{
					Set(BarActivityKind.Search, "Searching places online", string.Empty, tone: BarActivityTone.Housekeeping);
				}
				else if (search.HasStatus)
				{
					Flash(BarActivityKind.Search, search.StatusText, string.Empty,
						search.FoundNothing ? BarActivityTone.Failed : BarActivityTone.Housekeeping, fullBar: false);
				}
				else
				{
					Clear(BarActivityKind.Search);
				}
			};
		}

		// -- Source: the announced SITE CHECK (was the map's SiteCheckToast) ---------------------------

		/// <summary>Follow the radar's site-availability passes. ANNOUNCED passes only (launch, leaving PastCast -
		/// the ones that start from grey keys); the 10-minute refreshes stay silent.</summary>
		internal void WatchSiteCheck(RadarViewModel radar)
		{
			_radar = radar;
			radar.PropertyChanged += OnRadarPropertyChanged;
			radar.SiteCheckFinished += OnSiteCheckFinished;
			if (radar.IsSiteCheckRunning && radar.IsSiteCheckAnnounced) ShowSiteCheck(); // already running at build
		}

		private void OnRadarPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (_radar is not { } r) return;
			if (e.PropertyName == nameof(RadarViewModel.IsSiteCheckRunning) && r.IsSiteCheckRunning && r.IsSiteCheckAnnounced)
			{
				ShowSiteCheck();
			}
			else if (e.PropertyName == nameof(RadarViewModel.SitesChecked) && _siteChecking)
			{
				ShowSiteCheck();
			}
		}

		private void ShowSiteCheck()
		{
			if (_radar is not { } r) return;
			_siteChecking = true;
			var total = r.SiteCheckTotal;
			Set(BarActivityKind.SiteCheck, "Checking radar sites", $"{r.SitesChecked} / {total}",
				total == 0 ? 0 : (double)r.SitesChecked / total, tone: BarActivityTone.Housekeeping);
		}

		private void OnSiteCheckFinished(object? sender, bool completed)
		{
			if (!_siteChecking || _radar is not { } r) return;
			_siteChecking = false;
			if (completed)
			{
				Flash(BarActivityKind.SiteCheck, "Site check complete", $"{r.SitesOnline} online · {r.SitesOffline} offline",
					BarActivityTone.Done, fullBar: true);
			}
			else if (r.IsPastEventMode)
			{
				Clear(BarActivityKind.SiteCheck); // entering PastCast cut the pass short on purpose (it checks no sites) - nothing failed
			}
			else
			{
				Flash(BarActivityKind.SiteCheck, "Couldn't check radar sites", "last known status stays",
					BarActivityTone.Failed, fullBar: false);
			}
		}
	}
}
