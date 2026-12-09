using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Anvil.Models;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// View model for the SPC storm-reports verification overlay - the filtered Tornado / Wind / Hail
	/// reports SPC uses to verify its outlooks, drawn as colored dots so you can pull up an outlook and see
	/// how it verified. Works in BOTH temporal modes off one map overlay: in PastCast it shows the replay
	/// day's reports (keyed to <see cref="RadarViewModel.ReplayStartUtc"/>, immutable), in NowCast today's
	/// (re-fetched on a background loop, since the day's reports accumulate). Per-type toggles filter which
	/// dots show; the reports are always keyed to the SPC convective day (12Z->12Z), so they line up with the
	/// outlook that was valid over that window. Fetch/cache is in <see cref="IStormReportService"/>; the map
	/// is driven through <see cref="IMapService"/>.
	/// </summary>
	public sealed class StormReportsViewModel : ObservableObject
	{
		private readonly IMapService _mapService;
		private readonly IStormReportService _reportService;
		private readonly RadarViewModel _radar;
		private readonly IDispatcher _dispatcher;
		private readonly ILogger<StormReportsViewModel> _logger;

		private bool _isMapReady;
		private int _applyToken;            // guards a stale async apply when the selection/day changes mid-fetch
		private DateOnly? _loadedDay;       // the convective day whose points are currently on the map (null = none)
		private DateOnly? _loadedLast;      // a Reports only range's last day (null = one day, _loadedDay)
		private readonly PastCastSpan _span;

		// Important: IN-FLIGHT GUARD. _applyToken decides which finished run gets to touch the map; it does NOT stop
		// two runs starting. Leaving replay raises IsPastEventMode and then HasLoadedReplayWindow from the
		// SAME setter, so this VM was reliably firing two EnsureAndShowAsync calls for the same day, both
		// fetching and both writing the same cache file.
		private bool _fetchInFlight;
		private (DateOnly First, DateOnly Last)? _inFlightDays;

		/// <summary>This feed's refresh timing for the NowCast activity expander (FeedStatus).</summary>
		public FeedStatus Status { get; }

		/// <summary>This layer's row in PastCast's activity expander (what the loaded event downloaded).</summary>
		public PastLayerStatus PastStatus { get; } = new(Models.LayerOrder.Reports, "Storm reports", "SPC + IEM");

		/// <param name="live">This feed's schedule from the live-feed hub (null = poll at the default interval).</param>
		/// <param name="span">What PastCast has loaded (the radar's window or a Reports only range); null = the radar's window only.</param>
		public StormReportsViewModel(IMapService mapService, IStormReportService reportService, RadarViewModel radar, IDispatcher dispatcher, ILogger<StormReportsViewModel> logger,
			LiveFeedChannel? live = null, PastCastSpan? span = null)
		{
			_span = span ?? new PastCastSpan(radar);
			_span.WindowChanged += (_, _) => { if (_isMapReady && !Equals(ActiveDays(), LoadedDays())) { _ = EnsureAndShowAsync(); } };
			Status = new FeedStatus(Models.LayerOrder.Reports, "Storm reports", dispatcher);
			_live = live ?? LiveFeedChannel.Polling(Models.LiveFeedKind.StormReports, Models.LiveFeedKinds.DefaultPoll(Models.LiveFeedKind.StormReports));
			PastStatus.OnRetry(() => _ = EnsureAndShowAsync());
			_mapService = mapService;
			_reportService = reportService;
			_radar = radar;
			_dispatcher = dispatcher;
			_logger = logger;

			// Re-key the overlay to the new convective day when the temporal mode flips or the replay date
			// changes (only matters while some type is shown; the toggle setters cover the show/hide case).
			_radar.PropertyChanged += OnRadarChanged;
			// Settings -> Units: the rows re-word their times and magnitudes in place, the card its 12Z span.
			UnitFormat.Changed += (_, _) =>
			{
				foreach (var row in Reports) { row.RefreshUnits(); }
				if (_cardDay is { } d) { CardContext = ContextFor(d, _cardLast); }
			};
		}

		// -- Per-type toggles --
		// Important: ALL TICKED BY DEFAULT, and the app still launches with no dots: a tick means "draw while a mode
		// that shows reports is running" (IsModeActive), and no mode runs at launch.

		private bool _showTornado = true;
		public bool ShowTornado
		{
			get => _showTornado;
			set { if (SetProperty(ref _showTornado, value)) { OnKindToggled(); } }
		}

		private bool _showWind = true;
		public bool ShowWind
		{
			get => _showWind;
			set { if (SetProperty(ref _showWind, value)) { OnKindToggled(); } }
		}

		private bool _showHail = true;
		public bool ShowHail
		{
			get => _showHail;
			set { if (SetProperty(ref _showHail, value)) { OnKindToggled(); } }
		}

		// Important: NO READINESS GATE on the ticks (removed 2026-10-12, the user's call): they are a PREFERENCE, so they
		// stay clickable in PastCast before a window is loaded. With no day, ApplyKinds -> EnsureAndShowAsync just
		// keeps the overlay empty; the next Load draws whatever is ticked.

		/// <summary>Whether ANY type is switched on. False = nothing is drawn, so Opacity has nothing to act
		/// on and the section's controls below the types are disabled - the same off-switch rule the
		/// outlook's "None" follows.</summary>
		public bool AnyShown => _showTornado || _showWind || _showHail;

		/// <summary>The section header's tri-state: true = every type ticked, false = none, null = some.</summary>
		public bool? AllShown => _showTornado && _showWind && _showHail ? true : AnyShown ? null : false;

		/// <summary>
		/// The section header checkbox: ticks every type, unless all are already ticked, in which case it
		/// clears them. A partial section goes to ALL on.
		/// </summary>
		public void ToggleAll()
		{
			var on = AllShown != true;
			// Fields, then ONE OnKindToggled - three setters would run three fetch/filter passes.
			_showTornado = on;
			_showWind = on;
			_showHail = on;
			OnPropertyChanged(nameof(ShowTornado));
			OnPropertyChanged(nameof(ShowWind));
			OnPropertyChanged(nameof(ShowHail));
			OnKindToggled();
		}

		private bool _isModeActive;

		/// <summary>
		/// Whether a mode that shows reports is running (NowCast or PastCast) - set by <c>MapViewModel</c>.
		/// Dots are drawn only while this is on; the ticks and the counts don't depend on it.
		/// </summary>
		public bool IsModeActive
		{
			get => _isModeActive;
			set { if (SetProperty(ref _isModeActive, value)) { ApplyKinds(); } }
		}

		// Important: THE ONE PLACE THE KIND FILTER IS PUSHED, so the mode gate cannot be skipped by any path.
		private Task PushKindsAsync() => _mapService.SetStormReportKindsAsync(
			_showTornado && _isModeActive, _showWind && _isModeActive, _showHail && _isModeActive);

		// -- Opacity --

		private double _opacity = 1.0;
		public double Opacity
		{
			get => _opacity;
			set
			{
				if (SetProperty(ref _opacity, value) && _isMapReady)
				{
					_ = _mapService.SetStormReportsOpacityAsync(value);
				}
			}
		}

		// -- Readouts (per-type counts for the card, like the warning "Active" row) --

		private int _tornadoCount, _windCount, _hailCount;
		public int TornadoCount { get => _tornadoCount; private set => SetProperty(ref _tornadoCount, value); }
		public int WindCount { get => _windCount; private set => SetProperty(ref _windCount, value); }
		public int HailCount { get => _hailCount; private set => SetProperty(ref _hailCount, value); }

		// -- The report LIST (click a row -> fly there) --
		// Important: EVERY REPORT OF THE DAY, ticked or not (the user's call, 2026-10-21 - it used to follow the ticks and
		// emptied when nothing was drawn): like the counts, the list describes the DAY. An unticked type's rows DIM
		// (StormReportRow.IsDrawn); a click still flies there. Newest first over the convective day (01Z the next
		// morning is newer than 23Z - StormReportItem.DayMinute).

		private IReadOnlyList<StormReportItem> _all = Array.Empty<StormReportItem>();

		/// <summary>The loaded day's reports, newest first - the section's list.</summary>
		/// <remarks>Important: ONE collection, EDITED IN PLACE (<see cref="RowSync.Sync{TRow,TKey}"/>), never replaced: every live
		/// refresh used to hand the ListView a new list, which rebuilt every row - the list flashed on each poll and LSR
		/// push even when nothing had changed (2026-10-21). A refresh now touches only the rows that came or went.</remarks>
		public ObservableCollection<StormReportRow> Reports { get; } = new();

		/// <summary>Whether the list has any rows (it collapses otherwise).</summary>
		public bool HasReports => Reports.Count > 0;

		private bool IsTicked(string kind) =>
			(kind == "torn" && _showTornado) || (kind == "wind" && _showWind) || (kind == "hail" && _showHail);

		private void RebuildList()
		{
			var had = HasReports;
			RowSync.Sync(Reports, Newest(_all), r => r.Report, r => new StormReportRow(r, IsTicked(r.Kind), _loadedDay));
			foreach (var row in Reports)
			{
				row.IsDrawn = IsTicked(row.Report.Kind);
				row.Day = _loadedDay;
			}
			if (had != HasReports) { OnPropertyChanged(nameof(HasReports)); }
		}

		/// <summary>Newest first over the convective day; place breaks ties so the order is stable. Internal for tests.</summary>
		internal static IReadOnlyList<StormReportItem> Newest(IEnumerable<StormReportItem> items) =>
			items.OrderByDescending(r => r.Day ?? DateOnly.MinValue).ThenByDescending(r => r.DayMinute).ThenBy(r => r.Place, StringComparer.Ordinal).ToList();

		/// <summary>A row was clicked: fly the primary pane there and open the dot's popup (radar-less, like a
		/// map click on the dot). Nothing until the map is ready.</summary>
		public void FlyTo(StormReportItem report)
		{
			if (_isMapReady)
			{
				_ = _mapService.FocusStormReportAsync(report.Kind, report.Time, report.Lon, report.Lat);
			}
			FocusRequested?.Invoke(this, report);
		}

		// -- The reports card ----------------------------------------------------------------------
		// The section shows a CARD above its type rows, the same shape as the Timeframe and outlook cards in
		// the same window: headline, context, footer. Written only through SetCard so it cannot be left half
		// describing a previous day.
		//
		// Important: THE FOOTER IS THE ERROR AND PROGRESS CHANNEL, exactly as in PastOutlookViewModel - headline is
		// the answer, footer is what came back. A failed fetch has no sensible headline.
		//
		// Important: THE HEADLINE IS A TOTAL THAT THE ROWS BELOW ALSO BREAK DOWN, which is a real redundancy and was
		// accepted deliberately: the card is the section's summary line, and a section whose card said
		// something the rows did not would be inventing a second fact to display. If it ever reads as noise,
		// the honest fix is to drop the card here rather than to find it different words.

		private string _cardHeadline = "No reports loaded";
		private string _cardContext = string.Empty;
		private string _cardFooterMessage = string.Empty;

		/// <summary>The card's headline: the total across the shown types.</summary>
		public string CardHeadline
		{
			get => _cardHeadline;
			private set => SetProperty(ref _cardHeadline, value);
		}

		/// <summary>The card's middle line: which convective day the counts are for.</summary>
		public string CardContext
		{
			get => _cardContext;
			private set => SetProperty(ref _cardContext, value);
		}

		/// <summary>
		/// The card's footer: loading and failure messages, and - when there is nothing to report - the fact
		/// that no type is switched on.
		/// </summary>
		/// <remarks>
		/// Important: COMPOSED, not stored, because two different things want this line. The counts now populate with
		/// every type off, so the card can truthfully say "448 reports" while the map is empty; without the
		/// second clause that reads as a bug. A real message always wins - an error is more urgent than a
		/// filter being empty.
		/// </remarks>
		// No tick-driven line ("None shown...") - a section's height must not change with what you tick
		// (PhenomOverlayViewModel.CardFooter).
		public string CardFooter => _cardFooterMessage;

		private const string NoReportsHeadline = "No reports";

		// The day the card's context line describes; null = no line. Kept so a units change can re-word it.
		private DateOnly? _cardDay;
		private DateOnly? _cardLast;   // a Reports only range's last day; null = one day

		private void SetCard(string headline, DateOnly? day, string footer, DateOnly? last = null)
		{
			_cardDay = day;
			_cardLast = last;
			CardHeadline = headline;
			CardContext = day is { } d ? ContextFor(d, last) : string.Empty;
			if (_cardFooterMessage != footer)
			{
				_cardFooterMessage = footer;
				OnPropertyChanged(nameof(CardFooter));
			}
		}

		// Important: The date is stamped "12Z-12Z" because the SPC convective day is NOT the calendar day: reports
		// before 12Z belong to the previous one. Without that the card looks wrong to anyone reading it
		// against a wall clock late in the evening. The two 12Z ends are worded in Settings -> Units' clock + zone
		// ("7:00 AM-7:00 AM", "12:00Z-12:00Z"); each end formats whole so a 12-hour span never shares one AM/PM.
		// A range is worded as its days, each a 12Z to 12Z convective day ("May 3 - 9, 12Z days").
		private static string ContextFor(DateOnly day, DateOnly? last)
		{
			if (last is { } l && l != day) { return $"{PastCastSpan.Range(day, l)} · each day {ClockSpan(day)}"; }
			return ContextFor(day);
		}

		private static string ClockSpan(DateOnly day)
		{
			var start = new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
			return $"{UnitFormat.Clock(start)}–{UnitFormat.Clock(start.AddDays(1))}";
		}

		private static string ContextFor(DateOnly day)
		{
			var start = new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
			return $"{UnitFormat.Day(day.ToDateTime(TimeOnly.MinValue))} · {UnitFormat.Clock(start)}–{UnitFormat.Clock(start.AddDays(1))}";
		}

		// -- Lifecycle --

		/// <summary>Called by MapViewModel once the map page is ready.</summary>
		public async Task OnMapsReadyAsync()
		{
			_isMapReady = true;
			await _mapService.SetStormReportsOpacityAsync(_opacity);
			// Important: Unconditional. The counts are this section's READOUT, not a by-product of drawing dots, so
			// they have to be right before any type is switched on. Cost: one report fetch at launch that
			// used to happen only when a box was ticked.
			// Important: NOT AWAITED: it is a network fetch (3 SPC CSVs + the IEM narratives, 30 s timeout each), and
			// MapViewModel.OnMapsReadyAsync awaits every subsystem IN ORDER before it restores the temporal panes
			// and loads the home radar - a slow SPC/IEM held the whole launch (2026-10-10: 22.8 s from radar setup to
			// the home site, 1.0-1.5 s on every launch before). It runs detached everywhere else already; it owns its
			// card ("Loading...") and catches its own fetch failures.
			_ = EnsureAndShowAsync();
		}

		/// <summary>Kicks off the storm-report background refresh loop (called once at launch). Only does work
		/// while NowCast is showing some report type - a historical day is immutable and never refreshed.</summary>
		// Cancels this VM's app-lifetime loops when the window closes. See Shutdown().
		private readonly CancellationTokenSource _shutdown = new();

		/// <summary>Stops this subsystem's app-lifetime loops. Called from <see cref="MapViewModel.Shutdown"/>
		/// on the main window's Closed, so no loop ticks into a XAML runtime that is being torn down.</summary>
		public void Shutdown() => _shutdown.Cancel();

		public void StartBackgroundRefresh() => _ = RefreshReportsInBackgroundAsync();

		// Today's reports grow through the day. WHEN to fetch is the live-feed hub's (LiveFeedChannel): at once when an
		// LSR is issued while a live source is connected, else the user's polling interval (Settings -> Live Data).
		private readonly LiveFeedChannel _live;

		private Task RefreshReportsInBackgroundAsync() => BackgroundRefresh.RunLiveAsync(_live, async first =>
		{
			try
			{
				// Important: NOT gated on anything being shown: today's counts are a live readout even with every type
				// switched off, exactly as the warning counts in the same window are. Past days are immutable,
				// so replay mode still skips.
				if (!_isMapReady || _radar.IsPastEventMode) { return _live.Schedule(Status); }

				var day = TodayConvectiveDay();
				Status.Checking();
				var result = await _reportService.EnsureReportsAsync(day, immutable: false);
				if (result.Found) { Status.Succeeded(); } else { Status.Failed(); }
				_dispatcher.Post(() => ApplyRefreshed(day, result));
			}
			catch (Exception ex)
			{
				Status.Failed();
				_logger.LogWarning(ex, "Storm reports refresh aborted");
			}
			return _live.Schedule(Status);
		}, _shutdown.Token);

		// UI-thread continuation of a background refresh: re-point the page at the (freshly cached) file so it
		// reloads, and update the counts - but only if we're still in the state that asked for it.
		private void ApplyRefreshed(DateOnly day, StormReportResult result)
		{
			if (!_isMapReady || _radar.IsPastEventMode || !result.Found) { return; }
			SetCounts(result);
			_loadedDay = day;
			_loadedLast = null;
			SetDataUrl(_reportService.LocalUrl(day));
			_ = _mapService.SetStormReportsSourceAsync(_reportService.LocalUrl(day));
			SetCard(SummaryFor(result), day, string.Empty);
		}

		// -- Reactions --

		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			// Important: A LOAD, not a picker move. HasLoadedReplayWindow is re-raised by every successful load (and
			// by leaving replay), which is exactly when the replay day this overlay follows can change. The
			// date/time properties are deliberately NOT watched: they describe the window Load would set up
			// next, so reacting to them fetched reports for a day the user had not committed to yet.
			if (e.PropertyName is nameof(RadarViewModel.IsPastEventMode)
				or nameof(RadarViewModel.HasLoadedReplayWindow))
			{
				// Still deduped on the DAY: re-loading the same window, or a load whose window sits inside the
				// convective day already showing, has nothing new to fetch.
				if (_isMapReady && !Equals(ActiveDays(), LoadedDays())) { _ = EnsureAndShowAsync(); }
			}
		}

		// A type checkbox flipped: if we already have the right day loaded, just re-filter (cheap, no fetch);
		// otherwise (first enable, or the day changed) fetch + show. When nothing is shown, push the (empty)
		// filter so the dots hide without tearing the source down.
		private void OnKindToggled()
		{
			// Important: Raised here rather than in the three setters: all of them land here, and AnyShown depends on
			// all three, so one place cannot miss a case. CardFooter goes with it - its second clause reads
			// AnyShown, so the "none shown" line has to appear and clear with the checkboxes.
			OnPropertyChanged(nameof(AnyShown));
			OnPropertyChanged(nameof(AllShown));
			OnPropertyChanged(nameof(CardFooter));
			RebuildList();
			ApplyKinds();
		}

		// Fetch-or-filter for the current ticks + mode. Shared by a tick flip and a mode flip.
		private void ApplyKinds()
		{
			if (!_isMapReady) { return; }
			// Important: A LIVE day is refetched when a type is switched on, a past one is not: today's reports
			// accumulate through the day, a historical day is immutable. Without the live case the counts
			// fetched at launch would still be on screen when you finally tick a box in the evening.
			if (AnyShown && _isModeActive && (!Equals(LoadedDays(), ActiveDays()) || !_radar.IsPastEventMode))
			{
				_ = EnsureAndShowAsync();
			}
			else
			{
				_ = PushKindsAsync();
			}
		}

		// -- Core --

		// The convective day the overlay should show: the LOADED replay day in PastCast, today otherwise.
		// Null means there is nothing to show yet - PastCast is up but no window has been loaded.
		//
		// Important: IT READS THE LOADED WINDOW, NOT THE PICKERS. Between editing a date and pressing Load the two
		// disagree, and following the pickers meant the counts described a day that was not on the map -
		// they populated the moment you touched the date, before Load had done anything.
		// A Reports only range is its own first to last day (PastCastSpan); everything else is one day.
		private (DateOnly First, DateOnly Last)? ActiveDays()
		{
			if (!_radar.IsPastEventMode) { var today = TodayConvectiveDay(); return (today, today); }
			// The range wins over a radar window loaded on top of it ("Load radar here" keeps the range).
			if (_span.RangeFirstDay is { } f && _span.RangeLastDay is { } l) { return (f, l); }
			return _radar.LoadedReplayStartUtc is { } start ? (ConvectiveDay(start), ConvectiveDay(start)) : null;
		}

		private (DateOnly First, DateOnly Last)? LoadedDays() => _loadedDay is { } d ? (d, _loadedLast ?? d) : null;

		// Fetch (past = immutable/cache-forever, live = re-fetch) the active day's reports, publish the
		// counts + card, and push the dots for whichever types are switched on.
		//
		// Important: IT RUNS WITH EVERY TYPE OFF, and that is the point. It used to return early unless something was
		// shown, so the numbers sat at zero until you ticked a box - which read as broken data rather than as
		// an empty filter. The counts describe the day; the checkboxes only decide what is DRAWN, and pushing
		// an all-false kind filter simply draws nothing.
		private async Task EnsureAndShowAsync()
		{
			if (!_isMapReady) { return; }

			var active = ActiveDays();

			// Important:Important: DEDUPE BEFORE TAKING A TOKEN, AND NEVER TOUCH _applyToken ON A CALL THAT BAILS.
			// _applyToken means "a newer run has superseded me"; a run that supersedes nothing must not claim
			// one. This dedupe used to sit AFTER `++_applyToken`, so the dropped call invalidated the very run
			// it was deduping against - that run finished its fetch, saw a newer token, and returned without
			// pushing anything, leaving the PREVIOUS day's dots on the map. Leaving replay raises
			// IsPastEventMode and then HasLoadedReplayWindow from the same setter, so this fired every time.
			// (Measured 2026-09-04: fetch completed in 0.4 s, cache rewritten, map never updated.)
			if (active is { } busy && _fetchInFlight && Equals(_inFlightDays, busy)) { return; }

			var token = ++_applyToken;
			if (active is not { } days)
			{
				// PastCast is up but nothing has been loaded - there is no day to report on yet.
				// Important: The map has to be EMPTIED here, not just the counts zeroed: whatever day was showing
				// before is still drawn otherwise, which is how today's dots ended up over historical radar.
				TornadoCount = 0;
				WindCount = 0;
				HailCount = 0;
				SetCard("No reports loaded", null, "Load a timeframe to see its reports");
				PastStatus.Idle();
				await ClearOverlayAsync();
				return;
			}

			var (day, last) = days;
			// A Reports only range (more than one day, or a span the user chose) reads its merged range file.
			var isRange = _span.HasRange;
			var immutable = _radar.IsPastEventMode;
			SetCard(CardHeadline, day, "Loading…", isRange ? last : null);
			if (immutable) { PastStatus.Loading(); } // only a PASTCAST day reports to the activity row

			StormReportResult result;
			_fetchInFlight = true;
			_inFlightDays = days;
			// Timed for the log (a slow 7-day range, 2026-12-07): the fetch here, the map's read in MainWindow's own line.
			var fetchClock = System.Diagnostics.Stopwatch.StartNew();
			_logger.LogInformation("Storm reports: loading {First} to {Last}", day, last);
			try
			{
				result = isRange
					? await _reportService.EnsureRangeAsync(day, last)
					: await _reportService.EnsureReportsAsync(day, immutable);
				_logger.LogInformation("Storm reports: {First} to {Last} fetched in {Ms} ms", day, last, fetchClock.ElapsedMilliseconds);
			}
			catch (Exception ex)
			{
				// Important: THIS USED TO BE UNCAUGHT, and the caller is fire-and-forget, so a throw here surfaced
				// only as an unobserved-task crash in the log - while the map silently kept the PREVIOUS
				// day's dots, because every push below was skipped. Whatever went wrong, the overlay must
				// not go on claiming to show a day we could not load.
				_logger.LogWarning(ex, "Storm reports fetch failed for {Day}", day);
				if (token == _applyToken)
				{
					SetCard(NoReportsHeadline, day, "Storm reports unavailable.", isRange ? last : null);
					if (immutable) { PastStatus.Failed("Storm reports unavailable."); }
					await ClearOverlayAsync();
				}
				return;
			}
			finally
			{
				_fetchInFlight = false;
				_inFlightDays = null;
			}

			// Important: THIS RETURN IS WHERE THE BUG HID FOR TWO ROUNDS - it is the one exit that changes nothing and
			// says nothing, so a run silently dropped here looks exactly like a run that never started.
			if (token != _applyToken) { return; }

			if (!result.Found)
			{
				SetCard(NoReportsHeadline, day, result.Error ?? "Storm reports unavailable.", isRange ? last : null);
				if (immutable) { PastStatus.Failed(result.Error ?? "Storm reports unavailable."); }
				await ClearOverlayAsync();
				return;
			}

			if (immutable)
			{
				// The reports are the convective DAY's (12Z->12Z), not just the window's - the row says so.
				var n = result.Reports?.Count ?? result.Tornado + result.Wind + result.Hail;
				var which = isRange ? " those days" : " that day";
				if (n == 0) { PastStatus.Empty("none" + which); }
				else { PastStatus.Loaded(PastLayerStatus.Count(n, "report", "reports") + which); }
			}
			SetCounts(result);
			_loadedDay = day;
			_loadedLast = isRange ? last : null;
			var url = isRange ? _reportService.RangeUrl(day, last) : _reportService.LocalUrl(day);
			SetDataUrl(url);
			await _mapService.SetStormReportsSourceAsync(url);
			await PushKindsAsync();
			await _mapService.SetStormReportsOpacityAsync(_opacity);
			SetCard(SummaryFor(result), day, string.Empty, isRange ? last : null);

			// A range is drawn before IEM's full remarks are in; once the file has them, the map reads it again.
			if (result.FullRemarks is { } remarks && await remarks && token == _applyToken)
			{
				_logger.LogInformation("Storm reports: {First} to {Last} full remarks in after {Ms} ms", day, last, fetchClock.ElapsedMilliseconds);
				RemarksUpdated?.Invoke(this, EventArgs.Empty);
			}
		}

		/// <summary>NATIVE-MAP (bolt-on): the file at <see cref="DataUrl"/> was rewritten with IEM's full remarks. Unlike a
		/// DataUrl change, the reports are the same ones, so an open card stays open.</summary>
		public event EventHandler? RemarksUpdated;

		// Empty the overlay and forget the day, so nothing can later dedupe against a day that is no longer
		// drawn. The page also resets its own kind flags, which the show path above re-pushes.
		private async Task ClearOverlayAsync()
		{
			_loadedDay = null;
			_loadedLast = null;
			// The list goes with the dots: its rows would fly to reports that are no longer drawn.
			_all = Array.Empty<StormReportItem>();
			RebuildList();
			SetDataUrl(null);
			await _mapService.ClearStormReportsAsync();
		}

		// NATIVE-MAP hooks: what Anvil.App's Map/MapOverlays/MapOverlayStormReports.cs needs to draw the same dots

		private string? _dataUrl;

		/// <summary>
		/// The file the map's dots come from (StormReportService.LocalUrl of <see cref="LoadedDay"/>), null when none.
		/// Raised on EVERY push, even an unchanged URL: a live refresh rewrites the same file.
		/// </summary>
		public string? DataUrl => _dataUrl;

		/// <summary>The convective day the dots are for (null = none): the popup words a report's time with it.</summary>
		public DateOnly? LoadedDay => _loadedDay;

		private void SetDataUrl(string? url)
		{
			_dataUrl = url;
			OnPropertyChanged(nameof(LoadedDay));
			OnPropertyChanged(nameof(DataUrl));
		}

		/// <summary>A list row asked to show one report (see <see cref="FlyTo"/>); the native map flies there and opens its card.</summary>
		public event EventHandler<StormReportItem>? FocusRequested;

		private void SetCounts(StormReportResult result)
		{
			TornadoCount = result.Tornado;
			WindCount = result.Wind;
			HailCount = result.Hail;
			_all = result.Reports ?? Array.Empty<StormReportItem>();
			RebuildList();
		}

		// The card's headline. Important: The TOTAL, not the shown subset: the per-type rows underneath already say
		// which types are on, and a headline that moved every time a checkbox flipped would read as the data
		// changing rather than the filter.
		private static string SummaryFor(StormReportResult result)
		{
			var total = result.Tornado + result.Wind + result.Hail;
			return total == 1 ? "1 report" : $"{total} reports";
		}

		// The SPC "convective day" (12Z->12Z) containing an instant - the date SPC files that day's reports
		// under (before 12Z belongs to the previous convective day). Matches the outlook's valid window.
		private static DateOnly ConvectiveDay(DateTimeOffset instant)
		{
			var d = instant.UtcDateTime;
			return DateOnly.FromDateTime(d.Hour >= 12 ? d : d.AddDays(-1));
		}

		private static DateOnly TodayConvectiveDay() => ConvectiveDay(DateTimeOffset.UtcNow);
	}
}
