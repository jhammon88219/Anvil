using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// PastCast's warnings and watches: what NWS/SPC had in effect at the DISPLAYED radar frame of the loaded
	/// replay, drawn exactly like NowCast's (same colours, tiers and county-filled watches) on overlays of
	/// their own. Fetch is <see cref="IPastAlertService"/> (IEM's VTEC archive), once per loaded window.
	/// </summary>
	/// <remarks>
	/// Important: A COORDINATOR OVER TWO ORDINARY PHENOM OVERLAYS. <see cref="Warnings"/> and <see cref="Watches"/>
	/// are <see cref="PhenomOverlayViewModel"/>s, so the PastCast rows, select-all, draw gate, opacity and
	/// card are the NowCast ones; this class owns what they share - the window fetch and the frame time.
	/// <para>Important: FOLLOWS THE SCRUBBER, like the storm cells: every alert of the window is in the page file with
	/// its own t0/t1, and each frame change pushes only the time (and recounts here).</para>
	/// <para>Important: SEPARATE MAP LAYERS FROM NOWCAST (past-alerts.js), not a hand-off of the live ones: the live
	/// warnings VM re-points its layer every 15-60 s, which would pull today's polygons over a replay.</para>
	/// </remarks>
	public sealed class PastAlertsViewModel : ObservableObject
	{
		private readonly IMapService _mapService;
		private readonly IPastAlertService _service;
		private readonly RadarViewModel _radar;
		private readonly ILogger<PastAlertsViewModel> _logger;

		private bool _isMapReady;
		private int _applyToken;
		private (DateTimeOffset Start, DateTimeOffset End)? _loadedWindow;
		private (DateTimeOffset Start, DateTimeOffset End)? _inFlightWindow;
		private IReadOnlyList<PastAlert> _warnings = Array.Empty<PastAlert>();
		private IReadOnlyList<PastAlert> _watches = Array.Empty<PastAlert>();
		private DateTimeOffset? _frameTime;

		private readonly PastCastSpan _span;

		/// <param name="span">What PastCast has loaded (the radar's window or a Reports only range); null = the radar's window only.</param>
		public PastAlertsViewModel(IMapService mapService, IPastAlertService service, RadarViewModel radar, ILogger<PastAlertsViewModel> logger,
			PastCastSpan? span = null)
		{
			_mapService = mapService;
			_service = service;
			_radar = radar;
			_logger = logger;
			_span = span ?? new PastCastSpan(radar);
			Warnings = new PastPhenomOverlay(mapService, "warnings", "warning", "warnings", isWarnings: true);
			Watches = new PastPhenomOverlay(mapService, "watches", "watch", "watches", isWarnings: false);
			_radar.PropertyChanged += OnRadarChanged;
			_span.WindowChanged += (_, _) => { RaiseWholeWindow(); Reconcile(); };
			// ONE fetch feeds both rows, so either Retry refetches both (the in-flight dedupe drops a second press).
			WarningsStatus.OnRetry(RetryFetch);
			WatchesStatus.OnRetry(RetryFetch);
		}

		/// <summary>The warnings' row in PastCast's activity expander (what the loaded event downloaded).</summary>
		public PastLayerStatus WarningsStatus { get; } = new(LayerOrder.Warnings, "Warnings", "IEM");

		/// <summary>The watches' row - the same IEM archive fetch as <see cref="WarningsStatus"/>.</summary>
		public PastLayerStatus WatchesStatus { get; } = new(LayerOrder.Watches, "Watches", "IEM");

		private void RetryFetch()
		{
			if (_isMapReady && ActiveWindow() is { } window) { _ = EnsureAsync(window); }
		}

		/// <summary>NATIVE-MAP (bolt-on): the moment both overlays show, the displayed radar frame (null = none yet). The
		/// page gets it pushed; the native map reads it here.</summary>
		public DateTimeOffset? FrameTime => _frameTime;

		/// <summary>The PastCast warning polygons (tornado / severe / flash flood, every follow-up version).</summary>
		public PastPhenomOverlay Warnings { get; }

		/// <summary>The PastCast watches, county/zone-filled (tornado / severe / flood).</summary>
		public PastPhenomOverlay Watches { get; }

		private bool _isModeActive;

		/// <summary>Whether PastCast is running - set by <c>MapViewModel</c>; gates both overlays.</summary>
		public bool IsModeActive
		{
			get => _isModeActive;
			set
			{
				if (!SetProperty(ref _isModeActive, value)) { return; }
				Warnings.IsModeActive = value;
				Watches.IsModeActive = value;
				Reconcile();
			}
		}

		public async Task OnMapsReadyAsync()
		{
			await Warnings.OnMapsReadyAsync();
			await Watches.OnMapsReadyAsync();
			_isMapReady = true;
			_frameTime = _radar.DisplayedFrameTimeUtc;
			OnPropertyChanged(nameof(FrameTime));
			await _mapService.SetPastAlertTimeAsync(_frameTime?.ToUnixTimeMilliseconds());
			Reconcile();
		}

		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(RadarViewModel.DisplayedFrameTimeUtc):
					if (_radar.DisplayedFrameTimeUtc == _frameTime) { return; }
					_frameTime = _radar.DisplayedFrameTimeUtc;
					OnPropertyChanged(nameof(FrameTime));
					if (_isMapReady) { _ = _mapService.SetPastAlertTimeAsync(_frameTime?.ToUnixTimeMilliseconds()); }
					Recount();
					break;
				// Important: A LOAD, not a picker move - the same two names every PastCast overlay keys on.
				case nameof(RadarViewModel.IsPastEventMode):
				case nameof(RadarViewModel.HasLoadedReplayWindow):
					RaiseWholeWindow();
					Reconcile();
					break;
			}
		}

		/// <summary>NATIVE-MAP (bolt-on): Reports only has no radar frame to follow, so every alert of the range is drawn
		/// at once (the user's call, 2026-12-07: no colour coding by time, just everything in the range).</summary>
		public bool ShowsWholeWindow => _span.IsReportsOnly;

		private bool _wasWholeWindow;

		private void RaiseWholeWindow()
		{
			if (_wasWholeWindow == ShowsWholeWindow) { return; }
			_wasWholeWindow = ShowsWholeWindow;
			OnPropertyChanged(nameof(ShowsWholeWindow));
		}

		private (DateTimeOffset Start, DateTimeOffset End)? ActiveWindow() =>
			_isModeActive && _span.StartUtc is { } s && _span.EndUtc is { } e
				? (s, e)
				: null;

		private void Reconcile()
		{
			if (!_isMapReady) { return; }
			var want = ActiveWindow();
			if (want is null)
			{
				if (_loadedWindow is not null) { Clear(); }
				Warnings.SetIdle();
				Watches.SetIdle();
				WarningsStatus.Idle();
				WatchesStatus.Idle();
				return;
			}
			if (!Equals(want, _loadedWindow)) { _ = EnsureAsync(want.Value); }
		}

		private async Task EnsureAsync((DateTimeOffset Start, DateTimeOffset End) window)
		{
			// Important: DEDUPE BEFORE TAKING A TOKEN, AND NEVER TOUCH _applyToken ON A CALL THAT BAILS.
			if (Equals(_inFlightWindow, window)) { return; }
			var token = ++_applyToken;
			Warnings.SetMessage("Loading…");
			Watches.SetMessage("Loading…");
			WarningsStatus.Loading();
			WatchesStatus.Loading();

			PastAlertFetch fetch;
			_inFlightWindow = window;
			try
			{
				fetch = await _service.FetchAsync(window.Start, window.End);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "PastCast alerts fetch failed for {Start}–{End}", window.Start, window.End);
				fetch = PastAlertFetch.Failed("IEM warning archive unavailable.");
			}
			finally
			{
				_inFlightWindow = null;
			}

			if (token != _applyToken) { return; }
			if (!fetch.Found)
			{
				Clear();
				Warnings.SetMessage(fetch.Error ?? "IEM warning archive unavailable.");
				Watches.SetMessage(fetch.Error ?? "IEM warning archive unavailable.");
				WarningsStatus.Failed(fetch.Error ?? "IEM warning archive unavailable.");
				WatchesStatus.Failed(fetch.Error ?? "IEM warning archive unavailable.");
				return;
			}

			// The rows count ALERTS over the whole window (a warning's versions and a watch's counties share a key).
			Report(WarningsStatus, fetch.Warnings, "warning", "warnings");
			Report(WatchesStatus, fetch.Watches, "watch", "watches");
			_loadedWindow = window;
			_warnings = fetch.Warnings;
			_watches = fetch.Watches;
			Warnings.PointAt(fetch.WarningsUrl);
			Watches.PointAt(fetch.WatchesUrl);
			Recount();
		}

		private static void Report(PastLayerStatus row, IReadOnlyList<PastAlert> alerts, string one, string many)
		{
			var n = alerts.Select(a => a.Key).Distinct().Count();
			if (n == 0) { row.Empty(); } else { row.Loaded(PastLayerStatus.Count(n, one, many)); }
		}

		// What was in effect at the displayed frame - one count per ALERT (a warning's versions and a watch's
		// counties share a key), taking a warning's CURRENT version's tier.
		private void Recount()
		{
			if (_loadedWindow is null) { return; }
			if (ShowsWholeWindow)
			{
				// Reports only: no frame, so the counts are every alert of the range, each warning at its last version.
				Warnings.ShowOver(_span.RangeText, InEffect(_warnings, null));
				Watches.ShowOver(_span.RangeText, InEffect(_watches, null));
				return;
			}
			if (_frameTime is not { } t)
			{
				Warnings.ShowAt(null, Array.Empty<PastAlert>());
				Watches.ShowAt(null, Array.Empty<PastAlert>());
				return;
			}
			Warnings.ShowAt(t, InEffect(_warnings, t));
			Watches.ShowAt(t, InEffect(_watches, t));
		}

		// t = null: every alert, whatever its time.
		internal static List<PastAlert> InEffect(IReadOnlyList<PastAlert> alerts, DateTimeOffset? t) =>
			alerts.Where(a => t is not { } at || a.IsInEffectAt(at))
				.GroupBy(a => a.Key)
				.Select(g => g.OrderByDescending(a => a.Start).First())
				.ToList();

		private void Clear()
		{
			++_applyToken;
			_loadedWindow = null;
			_warnings = Array.Empty<PastAlert>();
			_watches = Array.Empty<PastAlert>();
			Warnings.PointAt(string.Empty);
			Watches.PointAt(string.Empty);
		}
	}

	/// <summary>
	/// One PastCast alert overlay - the NowCast <see cref="PhenomOverlayViewModel"/> rows and card, drawing
	/// on past-alerts.js's layer of <paramref name="kind"/>, fed by <see cref="PastAlertsViewModel"/>.
	/// </summary>
	public sealed class PastPhenomOverlay : PhenomOverlayViewModel
	{
		private readonly IMapService _map;
		private readonly string _kind;
		private readonly string _singular;
		private readonly string _plural;
		private readonly bool _isWarnings;
		private string _url = string.Empty;
		private string _context = string.Empty;

		internal PastPhenomOverlay(IMapService map, string kind, string singular, string plural, bool isWarnings)
		{
			_map = map;
			_kind = kind;
			_singular = singular;
			_plural = plural;
			_isWarnings = isWarnings;
		}

		// Both have a flood row: flash-flood warnings, flood watches.
		public override bool SupportsFlashFlood => true;
		public override string FloodLabel => _isWarnings ? base.FloodLabel : WatchFlood.Label;
		public override string FloodColor => _isWarnings ? base.FloodColor : WatchFlood.Color;
		public override string TornadoColor => _isWarnings ? base.TornadoColor : WatchesViewModel.WatchTornadoColor;
		public override string SevereColor => _isWarnings ? base.SevereColor : WatchesViewModel.WatchSevereColor;

		// Only warnings have a marine row (there is no marine watch).
		public override bool SupportsMarine => _isWarnings;

		protected override string SourceUrl => _url;
		protected override Task SetVisibleAsync(bool visible) => _map.SetPastAlertVisibleAsync(_kind, visible);
		protected override Task SetOpacityAsync(double opacity) => _map.SetPastAlertOpacityAsync(_kind, opacity);
		protected override Task SetSourceAsync(string url) => _map.SetPastAlertSourceAsync(_kind, url);
		protected override Task SetKindsAsync(bool tornado, bool severe, bool flashFlood, bool marine) =>
			_map.SetPastAlertKindsAsync(_kind, tornado, severe, flashFlood, marine);

		protected override string ItemNounSingular => _singular;
		protected override string ItemNounPlural => _plural;

		/// <summary>Which moment the counts describe (a replay has no "Updated...").</summary>
		public override string CardContext => _contextAt is { } at
			? $"In effect at {UnitFormat.Clock(at)} · {UnitFormat.DateFull(at)}"
			: _context;

		// The moment the counts describe - kept, not baked into text, so a Settings -> Units change re-words it.
		private DateTimeOffset? _contextAt;

		/// <summary>NATIVE-MAP (bolt-on): the cached file this overlay draws, as its virtual-host URL (empty = none loaded).
		/// The native map reads the file itself.</summary>
		public string DataUrl => _url;

		internal void PointAt(string url)
		{
			_url = url;
			OnPropertyChanged(nameof(DataUrl));
			RepushSource();
		}

		internal void SetMessage(string message) => ApplyRefreshFailed(message);

		internal void SetIdle()
		{
			_context = string.Empty;
			_contextAt = null;
			ApplyRefreshed(0, 0, 0, 0);
			ApplyRefreshFailed(IsModeActive ? "Load a timeframe to see what was in effect" : string.Empty);
		}

		/// <summary>Reports only: the counts over the whole range ("May 3 - 9"), every alert at once.</summary>
		internal void ShowOver(string range, IReadOnlyList<PastAlert> all)
		{
			ShowAt(null, all); // words the context as "waiting for a frame", replaced just below
			_context = $"Everything issued {range}";
			OnPropertyChanged(nameof(CardContext));
		}

		/// <summary>The counts at the displayed frame <paramref name="t"/> (null = no frame yet).</summary>
		internal void ShowAt(DateTimeOffset? t, IReadOnlyList<PastAlert> inEffect)
		{
			_contextAt = t;
			_context = "Waiting for a radar frame…";
			ApplyRefreshed(inEffect.Count,
				inEffect.Count(a => a.Phenom == "TO"),
				inEffect.Count(a => a.Phenom == "SV"),
				inEffect.Count(a => IsFloodPhenom(a.Phenom)),
				inEffect.Count(a => a.Phenom == "MA"));
		}
	}
}
