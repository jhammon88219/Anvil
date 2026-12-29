using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>The gate's screens. <see cref="Cancelling"/> covers the moment between the click and the
	/// loop being truncated, so a load that bails in that window can't hide the gate under the popup.
	/// <see cref="Ready"/> = the loop finished while the screen was SEEN; it waits for "View event".</summary>
	public enum LoopGateState { Hidden, Holding, Cancelling, Cancelled, Ready }

	/// <summary>
	/// The LOOP HOLDING GATE: while a PastCast loop loads, the map is dimmed behind a progress screen and takes
	/// no input. Sub-VM of <see cref="RadarViewModel"/> (<c>Radar.LoopGate</c>); drawn by
	/// <c>Controls/Composites/LoopHoldingGate</c> over the map band.
	/// </summary>
	/// <remarks>
	/// States: Load starts Begin, then Holding. When every frame has settled it goes to Ready, and "View event" hides it
	/// (or it hides at once if the screen never faded in). "Cancel load" in Holding goes to Cancelling; once the loop is
	/// cut to its lit run it is Cancelled, and "Got it" hides it.
	/// WHY (2026-10-01): a PastCast load keeps a 4-core machine near 100% CPU, and WinUI 3 hands mouse input to the
	/// WebView2 THROUGH the UI thread, so the map lags until the loop is built: measured, chased, and parked
	/// (docs/performance-measurement.md). The gate turns that into an honest wait: real counts and a Cancel.
	/// The user's call: EVERY PastCast load is held, even light ones.
	/// Important: TRUTH ONLY: the counts are the engine's (frames whose volume arrived; scrubber cells lit), never a
	/// timer or an estimate. The engine pushes them through <see cref="Report"/>. The one exception is
	/// <see cref="TimeLeftText"/> (loading screen option B, the user's call 2026-12-07): it is worked out from rates
	/// measured during THIS load, says "About", and stays "Measuring" until there is enough to go on.
	/// Important: NO WAY PAST THE GATE BUT CANCEL (the user's call, 2026-10-10): the "Use the map" escape + its confirm,
	/// the bar's "Loading the loop" readout that carried an escaped load ("Hold the map again"), the "Don't hold future
	/// loads" box and AppSettings.HoldPastCastLoads were all REMOVED. Don't re-add any of them.
	/// Important: READY WAITS FOR THE PRESS (the user's call, 2026-10-02): someone reading the screen isn't yanked
	/// onto the map. But only a screen that was SEEN waits: a load finishing inside <see cref="FadeInDelayMs"/> (a
	/// cached replay) never showed the gate, so it just releases.
	/// </remarks>
	public sealed class LoopHoldingGateViewModel : ObservableObject
	{
		/// <summary>UNUSED since the WebView went: the page-era blur in CSS px (map.js <c>setMapBlur</c>). The frosting is
		/// now LoopHoldingGate.xaml's acrylic background; tune it there.</summary>
		public const double MapBlurPx = 14;

		/// <summary>The dim AND the blur start this long after the gate goes up, so a load that finishes inside it
		/// (a cached replay, well under a second) never visibly frosts. Input is gated at once regardless.</summary>
		public const int FadeInDelayMs = 250;

		/// <summary>The clock the "was the screen seen" test reads (ms). Swappable for tests.</summary>
		internal Func<long> NowMs { get; set; } = () => Environment.TickCount64;
		private long _heldSinceMs;
		private string? _eventName;

		// THE LOAD'S CLOCK (the user's call, 2026-10-02): Begin -> the last frame built, on NowMs. The milestones feed the
		// load-time log (LoopLoadRecorder -> LoopLoadLog) so a "ready in about X" line can be built from real loads.
		private long _beganMs;
		private long? _firstBuiltMs, _allDownloadedMs, _allBuiltMs;
		private string _elapsedText = string.Empty;
		// Where each landed frame's bytes came from, by loop index (a frame re-landing - a tilt re-cut - overwrites).
		private readonly System.Collections.Generic.Dictionary<int, FrameNote> _sources = new();

		private readonly Func<Task> _cancelLoad;
		private LoopGateState _state;
		private bool _armed;     // the loop has actually begun - counts before this are a previous loop's
		private bool _loading;   // a load is in flight, whether or not the gate is up
		private string _siteId = string.Empty;
		private string _eventLine = string.Empty;
		private string _eventDay = string.Empty;
		private int _total, _downloaded, _built;
		private string _keptText = string.Empty;

		public LoopHoldingGateViewModel(Func<Task> cancelLoad)
		{
			_cancelLoad = cancelLoad;
		}

		public LoopGateState State
		{
			get => _state;
			private set
			{
				var was = _state;
				if (SetProperty(ref _state, value))
				{
					// The screen's clock starts when the gate comes UP (Begin).
					if (was == LoopGateState.Hidden) _heldSinceMs = NowMs();
					// The map takes no input while the gate holds, so the radar may use every core (RadarCpuWork.Wide).
					RadarCpuWork.Wide = value is LoopGateState.Holding or LoopGateState.Cancelling;
					OnPropertyChanged(nameof(IsShown));
					OnPropertyChanged(nameof(IsReadyShown));
					OnPropertyChanged(nameof(Title));
					OnPropertyChanged(nameof(IsProgressShown));
					OnPropertyChanged(nameof(IsActionsShown));
					OnPropertyChanged(nameof(IsCancelledShown));
					OnPropertyChanged(nameof(AreActionsEnabled));
				}
			}
		}

		/// <summary>The gate is up (dimming the map and swallowing its input).</summary>
		public bool IsShown => _state != LoopGateState.Hidden;
		/// <summary>Why line, title, event line and bars - every screen but the cancelled popup.</summary>
		public bool IsProgressShown => _state is LoopGateState.Holding or LoopGateState.Cancelling or LoopGateState.Ready;
		public bool IsActionsShown => _state is LoopGateState.Holding or LoopGateState.Cancelling;
		public bool IsCancelledShown => _state == LoopGateState.Cancelled;
		/// <summary>The loop is built and the screen waits for "View event".</summary>
		public bool IsReadyShown => _state == LoopGateState.Ready;
		/// <summary>False while a cancel is being carried out (one click is enough).</summary>
		public bool AreActionsEnabled => _state == LoopGateState.Holding;

		/// <summary>The chosen saved event's "May 3, 1999 Bridge Creek-Moore, OK", or null for your own timeframe.
		/// Pushed by SavedEventsViewModel (its pick); the engine knows nothing of events.</summary>
		public string? EventName
		{
			get => _eventName;
			set
			{
				if (SetProperty(ref _eventName, string.IsNullOrWhiteSpace(value) ? null : value))
				{
					OnPropertyChanged(nameof(Title));
					OnPropertyChanged(nameof(ReadyButtonText));
				}
			}
		}

		/// <summary>"Loading May 3, 1999 Bridge Creek-Moore, OK" / "Loading the loop"; once built, "Ready: ..." / "Loop ready".</summary>
		public string Title => (_state == LoopGateState.Ready, _eventName) switch
		{
			(true, null) => "Loop ready",
			(true, { } name) => $"Ready: {name}",
			(false, null) => "Loading the loop",
			(false, { } name) => $"Loading {name}",
		};

		/// <summary>The Ready screen's one button.</summary>
		public string ReadyButtonText => _eventName is null ? "View loop" : "View event";

		/// <summary>The chosen saved event's id (the log's), pushed with <see cref="EventName"/>; null for your own timeframe.</summary>
		public string? EventId { get; set; }

		private SavedEventKind _eventKind;
		/// <summary>The chosen event's type, pushed with <see cref="EventName"/> - the picture above the why line (option A,
		/// the user's call 2026-10-04). Other = your own timeframe or an untyped event: the radar-rings picture.</summary>
		public SavedEventKind EventKind { get => _eventKind; set => SetProperty(ref _eventKind, value); }

		/// <summary>"That took 2 minutes and 14 seconds to load." - set when the load completes; shown on Ready.</summary>
		public string ElapsedText { get => _elapsedText; private set => SetProperty(ref _elapsedText, value); }

		/// <summary>A load ended - finished, cancelled or abandoned - with its timings. The load-time log listens.</summary>
		public event EventHandler<LoopLoadTiming>? LoadMeasured;

		/// <summary>"2 minutes and 14 seconds", "1 minute", "45 seconds", "0 seconds" (whole seconds, rounded).</summary>
		internal static string Duration(long ms)
		{
			var total = (long)Math.Round(Math.Max(0, ms) / 1000.0);
			long m = total / 60, s = total % 60;
			static string Unit(long n, string one) => $"{n} {one}{(n == 1 ? string.Empty : "s")}";
			return (m, s) switch
			{
				(0, _) => Unit(s, "second"),
				(_, 0) => Unit(m, "minute"),
				_ => $"{Unit(m, "minute")} and {Unit(s, "second")}",
			};
		}

		// Important: ONE record per load, and _loading is what guarantees it: every path that measures ends the load (Complete
		// and the Abandoned paths only while _loading; a Cancel clears _loading before the load unwinds into Abandon).
		private void Measure(LoopLoadOutcome outcome, int kept = 0)
		{
			var now = NowMs();
			long? Since(long? t) => t is { } v ? v - _beganMs : null;
			LoadMeasured?.Invoke(this, new LoopLoadTiming(
				_siteId, EventId, outcome, _total, _downloaded, _built, kept,
				TotalMs: now - _beganMs,
				FirstFrameMs: Since(_firstBuiltMs), AllDownloadedMs: Since(_allDownloadedMs), AllBuiltMs: Since(_allBuiltMs),
				Escaped: false, GateShown: true, // no escape since 2026-10-10; // always held since the opt-out went (2026-10-10); the field stays (append-only log)
				CachedFrames: _sources.Values.Count(f => f.Source == RadarVolumeSource.CachedTilt),
				LocalRawFrames: _sources.Values.Count(f => f.Source == RadarVolumeSource.LocalRaw),
				NetworkFrames: _sources.Values.Count(f => f.Source == RadarVolumeSource.Network))
			{
				FrameBytes = _sources.Values.Sum(f => f.Bytes),
				AllBytes = TotalBytes() - _bytesAtBegin,
				FrameDetail = _sources.OrderBy(p => p.Key)
					.Select(p => new[] { p.Key, (long)p.Value.Source, p.Value.Bytes, p.Value.FetchMs, p.Value.LandedMs }).ToArray(),
				Progress = _progress.ToArray(),
				WindowStartUtc = _windowStartUtc,
				WindowMinutes = _windowMinutes,
			});
		}

		// The window THIS load asked for. Important: The loaded-window readouts (RadarViewModel.LoadedReplay*) are set only after
		// the load returns, and a load whose last frame settles as its backfill ends measures BEFORE that - it logged the
		// previous load's window (Rainsville 3 h seeding load logged as 2 h, 2026-10-02).
		private DateTimeOffset? _windowStartUtc;
		private int _windowMinutes;

		/// <summary>Bytes downloaded by the whole process so far (the log takes the difference across a load). Swappable for tests.</summary>
		internal Func<long> TotalBytes { get; set; } = () => Level2RadarService.TotalBytesDownloaded;
		private long _bytesAtBegin;

		// One landed frame, for the log: where its bytes came from, how many, how long the fetch took, when it landed.
		private readonly record struct FrameNote(RadarVolumeSource Source, long Bytes, long FetchMs, long LandedMs);

		// The PROGRESS CURVE: [ms since Begin, downloaded, built, bytes since Begin] at every count change - enough to
		// replay "what would a live estimate have said at second N" against the real finish.
		private readonly System.Collections.Generic.List<long[]> _progress = new();

		/// <summary>"KTBW, Sep 28, 2022, 1:00 PM-4:00 PM" (local time, like the rest of PastCast).</summary>
		public string EventLine { get => _eventLine; private set => SetProperty(ref _eventLine, value); }

		/// <summary>"KMVX, Jun 20, 2025": the site and the window's start day, for PastCast's Activity section. Just the site when no
		/// window was given.</summary>
		public string EventDay { get => _eventDay; private set => SetProperty(ref _eventDay, value); }

		/// <summary>The <see cref="EventDay"/> words. Internal for tests.</summary>
		internal static string EventDayOf(string siteId, DateTimeOffset? windowStartUtc) =>
			windowStartUtc is { } s ? $"{siteId}, {UnitFormat.DateFull(s)}" : siteId;

		private string _eventTimes = string.Empty;

		/// <summary>"5:30 to 7:30 PM": the window's times, or empty when no window was given.</summary>
		public string EventTimes { get => _eventTimes; private set => SetProperty(ref _eventTimes, value); }

		/// <summary>The <see cref="EventTimes"/> words. Internal for tests.</summary>
		internal static string EventTimesOf(DateTimeOffset? windowStartUtc, int windowMinutes) =>
			windowStartUtc is { } s && windowMinutes > 0
				? UnitFormat.ClockSpan(s, s.AddMinutes(windowMinutes)).Replace("\u2013", " to ")
				: string.Empty;

		public int Total => _total;
		public int Downloaded => _downloaded;
		public int Built => _built;

		/// <summary>0-1 of frames downloaded (the screen draws cells; these are the plain fractions).</summary>
		public double DownloadedFraction => _total > 0 ? Math.Clamp((double)_downloaded / _total, 0, 1) : 0;
		/// <summary>0-1 of frames built.</summary>
		public double BuiltFraction => _total > 0 ? Math.Clamp((double)_built / _total, 0, 1) : 0;

		/// <summary>"22 of 28", or "Finding volumes..." before the list is in.</summary>
		public string DownloadedText => _total == 0 ? "Finding volumes…" : $"{_downloaded} of {_total}";

		public string BuiltText => _total == 0 ? string.Empty : $"{_built} of {_total}";

		/// <summary>The cancelled popup's sentence.</summary>
		public string KeptText { get => _keptText; private set => SetProperty(ref _keptText, value); }

		// -- Engine seams ------------------------------------------------------------------------------

		// -- The LOAD ----------------------------------------------------------------------------------
		// Tracking is the LOAD's, not the screen's: the load-time log measures it from Begin to its end.

		/// <summary>A PastCast load is in flight (Begin -> Complete / Abandon / Dismiss / Cancel).</summary>
		public bool IsLoading { get => _loading; private set => SetProperty(ref _loading, value); }

		/// <summary>The loading site's id ("KTLX").</summary>
		public string SiteId { get => _siteId; private set => SetProperty(ref _siteId, value); }

		// -- Engine seams ------------------------------------------------------------------------------

		/// <summary>A PastCast load with a site is starting. The gate stays hidden when holding is turned off, but
		/// the load is tracked either way.</summary>
		internal void Begin(string siteId, string eventLine, DateTimeOffset? windowStartUtc = null, int windowMinutes = 0)
		{
			if (_loading) Measure(LoopLoadOutcome.Abandoned); // superseded by this load
			_windowStartUtc = windowStartUtc;
			_windowMinutes = windowMinutes;
			_armed = false;
			SetCounts(0, 0, 0);
			ClearCells();
			_beganMs = NowMs();
			_firstBuiltMs = _allDownloadedMs = _allBuiltMs = null;
			_sources.Clear();
			_progress.Clear();
			_bytesAtBegin = TotalBytes();
			ElapsedText = string.Empty;
			SiteId = siteId;
			EventDay = EventDayOf(siteId, windowStartUtc);
			EventTimes = EventTimesOf(windowStartUtc, windowMinutes);
			EventLine = eventLine;
			IsLoading = true;
			State = LoopGateState.Holding; // EVERY load is held - there is no opt-out (removed 2026-10-10, the user's call)
		}

		/// <summary>The new loop has begun (its frame arrays are this load's), so counts are now truthful.</summary>
		internal void Arm() => _armed = true;

		/// <summary>The held load's loop has begun (a Cancel has frames to keep).</summary>
		internal bool IsArmed => _armed;

		/// <summary>Whether the engine should report progress (a load is in flight and its loop has begun).</summary>
		internal bool IsTracking => _armed && _loading;

		/// <summary>A frame landed: where its bytes came from (cached tilt / local raw / network), how many were
		/// downloaded and how long the fetch took. Only this load's; a frame re-landing (a tilt re-cut) overwrites.</summary>
		internal void NoteFrame(int index, RadarVolume volume)
		{
			if (IsTracking) _sources[index] = new FrameNote(volume.Source, volume.NetworkBytes, volume.FetchMs, NowMs() - _beganMs);
		}

		internal void Report(int total, int downloaded, int built)
		{
			if (!IsTracking) return;
			SetCounts(total, downloaded, built);
		}

		// -- The CELLS (LoopLoadProgressBar, layout C+E - the user's call 2026-10-04) -------------------------------
		// One cell per frame on each bar, filled by RadarViewModel.RefreshLoopGateCells from what is TRUE right now;
		// under each bar the oldest frame still in progress ("6:35 PM scan, 2.1 of 4.3 MB") and how many run at once.

		/// <summary>Per frame, 0-1: arrived = 1, being fetched = its bytes so far, not started = 0.</summary>
		public IReadOnlyList<double> DownloadCells { get; private set; } = Array.Empty<double>();
		/// <summary>Per frame, 0-1, in real steps: decoding 13, reflectivity built 23, built 1.</summary>
		public IReadOnlyList<double> BuildCells { get; private set; } = Array.Empty<double>();
		public string DownloadCaption { get; private set; } = string.Empty;
		public string DownloadDetail { get; private set; } = string.Empty;
		public string BuildCaption { get; private set; } = string.Empty;
		public string BuildDetail { get; private set; } = string.Empty;

		internal void ReportCells(double[] download, double[] build, int downloading, int decoding, string? downloadItem, string? buildItem)
		{
			if (!IsTracking) return;
			if (!download.AsSpan().SequenceEqual(DownloadCells is double[] d ? d : Array.Empty<double>()))
			{
				DownloadCells = download;
				OnPropertyChanged(nameof(DownloadCells));
			}
			if (!build.AsSpan().SequenceEqual(BuildCells is double[] b ? b : Array.Empty<double>()))
			{
				BuildCells = build;
				OnPropertyChanged(nameof(BuildCells));
			}
			var mb = (TotalBytes() - _bytesAtBegin) / 1_000_000.0;
			var mbText = mb.ToString(mb < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " MB";
			SetText(downloadItem ?? (_total > 0 && _downloaded >= _total ? "All volumes in" : string.Empty), DownloadCaption,
				v => DownloadCaption = v, nameof(DownloadCaption));
			SetText(downloading > 0 ? $"{downloading} at once · {mbText}" : mbText, DownloadDetail,
				v => DownloadDetail = v, nameof(DownloadDetail));
			var share = build.Length > 0 ? build.Average() : 0;
			SetText(buildItem ?? (_total > 0 && _built >= _total ? "All frames built" : string.Empty), BuildCaption,
				v => BuildCaption = v, nameof(BuildCaption));
			SetText(decoding > 0 ? $"{decoding} at once · {share:0%}" : $"{share:0%}", BuildDetail,
				v => BuildDetail = v, nameof(BuildDetail));
			UpdateReasons(decoding);
		}

		// -- WHAT'S TAKING THE TIME (loading screen option B, the user's call 2026-12-07) -------------------------
		// Three rows, live: the download (bytes so far and the measured speed), the scan size (the average network
		// frame of THIS load, and how many came from the cache) and the building (frames at a time, and whether it keeps
		// up with the downloads). The slower of downloading and building wears the "Slowest step" pill.

		/// <summary>"About 20 s left" / "About 3 min left", or "Measuring..." until both rates are known.</summary>
		public string TimeLeftText { get; private set; } = string.Empty;
		/// <summary>"212 MB so far, at your 10.6 MB/s" / "All 362 MB in, at your 10.6 MB/s" / "Nothing to download: every scan was cached".</summary>
		public string DownloadReason { get; private set; } = string.Empty;
		/// <summary>"4.3 MB each, from NOAA's archive" (the average network frame), or "Read from your cache".</summary>
		public string ScanSizeReason { get; private set; } = string.Empty;
		/// <summary>"12 from your cache", or empty.</summary>
		public string ScanSizeNote { get; private set; } = string.Empty;
		/// <summary>"3 frames at a time on your computer".</summary>
		public string BuildReason { get; private set; } = string.Empty;
		/// <summary>"Keeping up" / "6 waiting".</summary>
		public string BuildNote { get; private set; } = string.Empty;
		/// <summary>Downloading is the slow step (the pill sits on its row).</summary>
		public bool IsDownloadSlowest { get; private set; }
		/// <summary>Building is the slow step (the pill sits on its row, in place of <see cref="BuildNote"/>).</summary>
		public bool IsBuildSlowest { get; private set; }
		/// <summary>The Building row's note shows when the pill doesn't.</summary>
		public bool IsBuildNoteShown => !IsBuildSlowest;

		// Below these the rates are noise: no time-left yet.
		private const long MeasureAfterMs = 2_000;
		private const int WaitingThreshold = 2;

		// finished: the load is done (Complete). The panel stays up on Ready, so its words turn to a summary; the
		// Slowest step pill keeps the last LIVE pick (once everything is in, "which is slower" has no answer).
		private void UpdateReasons(int decoding, bool finished = false)
		{
			if (finished)
			{
				var bytesIn = Math.Max(0, TotalBytes() - _bytesAtBegin);
				var secs = Math.Max(0.001, (NowMs() - _beganMs) / 1000.0);
				var waited = _sources.Values.Any(f => f.Source == RadarVolumeSource.Network);
				DownloadReason = waited
					? $"All {Mb(bytesIn)} in, at your {Speed(bytesIn / 1_000_000.0 / secs)}"
					: "Nothing to download: every scan was cached";
				BuildReason = $"All {_total} frames built on your computer";
				BuildNote = "Done";
				TimeLeftText = "Finished";
				foreach (var name in new[] { nameof(DownloadReason), nameof(BuildReason), nameof(BuildNote), nameof(TimeLeftText) })
				{
					OnPropertyChanged(name);
				}
				return;
			}

			var now = NowMs();
			var elapsedMs = Math.Max(1, now - _beganMs);
			var bytes = Math.Max(0, TotalBytes() - _bytesAtBegin);
			var mbPerSec = bytes / 1_000_000.0 / (elapsedMs / 1000.0);
			var network = _sources.Values.Where(f => f.Source == RadarVolumeSource.Network).ToList();
			var cached = _sources.Count - network.Count;
			var avgBytes = network.Count > 0 ? network.Average(f => (double)f.Bytes) : 0;
			var allIn = _total > 0 && _downloaded >= _total;

			DownloadReason = bytes == 0 && allIn
				? "Nothing to download: every scan was cached"
				: allIn
					? $"All {Mb(bytes)} in, at your {Speed(mbPerSec)}"
					: $"{Mb(bytes)} so far, at your {Speed(mbPerSec)}";
			ScanSizeReason = network.Count > 0
				? $"{Mb((long)avgBytes)} each, from NOAA's archive"
				: cached > 0 ? "Read from your cache" : "Waiting for the first scan";
			ScanSizeNote = cached > 0 && network.Count > 0 ? $"{cached} from your cache" : string.Empty;
			BuildReason = decoding == 1 ? "1 frame at a time on your computer" : $"{Math.Max(decoding, 0)} frames at a time on your computer";

			var waiting = Math.Max(0, _downloaded - _built - Math.Max(decoding, 0));
			BuildNote = waiting > WaitingThreshold ? $"{waiting} waiting" : "Keeping up";

			// Time left from THIS load's rates: the download's (remaining frames at the average size, at the measured
			// speed) and the build's (frames built per second since the first one). The longer one is the wait.
			double? downloadLeftS = allIn ? 0
				: network.Count >= 2 && mbPerSec > 0 ? (_total - _downloaded) * avgBytes / 1_000_000.0 / mbPerSec
				: network.Count == 0 && cached > 0 ? 0 : null;
			double? buildLeftS = _built >= _total && _total > 0 ? 0
				: _firstBuiltMs is { } first && _built >= 2 && now - first > 0
					? (_total - _built) / (_built / ((now - first) / 1000.0))
					: null;
			IsBuildSlowest = allIn || (downloadLeftS is { } dl && buildLeftS is { } bl ? bl > dl : waiting > WaitingThreshold);
			IsDownloadSlowest = !IsBuildSlowest;
			TimeLeftText = elapsedMs >= MeasureAfterMs && downloadLeftS is { } d && buildLeftS is { } b
				? TimeLeft(Math.Max(d, b))
				: "Measuring…";

			OnPropertyChanged(nameof(TimeLeftText));
			OnPropertyChanged(nameof(DownloadReason));
			OnPropertyChanged(nameof(ScanSizeReason));
			OnPropertyChanged(nameof(ScanSizeNote));
			OnPropertyChanged(nameof(BuildReason));
			OnPropertyChanged(nameof(BuildNote));
			OnPropertyChanged(nameof(IsDownloadSlowest));
			OnPropertyChanged(nameof(IsBuildSlowest));
			OnPropertyChanged(nameof(IsBuildNoteShown));
		}

		private static string Mb(long bytes)
		{
			var mb = bytes / 1_000_000.0;
			return mb.ToString(mb < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " MB";
		}

		private static string Speed(double mbPerSec) =>
			mbPerSec.ToString(mbPerSec < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " MB/s";

		/// <summary>"About 20 s left" (to 5 s), "About 3 min left", "Almost done".</summary>
		internal static string TimeLeft(double seconds)
		{
			if (seconds < 5) return "Almost done";
			if (seconds < 60) return $"About {Math.Max(5, (int)Math.Round(seconds / 5) * 5)} s left";
			var minutes = (int)Math.Round(seconds / 60);
			return minutes == 1 ? "About 1 min left" : $"About {minutes} min left";
		}

		private void SetText(string value, string current, Action<string> set, string name)
		{
			if (value == current) return;
			set(value);
			OnPropertyChanged(name);
		}

		// A new load starts with empty cells and no captions.
		private void ClearCells()
		{
			DownloadCells = BuildCells = Array.Empty<double>();
			DownloadCaption = DownloadDetail = BuildCaption = BuildDetail = string.Empty;
			TimeLeftText = "Measuring…";
			DownloadReason = ScanSizeReason = ScanSizeNote = BuildReason = BuildNote = string.Empty;
			IsDownloadSlowest = IsBuildSlowest = false;
			foreach (var name in new[] { nameof(TimeLeftText), nameof(DownloadReason), nameof(ScanSizeReason), nameof(ScanSizeNote),
				nameof(BuildReason), nameof(BuildNote), nameof(IsDownloadSlowest), nameof(IsBuildSlowest), nameof(IsBuildNoteShown) })
			{
				OnPropertyChanged(name);
			}
			OnPropertyChanged(nameof(DownloadCells));
			OnPropertyChanged(nameof(BuildCells));
			OnPropertyChanged(nameof(DownloadCaption));
			OnPropertyChanged(nameof(DownloadDetail));
			OnPropertyChanged(nameof(BuildCaption));
			OnPropertyChanged(nameof(BuildDetail));
		}

		/// <summary>Every frame of the loop has settled - release.</summary>
		internal void Complete()
		{
			if (!IsTracking) return;
			UpdateReasons(0, finished: true); // the panel stays up on Ready as the load's summary
			IsLoading = false;
			_allBuiltMs ??= NowMs();
			ElapsedText = $"That took {Duration(_allBuiltMs.Value - _beganMs)} to load.";
			Measure(LoopLoadOutcome.Finished);
			if (_state == LoopGateState.Holding)
			{
				// A screen that was SEEN waits for "View event"; one that never faded in just releases.
				State = WasSeen ? LoopGateState.Ready : LoopGateState.Hidden;
			}
		}

		// Up at least as long as the fade-in delay = the dim actually showed (LoopHoldingGate fades in after it).
		private bool WasSeen => NowMs() - _heldSinceMs >= FadeInDelayMs;

		/// <summary>"View event" / "View loop": leave the Ready screen for the map.</summary>
		public void ViewReady()
		{
			if (_state == LoopGateState.Ready) State = LoopGateState.Hidden;
		}

		/// <summary>The load failed or was superseded (not via Cancel). Leaves a cancel in progress alone.</summary>
		internal void Abandon()
		{
			if (_loading) Measure(LoopLoadOutcome.Abandoned); // a cancel already cleared _loading and logs itself
			IsLoading = false;
			if (_state == LoopGateState.Holding) State = LoopGateState.Hidden;
		}

		/// <summary>Site change, Clear, leaving PastCast, a NowCast load - whatever the gate was showing is moot.</summary>
		internal void Dismiss()
		{
			if (_loading) Measure(LoopLoadOutcome.Abandoned); // left mid-load (site change, Clear, mode off)
			_armed = false;
			IsLoading = false;
			State = LoopGateState.Hidden;
		}

		/// <summary>The cancel has been carried out: say what was kept.</summary>
		internal void ShowCancelled(int kept, int total)
		{
			Measure(LoopLoadOutcome.Cancelled, kept);
			_armed = false;
			IsLoading = false;
			KeptText = kept > 0
				? $"{kept} of {total} frames were complete and are kept. The loop plays what's built. Load again to resume."
				: "No frames were complete yet, so nothing was kept. Load again to resume.";
			State = LoopGateState.Cancelled;
		}

		// -- The screen's actions ----------------------------------------------------------------------

		public async Task CancelLoadAsync()
		{
			if (_state != LoopGateState.Holding) return;
			IsLoading = false; // the cancel owns what happens next - a late Complete must not announce "ready"
			State = LoopGateState.Cancelling;
			await _cancelLoad();
		}

		public void AcknowledgeCancelled()
		{
			if (_state == LoopGateState.Cancelled) State = LoopGateState.Hidden;
		}

		private void SetCounts(int total, int downloaded, int built)
		{
			if (total == _total && downloaded == _downloaded && built == _built) return;
			_total = total; _downloaded = downloaded; _built = built;
			// The log's milestones - the first time each line is crossed (a Begin's zeroing never crosses one).
			if (total > 0)
			{
				if (built > 0) _firstBuiltMs ??= NowMs();
				if (downloaded >= total) _allDownloadedMs ??= NowMs();
				if (built >= total) _allBuiltMs ??= NowMs();
				if (_armed) _progress.Add(new[] { NowMs() - _beganMs, downloaded, built, TotalBytes() - _bytesAtBegin });
			}
			OnPropertyChanged(nameof(Total));
			OnPropertyChanged(nameof(Downloaded));
			OnPropertyChanged(nameof(Built));
			OnPropertyChanged(nameof(DownloadedFraction));
			OnPropertyChanged(nameof(BuiltFraction));
			OnPropertyChanged(nameof(DownloadedText));
			OnPropertyChanged(nameof(BuiltText));
		}
	}
}
