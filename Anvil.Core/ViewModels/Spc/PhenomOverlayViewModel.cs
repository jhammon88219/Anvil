using System;
using System.Threading.Tasks;

namespace Anvil.ViewModels
{
	/// <summary>The flood row of BOTH watch overlays (NowCast + PastCast). Important: The colour is mirrored in
	/// watches.js STYLE (FA/FL/FF) - NWS's own Flood Watch SeaGreen; change both.</summary>
	public static class WatchFlood
	{
		public const string Label = "Flood";
		public const string Color = "#2E8B57";
	}

	/// <summary>
	/// Base for a CONVECTIVE ALERT overlay whose features carry a `phenom` of TO (tornado) or SV (severe
	/// thunderstorm) - the SPC watch boxes and the storm-based warning polygons, plus an optional third
	/// flood type (<see cref="SupportsFlashFlood"/>) and, warnings only, a fourth MA (special marine) type
	/// (<see cref="SupportsMarine"/>). Sits between
	/// <see cref="MapOverlayViewModel"/> (source / visibility / opacity / map-ready latch) and the two
	/// concrete VMs, and adds everything the NowCast window's two alert sections need: one toggle per
	/// phenomenon, that phenomenon's live count, and the section's summary card.
	///
	/// <para>Important: IT EXISTS FOR THE SAME REASON <c>geojson-overlay.js</c> DOES. Watches and warnings render
	/// through one shared JS factory because their map layers are the same shape; their view models are
	/// the same shape too, and this is where that lives. A third TO/SV overlay should derive from this,
	/// not copy it.</para>
	///
	/// <para>Important: THERE IS NO MASTER SHOW/HIDE ROW. The section used to carry one checkbox reading
	/// "Tornado / Severe Thunderstorm"; it is now one checkbox per type, plus a select-all in the section
	/// HEADER (<see cref="AllShown"/> / <see cref="ToggleAll"/>) that only writes the type ticks.
	/// <see cref="MapOverlayViewModel.IsVisible"/> is still the base's visibility gate, but it is DERIVED
	/// here (ticks AND <see cref="IsModeActive"/>) - the view never binds it.</para>
	/// </summary>
	public abstract class PhenomOverlayViewModel : MapOverlayViewModel
	{
		// Settings -> Units: the card's clock and the list rows re-word in place (every instance lives as long as the app).
		protected PhenomOverlayViewModel()
		{
			Anvil.Models.UnitFormat.Changed += (_, _) => OnUnitsChanged();
		}

		/// <summary>The units changed: re-raise every formatted text. A subclass with more adds to it.</summary>
		protected virtual void OnUnitsChanged()
		{
			RaiseCard();
			foreach (var row in ActiveAlerts) { row.RefreshUnits(); }
			foreach (var row in EndedAlerts) { row.RefreshUnits(); }
		}

		// -- What the map draws --

		// Important: BOTH TICKED BY DEFAULT, and that does NOT mean drawn at launch: a tick means "show this while
		// NowCast is on" (see IsModeActive). The map still starts clean; arming NowCast brings them up.
		private bool _showTornado = true;
		private bool _showSevere = true;
		private bool _isModeActive;

		/// <summary>Draw tornado (TO) features while the mode is on. Ticked by default.</summary>
		public bool ShowTornado
		{
			get => _showTornado;
			set { if (SetProperty(ref _showTornado, value)) { OnKindsChanged(); } }
		}

		/// <summary>Draw severe-thunderstorm (SV) features while the mode is on. Ticked by default.</summary>
		public bool ShowSevere
		{
			get => _showSevere;
			set { if (SetProperty(ref _showSevere, value)) { OnKindsChanged(); } }
		}

		private bool _showFlashFlood = true;

		/// <summary>
		/// Whether this overlay HAS a third, flood type. Warnings (Flash Flood Warning, FF) and watches (Flood
		/// Watch - FA zones, FL river points, and the rare Flash Flood Watch FF) both do now. Important: When false
		/// the tick is ignored by every aggregate below, so an overlay behaves exactly as it did with two types.
		/// </summary>
		public virtual bool SupportsFlashFlood => false;

		/// <summary>The flood row's name - "Flash flood" on warnings, "Flood" on watches (that row covers every
		/// flood watch: mostly Flood Watches, plus the Flash Flood Watch, rare but still issued).</summary>
		public virtual string FloodLabel => "Flash flood";

		/// <summary>The flood row's swatch - the literal the map draws (warnings.js FF / watches.js FA). DATA,
		/// never themed.</summary>
		public virtual string FloodColor => WarningsViewModel.FlashFloodFill;

		/// <summary>The tornado row's swatch - the colour the map draws this overlay's tornado kind in. DATA, never themed.</summary>
		public virtual string TornadoColor => WarningsViewModel.TornadoFill;

		/// <summary>The severe row's swatch - the colour the map draws this overlay's severe kind in. DATA, never themed.</summary>
		public virtual string SevereColor => WarningsViewModel.SevereFill;

		/// <summary>Whether a feature's phenom code is this overlay's flood type (FF, FA or FL). Warnings only
		/// ever carry FF, so one test serves both.</summary>
		public static bool IsFloodPhenom(string? phenom) => phenom is "FF" or "FA" or "FL";

		/// <summary>Draw flash-flood (FF) features while the mode is on. Ticked by default; meaningful
		/// only when <see cref="SupportsFlashFlood"/>.</summary>
		public bool ShowFlashFlood
		{
			get => _showFlashFlood;
			set { if (SetProperty(ref _showFlashFlood, value)) { OnKindsChanged(); } }
		}

		// The FF tick as it counts toward the aggregates - always false on an overlay without an FF type.
		private bool FlashFloodOn => SupportsFlashFlood && _showFlashFlood;

		private bool _showMarine = true;

		/// <summary>
		/// Whether this overlay HAS a fourth, MARINE type - the Special Marine Warning (MA.W), a storm-based polygon
		/// over coastal waters and the Great Lakes. Warnings only (NowCast + PastCast): there is no marine WATCH.
		/// Important: When false the tick is ignored by every aggregate below, exactly like <see cref="SupportsFlashFlood"/>.
		/// </summary>
		public virtual bool SupportsMarine => false;

		/// <summary>Draw special-marine (MA) features while the mode is on. Ticked by default; meaningful only when
		/// <see cref="SupportsMarine"/>.</summary>
		public bool ShowMarine
		{
			get => _showMarine;
			set { if (SetProperty(ref _showMarine, value)) { OnKindsChanged(); } }
		}

		// The MA tick as it counts toward the aggregates - always false on an overlay without a marine type.
		private bool MarineOn => SupportsMarine && _showMarine;

		private bool _showSnowSquall = true;

		/// <summary>
		/// Whether this overlay HAS a fifth, SNOW SQUALL type - the Snow Squall Warning (SQ.W), a storm-based polygon.
		/// NowCast warnings only (2026-12-14): PastCast's archive doesn't carry it yet. Important: When false the tick is
		/// ignored by every aggregate below, exactly like <see cref="SupportsMarine"/>.
		/// </summary>
		public virtual bool SupportsSnowSquall => false;

		/// <summary>Draw snow-squall (SQ) features while the mode is on. Ticked by default; meaningful only when
		/// <see cref="SupportsSnowSquall"/>.</summary>
		public bool ShowSnowSquall
		{
			get => _showSnowSquall;
			set { if (SetProperty(ref _showSnowSquall, value)) { OnKindsChanged(); } }
		}

		/// <summary>The SQ tick as it counts toward the aggregates - always false on an overlay without a snow squall
		/// type. Public for the native map's layer pick.</summary>
		public bool SnowSquallOn => SupportsSnowSquall && _showSnowSquall;

		/// <summary>Whether any type is ticked - the gate on the opacity slider and the card's footer.
		/// NOT the same as "on the map": that also needs <see cref="IsModeActive"/>.</summary>
		public bool AnyShown => _showTornado || _showSevere || FlashFloodOn || MarineOn || SnowSquallOn;

		/// <summary>The section header's tri-state: true = every type ticked, false = none, null = some.</summary>
		public bool? AllShown =>
			_showTornado && _showSevere && (!SupportsFlashFlood || _showFlashFlood) && (!SupportsMarine || _showMarine)
				&& (!SupportsSnowSquall || _showSnowSquall)
				? true : AnyShown ? null : false;

		/// <summary>
		/// The section header checkbox: ticks every type, unless every type is already ticked, in which case
		/// it clears them all. A partial section therefore goes to ALL on, the usual select-all convention.
		/// </summary>
		public void ToggleAll()
		{
			var on = AllShown != true;
			// Fields, then ONE OnKindsChanged - going through the setters would push a half-applied filter.
			var ffSame = !SupportsFlashFlood || _showFlashFlood == on;
			var maSame = !SupportsMarine || _showMarine == on;
			var sqSame = !SupportsSnowSquall || _showSnowSquall == on;
			if (_showTornado == on && _showSevere == on && ffSame && maSame && sqSame) { return; }
			_showTornado = on;
			_showSevere = on;
			if (SupportsFlashFlood) { _showFlashFlood = on; }
			if (SupportsMarine) { _showMarine = on; }
			if (SupportsSnowSquall) { _showSnowSquall = on; }
			OnPropertyChanged(nameof(ShowTornado));
			OnPropertyChanged(nameof(ShowSevere));
			OnPropertyChanged(nameof(ShowFlashFlood));
			OnPropertyChanged(nameof(ShowMarine));
			OnPropertyChanged(nameof(ShowSnowSquall));
			OnKindsChanged();
		}

		/// <summary>
		/// Whether the mode that owns this overlay is running (NowCast) - set by <c>MapViewModel</c>. The
		/// layer is drawn only while this is on AND a type is ticked.
		/// </summary>
		/// <remarks>
		/// Important: This REPLACED a HideAll() that cleared both ticks on entering replay and never restored them.
		/// Gating on the mode hides current-conditions alerts over historical radar just the same, and the
		/// ticks survive the round trip.
		/// </remarks>
		public bool IsModeActive
		{
			get => _isModeActive;
			set { if (SetProperty(ref _isModeActive, value)) { ApplyVisibility(); } }
		}

		private bool ShouldDraw => AnyShown && _isModeActive;

		// Important: Raised from ONE place because both setters land here and AnyShown (and the card's footer,
		// which reads it) depend on both - the same reason StormReportsViewModel funnels its three.
		// Important: KINDS BEFORE VISIBILITY: turning the first type on makes the overlay visible, which is what
		// triggers the page's lazy fetch and layer add - and that add reads the current filter. Push the
		// filter second and the layers appear for one frame carrying the PREVIOUS selection.
		private void OnKindsChanged()
		{
			OnPropertyChanged(nameof(AnyShown));
			OnPropertyChanged(nameof(AllShown));
			RaiseCard();
			foreach (var row in ActiveAlerts) { row.IsDrawn = IsTicked(row.Phenom); }
			foreach (var row in EndedAlerts) { row.IsDrawn = IsTicked(row.Phenom); }

			if (!IsMapReady) { return; }
			_ = SetKindsAsync(_showTornado, _showSevere, FlashFloodOn, MarineOn);
			ApplyVisibility();
		}

		private void ApplyVisibility() => IsVisible = ShouldDraw;

		// -- The section's LIST (NowCast warnings only for now: WarningsViewModel fills it; empty = collapsed) --

		// TWO lists (user's call, 2026-10-22): IN EFFECT on top, ENDED below behind a fold. A warning that ends MOVES
		// from one to the other. Important: Both are edited IN PLACE (RowSync) - never replaced, or they flash on every refresh.

		/// <summary>The alerts in effect, newest issued first.</summary>
		public System.Collections.ObjectModel.ObservableCollection<WarningListRow> ActiveAlerts { get; } = new();

		/// <summary>The day's ended alerts, newest ended first. Inert rows (no fly-to).</summary>
		public System.Collections.ObjectModel.ObservableCollection<WarningListRow> EndedAlerts { get; } = new();

		/// <summary>Whether either list has rows (the whole list area collapses otherwise).</summary>
		public bool HasAlertList => ActiveAlerts.Count > 0 || EndedAlerts.Count > 0;

		public bool HasActiveAlerts => ActiveAlerts.Count > 0;

		public bool HasEndedAlerts => EndedAlerts.Count > 0;

		/// <summary>"6" - the IN EFFECT header's count.</summary>
		public string ActiveAlertCount => ActiveAlerts.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

		/// <summary>"11" - the ENDED header's count (shown while folded too).</summary>
		public string EndedAlertCount => EndedAlerts.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

		private bool _showEndedList;

		/// <summary>The ENDED list is unfolded. Starts folded; persisted (AppSettings.WarningsShowEnded).</summary>
		public bool ShowEndedList
		{
			get => _showEndedList;
			set => SetProperty(ref _showEndedList, value);
		}

		/// <summary>Raise after editing the two lists.</summary>
		protected void RaiseAlertList()
		{
			OnPropertyChanged(nameof(HasAlertList));
			OnPropertyChanged(nameof(HasActiveAlerts));
			OnPropertyChanged(nameof(HasEndedAlerts));
			OnPropertyChanged(nameof(ActiveAlertCount));
			OnPropertyChanged(nameof(EndedAlertCount));
		}

		/// <summary>Whether a phenom's row is ticked (drawn) - a list row dims otherwise.</summary>
		protected bool IsTicked(string phenom) => phenom switch
		{
			"TO" => _showTornado,
			"SV" => _showSevere,
			"MA" => MarineOn,
			"SQ" => SnowSquallOn,
			_ => IsFloodPhenom(phenom) && FlashFloodOn,
		};

		/// <summary>A list row was clicked: fly there. Nothing on an overlay without a list.</summary>
		public virtual void FlyTo(WarningListRow row) { }

		/// <summary>Push the shown phenomena to the page (the feature-specific IMapService call).
		/// <paramref name="flashFlood"/> / <paramref name="marine"/> are always false on an overlay without that type.</summary>
		protected abstract Task SetKindsAsync(bool tornado, bool severe, bool flashFlood, bool marine);

		public override async Task OnMapsReadyAsync()
		{
			// Kinds FIRST (the page keeps the filter and applies it at layer-add), then the base pushes
			// visibility - same ordering rule as OnKindsChanged. IsVisible is written before the base sets
			// IsMapReady, so this assignment pushes nothing on its own.
			await SetKindsAsync(_showTornado, _showSevere, FlashFloodOn, MarineOn);
			IsVisible = ShouldDraw;
			await base.OnMapsReadyAsync();
		}

		// -- Live counts --

		private int _activeCount;
		private int _tornadoCount;
		private int _severeCount;

		/// <summary>Total active features in the latest fetch - the card's headline number.</summary>
		public int ActiveCount
		{
			get => _activeCount;
			private set { if (SetProperty(ref _activeCount, value)) { RaiseCard(); } }
		}

		/// <summary>Active tornado (TO) features - the count on the tornado row.</summary>
		public int TornadoCount
		{
			get => _tornadoCount;
			private set => SetProperty(ref _tornadoCount, value);
		}

		/// <summary>Active severe-thunderstorm (SV) features - the count on the severe row.</summary>
		public int SevereCount
		{
			get => _severeCount;
			private set => SetProperty(ref _severeCount, value);
		}

		private int _flashFloodCount;

		/// <summary>Active flash-flood (FF) features - the count on the flash-flood row.</summary>
		public int FlashFloodCount
		{
			get => _flashFloodCount;
			private set => SetProperty(ref _flashFloodCount, value);
		}

		private int _marineCount;

		/// <summary>Active special-marine (MA) features - the count on the marine row.</summary>
		public int MarineCount
		{
			get => _marineCount;
			private set => SetProperty(ref _marineCount, value);
		}

		private int _snowSquallCount;

		/// <summary>Active snow-squall (SQ) features - the count on the snow squall row and the NowCast Squall tile.</summary>
		public int SnowSquallCount
		{
			get => _snowSquallCount;
			private set => SetProperty(ref _snowSquallCount, value);
		}

		// -- The card --

		private DateTimeOffset? _lastUpdated;
		private string _errorMessage = string.Empty;

		/// <summary>When the counts were last confirmed by a fetch that pulled data; null before the first.
		/// A failed cycle leaves it alone, so its age is how stale the numbers are.</summary>
		public DateTimeOffset? LastUpdated => _lastUpdated;

		/// <summary>
		/// A cycle that actually pulled data: the counts, the "updated" stamp, and a cleared error.
		/// Important: Call on the UI thread - the refresh loops run on background timers.
		/// </summary>
		protected void ApplyRefreshed(int activeCount, int tornadoCount, int severeCount, int flashFloodCount = 0, int marineCount = 0,
			int snowSquallCount = 0)
		{
			TornadoCount = tornadoCount;
			SevereCount = severeCount;
			FlashFloodCount = flashFloodCount;
			MarineCount = marineCount;
			SnowSquallCount = snowSquallCount;
			_lastUpdated = DateTimeOffset.Now;
			OnPropertyChanged(nameof(LastUpdated));
			_errorMessage = string.Empty;
			ActiveCount = activeCount;
			RaiseCard();
		}

		/// <summary>
		/// A cycle that failed. The counts and the stamp are LEFT ALONE - the service keeps its
		/// last-known-good file on disk and the map keeps drawing it, so blanking the numbers would
		/// describe a state neither the cache nor the map is in. Only the footer changes.
		/// </summary>
		protected void ApplyRefreshFailed(string? message)
		{
			_errorMessage = string.IsNullOrWhiteSpace(message) ? string.Empty : message!;
			RaiseCard();
		}

		/// <summary>The card's headline: how many of this alert are in effect right now.</summary>
		public virtual string CardHeadline => ActiveCount switch
		{
			0 => $"No active {ItemNounPlural}",
			1 => $"1 active {ItemNounSingular}",
			_ => $"{ActiveCount} active {ItemNounPlural}",
		};

		/// <summary>The card's middle line: when the numbers above were last confirmed. A replay overlay says
		/// which moment they describe instead.</summary>
		public virtual string CardContext =>
			_lastUpdated is { } when
				? $"Updated {Anvil.Models.UnitFormat.Clock(when)}{CadenceSuffix}"
				: "Waiting for the first update…";

		/// <summary>The card's footer: a failure, else nothing.</summary>
		/// <remarks>
		/// Important: NO LINE ABOUT THE TICKED ROWS ("None shown - pick a type below", "Tornado only"), by the user's call
		/// (2026-10-10): it came and went as boxes were ticked, so the whole window jumped. A section's height must
		/// not change with what you tick - don't re-add a tick-driven card line.
		/// </remarks>
		public string CardFooter => _errorMessage;

		/// <summary>Singular noun for the headline ("watch" / "warning").</summary>
		protected abstract string ItemNounSingular { get; }

		/// <summary>Plural noun for the headline ("watches" / "warnings").</summary>
		protected abstract string ItemNounPlural { get; }

		/// <summary>
		/// Appended to the "Updated ..." line - how often this overlay re-checks. Empty by default; a feed
		/// whose cadence is worth stating (warnings poll adaptively) overrides it.
		/// </summary>
		protected virtual string CadenceSuffix => string.Empty;

		/// <summary>Re-raises all three card lines. They are computed, and every input to them -
		/// counts, the stamp, an error, the toggles - changes at a different moment.</summary>
		protected void RaiseCard()
		{
			OnPropertyChanged(nameof(CardHeadline));
			OnPropertyChanged(nameof(CardContext));
			OnPropertyChanged(nameof(CardFooter));
		}
	}
}
