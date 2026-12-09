using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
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
	/// Mesoscale discussions - SPC MDs and WPC MPDs (every <see cref="DiscussionKinds"/> kind) - as map areas
	/// AND as something to READ: a list of the window's discussions, a reader for the selected one (split
	/// into its sections), next/previous, and a click on the map selecting the discussion under it.
	/// NowCast and PastCast. Fetch/cache/text is <see cref="IMesoDiscussionService"/>.
	/// </summary>
	/// <remarks>
	/// Important: THE MAP DRAWS WHAT WAS IN EFFECT AT A MOMENT; THE LIST HOLDS THE WHOLE WINDOW. In PastCast the moment
	/// is the displayed radar frame (they follow the scrubber, like the alerts and storm cells); in NowCast it
	/// is now. The list keeps everything the window saw, so a discussion that expired an hour ago is still one
	/// click from being read - which live, on a quiet day, is most of them.
	/// <para>Important: KINDS ARE DATA: <see cref="Kinds"/> is built from <see cref="DiscussionKinds.All"/>, rendered by
	/// an ItemsControl, and persisted as ONE list of hidden ids - another kind needs no new property, row or
	/// setting.</para>
	/// </remarks>
	public sealed class MesoDiscussionsViewModel : ObservableObject
	{
		private readonly IMapService _mapService;
		private readonly IMesoDiscussionService _service;
		private readonly RadarViewModel _radar;
		private readonly IDispatcher _dispatcher;
		private readonly ILogger<MesoDiscussionsViewModel> _logger;

		private static readonly TimeSpan LiveSpan = TimeSpan.FromHours(24);
		// WHEN to refresh is the live-feed hub's (LiveFeedChannel; Settings -> Live Data).
		private readonly LiveFeedChannel _live;

		private readonly CancellationTokenSource _shutdown = new();
		private bool _isMapReady;
		private int _applyToken;
		private int _textToken;
		private FetchKey? _loadedKey;
		private FetchKey? _inFlightKey;
		private DateTimeOffset? _moment;

		private sealed record FetchKey(bool Live, DateTimeOffset Start, DateTimeOffset End);

		/// <summary>This feed's refresh timing for the NowCast activity expander (FeedStatus).</summary>
		public FeedStatus Status { get; }

		/// <summary>This layer's row in PastCast's activity expander (what the loaded event downloaded).</summary>
		public PastLayerStatus PastStatus { get; } = new(Models.LayerOrder.Discussions, "Discussions", "IEM");

		private readonly PastCastSpan _span;

		/// <param name="span">What PastCast has loaded (the radar's window or a Reports only range); null = the radar's window only.</param>
		public MesoDiscussionsViewModel(IMapService mapService, IMesoDiscussionService service, RadarViewModel radar,
			IDispatcher dispatcher, ILogger<MesoDiscussionsViewModel> logger, LiveFeedChannel? live = null, PastCastSpan? span = null)
		{
			_span = span ?? new PastCastSpan(radar);
			_span.WindowChanged += (_, _) => { OnPropertyChanged(nameof(ShowsWholeWindow)); Reconcile(); };
			Status = new FeedStatus(Models.LayerOrder.Discussions, "Mesoscale discussions", dispatcher);
			_live = live ?? LiveFeedChannel.Polling(Models.LiveFeedKind.Discussions, Models.LiveFeedKinds.DefaultPoll(Models.LiveFeedKind.Discussions));
			// A failed past fetch never set _loadedKey, so an ordinary ensure fetches again.
			PastStatus.OnRetry(() => _ = EnsureAsync(refresh: false));
			_mapService = mapService;
			_service = service;
			_radar = radar;
			_dispatcher = dispatcher;
			_logger = logger;
			Kinds = new ReadOnlyCollection<DiscussionKindRow>(
				DiscussionKinds.All.Select(k => new DiscussionKindRow(k, OnKindToggled)).ToList());
			_radar.PropertyChanged += OnRadarChanged;
			// Settings -> Units: rows, the card, the heading and the reader re-word in place.
			UnitFormat.Changed += (_, _) =>
			{
				foreach (var row in Discussions) { row.RefreshUnits(); }
				ApplyMoment(_moment, force: true);
				OnPropertyChanged(nameof(InEffectHeading));
				OnPropertyChanged(nameof(ReaderValid));
			};
		}

		// -- Kinds (one row each) --

		/// <summary>One row per kind: its toggle, colour and in-effect count.</summary>
		public IReadOnlyList<DiscussionKindRow> Kinds { get; }

		public bool AnyShown => Kinds.Any(k => k.IsShown);

		/// <summary>The section header's tri-state.</summary>
		public bool? AllShown => Kinds.All(k => k.IsShown) ? true : AnyShown ? null : false;

		public void ToggleAll()
		{
			var on = AllShown != true;
			foreach (var k in Kinds) { k.SetSilently(on); }
			OnKindToggled();
		}

		/// <summary>The hidden kinds' ids - the persisted form (null/empty = all shown).</summary>
		public List<string> HiddenKindIds => Kinds.Where(k => !k.IsShown).Select(k => k.Kind.Id).ToList();

		/// <summary>Restores <see cref="HiddenKindIds"/>; unknown ids are ignored, unlisted kinds are shown.</summary>
		public void RestoreHidden(IEnumerable<string> hidden)
		{
			var set = new HashSet<string>(hidden, StringComparer.Ordinal);
			foreach (var k in Kinds) { k.SetSilently(!set.Contains(k.Kind.Id)); }
			OnKindToggled();
		}

		/// <summary>Raised when a kind is toggled (the persistence hook).</summary>
		public event EventHandler? KindsChanged;

		private void OnKindToggled()
		{
			OnPropertyChanged(nameof(AnyShown));
			OnPropertyChanged(nameof(AllShown));
			OnPropertyChanged(nameof(CardFooter));
			KindsChanged?.Invoke(this, EventArgs.Empty);
			_ = PushKindsAsync();
		}

		private Task PushKindsAsync() => !_isMapReady ? Task.CompletedTask :
			_mapService.SetDiscussionKindsAsync(_isModeActive ? string.Join(",", Kinds.Where(k => k.IsShown).Select(k => k.Kind.Id)) : string.Empty);

		private bool _isModeActive;

		/// <summary>Whether NowCast or PastCast is running - set by <c>MapViewModel</c>.</summary>
		public bool IsModeActive
		{
			get => _isModeActive;
			set
			{
				if (!SetProperty(ref _isModeActive, value)) { return; }
				_ = PushKindsAsync();
				Reconcile();
			}
		}

		private double _opacity = 1.0;
		public double Opacity
		{
			get => _opacity;
			set { if (SetProperty(ref _opacity, value) && _isMapReady) { _ = _mapService.SetDiscussionsOpacityAsync(value); } }
		}

		// -- The list --

		/// <summary>Every discussion of the window, oldest first.</summary>
		public ObservableCollection<DiscussionRow> Discussions { get; } = new();

		public bool HasDiscussions => Discussions.Count > 0;

		private DiscussionRow? _selected;

		/// <summary>The discussion the reader shows (and the map outlines). Two-way with the list.</summary>
		public DiscussionRow? Selected
		{
			get => _selected;
			set
			{
				// A live refresh rebuilds the rows; re-selecting the SAME discussion must not reload (and flash)
				// the text being read.
				var sameDiscussion = _selected?.Discussion.Key == value?.Discussion.Key;
				var previous = _selected;
				if (!SetProperty(ref _selected, value)) { return; }
				if (previous is not null) { previous.IsSelected = false; }
				if (value is not null) { value.IsSelected = true; }
				OnPropertyChanged(nameof(HasSelection));
				OnPropertyChanged(nameof(CanStepPrevious));
				OnPropertyChanged(nameof(CanStepNext));
				if (sameDiscussion) { return; }
				if (_isMapReady) { _ = _mapService.SetDiscussionSelectedAsync(value?.Discussion.Key ?? string.Empty); }
				_ = LoadTextAsync(value);
			}
		}

		public bool HasSelection => _selected is not null;

		public bool CanStepPrevious => _selected is not null && Discussions.IndexOf(_selected) > 0;
		public bool CanStepNext => _selected is not null && Discussions.IndexOf(_selected) < Discussions.Count - 1;

		/// <summary>Reads the previous (-1) or next (+1) discussion in time order.</summary>
		public void Step(int delta)
		{
			if (Discussions.Count == 0) { return; }
			var i = _selected is null ? (delta > 0 ? -1 : Discussions.Count) : Discussions.IndexOf(_selected);
			var j = Math.Clamp(i + delta, 0, Discussions.Count - 1);
			Selected = Discussions[j];
		}

		/// <summary>A click on the map (MapOverlayDiscussions): read the discussion under it.</summary>
		public void SelectByKey(string key)
		{
			var row = Discussions.FirstOrDefault(d => d.Discussion.Key == key);
			if (row is null) { return; }
			OpenReader(row);
		}

		/// <summary>
		/// Open the reader (the Mesoscale Discussions WINDOW) on <paramref name="row"/>; with none, keep what is
		/// selected, else start on the first discussion in effect, else the first listed.
		/// </summary>
		public void OpenReader(DiscussionRow? row = null)
		{
			Selected = row ?? _selected ?? InEffect.FirstOrDefault() ?? Discussions.FirstOrDefault();
			ReaderRequested?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>A section row: select <paramref name="row"/> (the map outlines it) and frame it - the window is
		/// NOT opened (2026-10-21; "View all Discussions" opens it).</summary>
		public void FlyTo(DiscussionRow row)
		{
			Selected = row;
			ShowSelectedOnMap();
		}

		/// <summary>Frame the selected discussion's area on the map.</summary>
		public void ShowSelectedOnMap()
		{
			if (_selected is not null && _isMapReady) { _ = _mapService.FocusDiscussionAsync(_selected.Discussion.Key); }
		}

		/// <summary>Raised to OPEN the reader window - a map click or the section's button (a section row only flies).
		/// MapViewModel opens <c>IsMesoDiscussionOpen</c> on it.</summary>
		public event EventHandler? ReaderRequested;

		// -- The groups (the window's list): relative to the moment the map shows --
		// Important: Re-filled only when their MEMBERSHIP changes: a live refresh re-runs ApplyMoment every two minutes,
		// and a reset list would flicker under the pointer.

		/// <summary>In effect at the moment the map shows (also the section's short list).</summary>
		public ObservableCollection<DiscussionRow> InEffect { get; } = new();

		/// <summary>Expired before that moment (newest first).</summary>
		public ObservableCollection<DiscussionRow> Earlier { get; } = new();

		/// <summary>Issued after that moment - PastCast only (live, "now" has no later).</summary>
		public ObservableCollection<DiscussionRow> Later { get; } = new();

		public bool HasInEffect => InEffect.Count > 0;
		public bool HasEarlier => Earlier.Count > 0;
		public bool HasLater => Later.Count > 0;

		/// <summary>The section's list heading: "In effect now" (NowCast) or "In effect at 4:51 PM" (PastCast).</summary>
		public string InEffectHeading =>
			ShowsWholeWindow && _loadedKey is { Live: false } ? $"Issued {_span.RangeText}"
			: _loadedKey is { Live: true } || _moment is null
			? "In effect now"
			: $"In effect at {UnitFormat.Clock(_moment.Value)}";

		private void RefillGroups()
		{
			var t = _moment;
			Refill(InEffect, Discussions.Where(r => r.IsInEffect));
			Refill(Earlier, t is { } at ? Discussions.Where(r => r.Discussion.Expires <= at).Reverse() : Enumerable.Empty<DiscussionRow>());
			Refill(Later, t is { } at2 ? Discussions.Where(r => r.Discussion.Issued > at2) : Enumerable.Empty<DiscussionRow>());
			OnPropertyChanged(nameof(HasInEffect));
			OnPropertyChanged(nameof(HasEarlier));
			OnPropertyChanged(nameof(HasLater));
			OnPropertyChanged(nameof(InEffectHeading));
		}

		private static void Refill(ObservableCollection<DiscussionRow> target, IEnumerable<DiscussionRow> rows)
		{
			var list = rows.ToList();
			if (target.SequenceEqual(list)) { return; }
			target.Clear();
			foreach (var r in list) { target.Add(r); }
		}

		// -- The reader: the selected discussion's text, by section --

		private MesoDiscussionText? _text;
		private string _readerStatus = string.Empty;

		public string ReaderTitle => _selected is { } s ? $"{s.Discussion.Label} · {s.Discussion.Kind.Issuer}" : string.Empty;
		public string ReaderValid => _selected is { } s
			? $"{UnitFormat.DateWeekday(s.Discussion.Issued)} · {UnitFormat.Clock(s.Discussion.Issued)} → {UnitFormat.Clock(s.Discussion.Expires)}"
			: string.Empty;
		public string ReaderAreas => _text?.AreasAffected ?? string.Empty;
		public string ReaderConcerning => _text is { Concerning.Length: > 0 } t ? t.Concerning : _selected?.Discussion.Concerning ?? string.Empty;
		public string ReaderWatch => _selected?.Discussion.WatchProbability is int p ? $"{p}%" : string.Empty;
		/// <summary>The watch probability as 0-100 for the reader's meter (0 when the discussion carries none).</summary>
		public double ReaderWatchPercent => _selected?.Discussion.WatchProbability ?? 0;
		public bool HasReaderWatch => _selected?.Discussion.WatchProbability is not null;
		public string ReaderSummary => _text?.Summary ?? string.Empty;
		public string ReaderDiscussion => _text?.Discussion ?? string.Empty;
		public string ReaderSignature =>
			_text is null ? string.Empty :
			string.Join(" · ", new[] { _text.Forecasters, _text.Attn.Length > 0 ? "ATTN " + _text.Attn : string.Empty }.Where(s => s.Length > 0));
		public string ReaderStatus => _readerStatus;
		public Uri? ReaderUrl => _selected is { } s ? new Uri(s.Discussion.WebUrl) : null;

		private async Task LoadTextAsync(DiscussionRow? row)
		{
			var token = ++_textToken;
			_text = null;
			_readerStatus = row is null ? string.Empty : "Loading the discussion…";
			RaiseReader();
			if (row is null) { return; }

			MesoDiscussionText? text;
			try { text = await _service.GetTextAsync(row.Discussion); }
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Discussion text failed for {Product}", row.Discussion.ProductId);
				text = null;
			}
			if (token != _textToken) { return; }
			_text = text;
			_readerStatus = text is null ? "The text isn't available — open it on the issuer's site." : string.Empty;
			RaiseReader();
		}

		private void RaiseReader()
		{
			foreach (var name in new[] { nameof(ReaderTitle), nameof(ReaderValid), nameof(ReaderAreas), nameof(ReaderConcerning),
				nameof(ReaderWatch), nameof(ReaderWatchPercent), nameof(HasReaderWatch),
				nameof(ReaderSummary), nameof(ReaderDiscussion), nameof(ReaderSignature),
				nameof(ReaderStatus), nameof(ReaderUrl) })
			{
				OnPropertyChanged(name);
			}
		}

		// -- The card --

		private string _cardHeadline = "No discussions";
		private string _cardContext = string.Empty;
		private string _cardMessage = string.Empty;

		public string CardHeadline { get => _cardHeadline; private set => SetProperty(ref _cardHeadline, value); }
		public string CardContext { get => _cardContext; private set => SetProperty(ref _cardContext, value); }

		// No tick-driven line ("None shown...") - a section's height must not change with what you tick
		// (PhenomOverlayViewModel.CardFooter).
		public string CardFooter => _cardMessage;

		private void SetMessage(string message)
		{
			if (_cardMessage == message) { return; }
			_cardMessage = message;
			OnPropertyChanged(nameof(CardFooter));
		}

		// -- Lifecycle --

		public async Task OnMapsReadyAsync()
		{
			_isMapReady = true;
			await _mapService.SetDiscussionsOpacityAsync(_opacity);
			await PushKindsAsync();
			Reconcile();
		}

		/// <summary>Starts the live refresh loop (called once at launch).</summary>
		public void StartBackgroundRefresh() => _ = BackgroundRefresh.RunLiveAsync(_live, first =>
		{
			if (!first)
			{
				_dispatcher.Post(() =>
				{
					if (DesiredKey() is { Live: true }) { _ = EnsureAsync(refresh: true); }
				});
			}
			return Task.FromResult(_live.Schedule(Status));
		}, _shutdown.Token);

		public void Shutdown() => _shutdown.Cancel();

		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(RadarViewModel.DisplayedFrameTimeUtc):
					if (_loadedKey is { Live: false }) { ApplyMoment(_radar.DisplayedFrameTimeUtc); }
					break;
				// Important: A LOAD, not a picker move - the same two names every PastCast overlay keys on.
				case nameof(RadarViewModel.IsPastEventMode):
				case nameof(RadarViewModel.HasLoadedReplayWindow):
					OnPropertyChanged(nameof(ShowsWholeWindow));
					Reconcile();
					break;
			}
		}

		/// <summary>Reports only has no radar frame to follow, so every discussion of the range counts and is drawn
		/// (the user's call, 2026-12-07).</summary>
		public bool ShowsWholeWindow => _span.IsReportsOnly;

		// -- Core --

		private FetchKey? DesiredKey()
		{
			if (!_isModeActive) { return null; }
			if (_radar.IsPastEventMode)
			{
				return _span.StartUtc is { } s && _span.EndUtc is { } e ? new FetchKey(false, s, e) : null;
			}
			return new FetchKey(true, default, default);
		}

		private void Reconcile()
		{
			if (!_isMapReady) { return; }
			var want = DesiredKey();
			if (want is null)
			{
				if (_loadedKey is not null) { _ = ClearAsync(); }
				CardHeadline = "No discussions";
				CardContext = string.Empty;
				SetMessage(_isModeActive && _radar.IsPastEventMode ? "Load a timeframe to see its discussions" : string.Empty);
				PastStatus.Idle();
				return;
			}
			if (!Equals(want, _loadedKey)) { _ = EnsureAsync(refresh: false); }
		}

		private async Task EnsureAsync(bool refresh)
		{
			if (!_isMapReady || DesiredKey() is not { } key) { return; }
			// Important:Important: DEDUPE BEFORE TAKING A TOKEN, AND NEVER TOUCH _applyToken ON A CALL THAT BAILS.
			if (Equals(_inFlightKey, key)) { return; }
			if (!refresh && Equals(_loadedKey, key)) { return; }

			var token = ++_applyToken;
			if (!refresh) { SetMessage("Loading…"); }
			if (!key.Live) { PastStatus.Loading(); }
			var end = key.Live ? DateTimeOffset.UtcNow : key.End;
			var start = key.Live ? end - LiveSpan : key.Start;

			MesoDiscussionFetch fetch;
			_inFlightKey = key;
			if (key.Live) { Status.Checking(); }
			try { fetch = await _service.FetchAsync(start, end, key.Live); }
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Discussions fetch failed");
				fetch = MesoDiscussionFetch.Failed("Discussions unavailable.");
			}
			finally { _inFlightKey = null; }

			if (key.Live) { if (fetch.Found) { Status.Succeeded(); } else { Status.Failed(); } }
			if (token != _applyToken) { return; }
			if (!key.Live)
			{
				if (!fetch.Found) { PastStatus.Failed(fetch.Error ?? "Discussions unavailable."); }
				else if (fetch.Discussions.Count == 0) { PastStatus.Empty(); }
				else { PastStatus.Loaded(PastLayerStatus.Count(fetch.Discussions.Count, "discussion", "discussions")); }
			}
			if (!fetch.Found)
			{
				if (!refresh) { await ClearAsync(); }
				SetMessage(fetch.Error ?? "Discussions unavailable.");
				return;
			}

			var keepKey = _selected?.Discussion.Key;
			var sameWindow = Equals(_loadedKey, key);
			_loadedKey = key;
			// Important: Rebuild the rows ONLY when the list changed: clearing a ListView's source drops its selection,
			// which would blank the reader every two minutes while you read a live discussion.
			if (!sameWindow || !Discussions.Select(r => r.Discussion.Key).SequenceEqual(fetch.Discussions.Select(d => d.Key)))
			{
				Discussions.Clear();
				foreach (var d in fetch.Discussions) { Discussions.Add(new DiscussionRow(d)); }
				OnPropertyChanged(nameof(HasDiscussions));
				// A refresh keeps what you were reading; a new window starts with nothing selected.
				Selected = keepKey is null || !sameWindow ? null : Discussions.FirstOrDefault(r => r.Discussion.Key == keepKey);
			}

			await _mapService.SetDiscussionsSourceAsync(fetch.Url);
			_dataUrl = fetch.Url;
			OnPropertyChanged(nameof(DataUrl)); // raised even for the same url: a live refresh rewrote the file
			await PushKindsAsync();
			await _mapService.SetDiscussionsOpacityAsync(_opacity);
			if (_selected is not null) { await _mapService.SetDiscussionSelectedAsync(_selected.Discussion.Key); }
			SetMessage(fetch.Error ?? string.Empty);
			ApplyMoment(key.Live ? DateTimeOffset.UtcNow : _radar.DisplayedFrameTimeUtc, force: true);
		}

		// The moment the map shows and the counts describe.
		private void ApplyMoment(DateTimeOffset? t, bool force = false)
		{
			if (!force && t == _moment) { return; }
			var moved = t != _moment;
			_moment = t;
			if (moved) { OnPropertyChanged(nameof(Moment)); }
			if (_isMapReady) { _ = _mapService.SetDiscussionTimeAsync(t?.ToUnixTimeMilliseconds()); }

			// Reports only: every discussion of the range counts as shown.
			var whole = ShowsWholeWindow && _loadedKey is { Live: false };
			foreach (var row in Discussions) { row.IsInEffect = whole || t is { } at && row.Discussion.IsInEffectAt(at); }
			foreach (var k in Kinds) { k.Count = Discussions.Count(r => r.IsInEffect && r.Discussion.Kind == k.Kind); }

			var inEffect = Discussions.Count(r => r.IsInEffect);
			// ONE card line (2026-10-21): the section header already says "discussions", so the headline doesn't.
			CardHeadline = whole ? (inEffect == 0 ? "None issued" : $"{inEffect} issued")
				: inEffect == 0 ? "None in effect" : $"{inEffect} in effect";
			var listed = Discussions.Count == 1 ? "1 listed" : $"{Discussions.Count} listed";
			CardContext = _loadedKey is { Live: true }
				? $"{Discussions.Count} in the last 24 h"
				: whole ? _span.RangeText
				: t is { } at2 ? $"At {UnitFormat.Clock(at2)} · {listed}" : listed;
			OnPropertyChanged(nameof(InEffectHeading));
			RefillGroups();
		}

		private async Task ClearAsync()
		{
			++_applyToken;
			_loadedKey = null;
			Selected = null;
			Discussions.Clear();
			OnPropertyChanged(nameof(HasDiscussions));
			foreach (var k in Kinds) { k.Count = 0; }
			RefillGroups();
			await _mapService.ClearDiscussionsAsync();
			_dataUrl = string.Empty;
			OnPropertyChanged(nameof(DataUrl));
		}

		// NATIVE-MAP: what the native map reads instead of being pushed (MapOverlayDiscussions).

		private string _dataUrl = string.Empty;

		/// <summary>The window's cached file, as its virtual-host URL (empty = none). Raised on every push, the same url
		/// included, because a live refresh rewrites the file in place.</summary>
		public string DataUrl => _dataUrl;

		/// <summary>The moment the map shows: the displayed radar frame (PastCast) or now (NowCast); null = none yet.</summary>
		public DateTimeOffset? Moment => _moment;
	}

	/// <summary>One kind's row in the section: toggle, colour, in-effect count.</summary>
	public sealed class DiscussionKindRow : ObservableObject
	{
		private readonly Action _changed;
		private bool _isShown = true;
		private int _count;

		internal DiscussionKindRow(DiscussionKind kind, Action changed)
		{
			Kind = kind;
			_changed = changed;
		}

		public DiscussionKind Kind { get; }
		public string Label => Kind.RowLabel;
		public string Fill => Kind.Fill;
		public string ToolTip => $"Show {Kind.Issuer} {Kind.ProductName.ToLowerInvariant()}s";

		public bool IsShown
		{
			get => _isShown;
			set { if (SetProperty(ref _isShown, value)) { _changed(); } }
		}

		internal void SetSilently(bool shown)
		{
			if (_isShown == shown) { return; }
			_isShown = shown;
			OnPropertyChanged(nameof(IsShown));
		}

		public int Count { get => _count; internal set => SetProperty(ref _count, value); }
	}

	/// <summary>One discussion in the list.</summary>
	public sealed class DiscussionRow : ObservableObject
	{
		private bool _isInEffect;

		internal DiscussionRow(MesoDiscussion d) => Discussion = d;

		public MesoDiscussion Discussion { get; }
		public string Label => Discussion.Label;
		public string Fill => Discussion.Kind.Fill;

		/// <summary>The CONCERNING line, or the product name when the index carried none (older SPC MDs).</summary>
		public string Headline => Discussion.Concerning.Length > 0 ? Discussion.Concerning : Discussion.Kind.ProductName;

		public string TimeText => $"{UnitFormat.Clock(Discussion.Issued)} → {UnitFormat.Clock(Discussion.Expires)}";

		/// <summary>The section row's short name: the number alone ("1505") - the kind's colour bar says MD or MPD.</summary>
		public string NumberText => Discussion.Number.ToString("0000", CultureInfo.InvariantCulture);

		/// <summary>The section row's effective range, compact: "2:10-3:45 PM", "11:50 AM-1:20 PM" across noon, "19:10-20:45Z".</summary>
		public string RangeText => UnitFormat.ClockSpan(Discussion.Issued, Discussion.Expires);

		/// <summary>Settings -> Units changed: re-word the times.</summary>
		internal void RefreshUnits()
		{
			OnPropertyChanged(nameof(TimeText));
			OnPropertyChanged(nameof(RangeText));
		}
		public string WatchText => Discussion.WatchProbability is int p ? $"{p}%" : string.Empty;

		/// <summary>In effect at the moment the map shows - the list dims the rest.</summary>
		public bool IsInEffect { get => _isInEffect; internal set => SetProperty(ref _isInEffect, value); }

		private bool _isSelected;

		/// <summary>The one the reader shows - the window's list highlights it (set by the VM's Selected).</summary>
		public bool IsSelected { get => _isSelected; internal set => SetProperty(ref _isSelected, value); }
	}
}
