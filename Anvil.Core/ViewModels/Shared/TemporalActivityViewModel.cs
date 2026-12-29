using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// ONE temporal mode's ACTIVITY (its Activity section, <c>TemporalPanes/TemporalPane...Activity</c>, a view per mode): the radar's live
	/// work (<see cref="Radar"/>, NowCast only), the mode's live feeds (<see cref="Feeds"/>, in the window's layer order),
	/// and the one-line feed summary a section too short for the table shows. The section's height decides which (the view's).
	/// </summary>
	/// <remarks>
	/// Important: ONLY THAT MODE'S WORK (the user's rule, 2026-10-16): NowCast = the live poll, the site check and its six live
	/// feeds; ForeCast = the SPC outlooks (2026-10-19); PastCast what the loaded event downloaded. Give a mode its own by building it with a radar activity and/or feeds in <c>MapViewModel</c>.
	/// Important: NOTHING TICKS: every row shows clock times (FeedStatus), so there is no timer here (removed 2026-10-19).
	/// </remarks>
	public sealed class TemporalActivityViewModel : ObservableObject
	{
		private string _summary = string.Empty;
		private bool _summaryHasFailure;

		/// <param name="live">Where the feeds' updates come from (the Full table's SOURCE LINE); null = no line.</param>
		/// <param name="pastLayers">PastCast's LAYER, RESULT, SOURCE rows (what the loaded event downloaded); null = none.</param>
		public TemporalActivityViewModel(BarActivityViewModel? radar, IEnumerable<FeedStatus> feeds,
			LiveDataViewModel? live = null,
			IEnumerable<PastLayerStatus>? pastLayers = null)
		{
			Radar = radar;
			Live = live;
			Feeds = new ObservableCollection<FeedStatus>(feeds);
			PastLayers = new ObservableCollection<PastLayerStatus>(pastLayers ?? Array.Empty<PastLayerStatus>());
			foreach (var f in Feeds) f.PropertyChanged += OnFeedChanged;
			foreach (var l in PastLayers) l.PropertyChanged += OnPastLayerChanged;
			if (Radar is not null)
			{
				Radar.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName is nameof(BarActivityViewModel.Line) or nameof(BarActivityViewModel.Tone)
						or nameof(BarActivityViewModel.IsShown)) RefreshPicked();
				};
				// A site click answers on the radar line, whatever was picked (canvas "Activity band site-load phases").
				Radar.SiteLoadStarted += (_, _) =>
				{
					_picked = null;
					RefreshPicked();
				};
			}
			if (Live is not null) Live.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(LiveDataViewModel.SourceLine) or nameof(LiveDataViewModel.LinkState)) RefreshPicked();
			};
			Feeds.CollectionChanged += (_, _) => RefreshPicked();
			RefreshSummary();
			RefreshPicked();
		}

		// -- THE PICKED LINE (2026-12-11, canvas "Activity expander one-line summary", version B): the band's always-shown
		// line steps with its arrows through the radar, each feed (layer order), then the live source, wrapping at both
		// ends. NowCast only (it needs the radar line). The pick lasts the session; a feed that leaves falls back to radar. --

		private object? _picked; // null = the radar; else a FeedStatus or Live
		private string _pickedLine = string.Empty, _pickedPosition = string.Empty;
		private bool _pickedFailed, _liveFailed, _hasPicker;

		/// <summary>The arrows show: NowCast, with more than one stop.</summary>
		public bool HasPicker { get => _hasPicker; private set => SetProperty(ref _hasPicker, value); }

		/// <summary>The always-shown line: the radar's <see cref="BarActivityViewModel.Line"/>, a feed's
		/// <see cref="FeedStatus.Line"/>, or the live source's line.</summary>
		public string PickedLine { get => _pickedLine; private set => SetProperty(ref _pickedLine, value); }

		/// <summary>"1/8" - where the pick sits among the stops.</summary>
		public string PickedPosition { get => _pickedPosition; private set => SetProperty(ref _pickedPosition, value); }

		/// <summary>The picked feed failed, the picked live source is lost, or the radar is flashing a failure: the line
		/// reads red.</summary>
		public bool PickedFailed { get => _pickedFailed; private set => SetProperty(ref _pickedFailed, value); }

		/// <summary>The live source is down or needs an account: the table's source line reads red.</summary>
		public bool LiveFailed { get => _liveFailed; private set => SetProperty(ref _liveFailed, value); }

		public void PickNext() => Step(+1);

		public void PickPrevious() => Step(-1);

		private List<object?> Stops()
		{
			var stops = new List<object?>();
			if (!HasRadar) return stops;
			stops.Add(null);
			stops.AddRange(Feeds);
			if (Live is not null) stops.Add(Live);
			return stops;
		}

		private void Step(int by)
		{
			var stops = Stops();
			if (stops.Count < 2) return;
			var at = Math.Max(0, stops.IndexOf(_picked));
			_picked = stops[(at + by + stops.Count) % stops.Count];
			RefreshPicked();
		}

		private void RefreshPicked()
		{
			var stops = Stops();
			if (!stops.Contains(_picked)) _picked = null;
			foreach (var f in Feeds) f.IsPicked = ReferenceEquals(f, _picked);
			HasPicker = stops.Count > 1;
			OnPropertyChanged(nameof(IsRadarPicked));
			PickedPosition = stops.Count > 0 ? $"{stops.IndexOf(_picked) + 1}/{stops.Count}" : string.Empty;
			LiveFailed = Live?.LinkState is Services.LiveLinkState.Down or Services.LiveLinkState.NeedsAccount;
			switch (_picked)
			{
				case FeedStatus f:
					PickedLine = f.Line;
					PickedFailed = f.State == FeedState.Failed;
					break;
				case LiveDataViewModel l:
					PickedLine = l.SourceLine;
					PickedFailed = LiveFailed;
					break;
				default:
					PickedLine = Radar?.Line ?? string.Empty;
					PickedFailed = Radar is { IsShown: true, Tone: BarActivityTone.Failed }; // a failed flash reads red
					break;
			}
		}

		/// <summary>The radar is the picked stop (the default).</summary>
		public bool IsRadarPicked => _picked is null;

		// -- PastCast: what the loaded event downloaded --

		/// <summary>PastCast's rows, top first in the window's layer order (<see cref="ApplyLayerOrder"/>).</summary>
		public ObservableCollection<PastLayerStatus> PastLayers { get; }

		public bool HasPastLayers => PastLayers.Count > 0;

		private string _eventLine = string.Empty, _eventTitle = string.Empty;

		/// <summary>The loaded event's site and day ("KTLX, May 20, 2013"), empty before a load.</summary>
		public string EventLine { get => _eventLine; private set => SetProperty(ref _eventLine, value); }

		/// <summary>And its times: "KTLX, May 20, 2013, 2:30 to 4:30 PM", with a dot before the times.</summary>
		public string EventTitle { get => _eventTitle; private set => SetProperty(ref _eventTitle, value); }

		/// <summary>Sets the event's words (PastRadarLoadRow, from the loop holding gate).</summary>
		internal void SetEvent(string day, string times = "")
		{
			EventLine = day;
			EventTitle = times.Length == 0 ? day : $"{day} · {times}";
		}

		private PastLayerState _loadState = PastLayerState.Waiting;
		private string _shortSummary = string.Empty;
		private bool _canRetry;

		/// <summary>How the whole load stands: Waiting, Loading, Failed (a layer did, and nothing is still loading) or Loaded.</summary>
		public PastLayerState LoadState { get => _loadState; private set => SetProperty(ref _loadState, value); }

		/// <summary><see cref="Summary"/> where it does not fit: "1 of 9 layers failed" when one did, else the same words.</summary>
		public string ShortSummary { get => _shortSummary; private set => SetProperty(ref _shortSummary, value); }

		/// <summary>A failed layer can be fetched again, and nothing is still loading.</summary>
		public bool CanRetry { get => _canRetry; private set => SetProperty(ref _canRetry, value); }

		/// <summary>The line's Retry: every failed layer that can be fetched again, and no other.</summary>
		public void RetryFailed()
		{
			// Listed first: a retry changes the rows' states.
			foreach (var layer in PastLayers.Where(l => l.CanRetry).ToList()) { layer.Retry(); }
		}

		private void OnPastLayerChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(PastLayerStatus.State) or nameof(PastLayerStatus.ResultText)) { RefreshSummary(); }
		}

		/// <summary>The radar's live work (NowCast); null for a mode without radar activity.</summary>
		public BarActivityViewModel? Radar { get; }

		public bool HasRadar => Radar is not null;

		/// <summary>The mode's live feeds, top first in the window's layer order (<see cref="ApplyLayerOrder"/>).</summary>
		public ObservableCollection<FeedStatus> Feeds { get; }

		/// <summary>
		/// Adds or removes a feed's row - a feed that only works while its layer is on (ForeCast's HRRR, while Short Range
		/// is ticked). Added at the END; <see cref="ApplyLayerOrder"/> then sorts it into place.
		/// </summary>
		internal void SetFeedShown(FeedStatus feed, bool shown)
		{
			if (shown == Feeds.Contains(feed)) return;
			if (shown)
			{
				Feeds.Add(feed);
				feed.PropertyChanged += OnFeedChanged;
			}
			else
			{
				Feeds.Remove(feed);
				feed.PropertyChanged -= OnFeedChanged;
			}
			OnPropertyChanged(nameof(HasFeeds));
			OnPropertyChanged(nameof(HasContent));
			OnPropertyChanged(nameof(HasFeedTable));
			OnPropertyChanged(nameof(HasSummary));
			RefreshSummary();
		}

		public bool HasFeeds => Feeds.Count > 0;

		/// <summary>The live source behind the feeds - the Full table's last line (NowCast only).</summary>
		public LiveDataViewModel? Live { get; }

		public bool HasLive => Live is not null;

		/// <summary>Anything to show at all - false = a bare band with no tab.</summary>
		public bool HasContent => HasRadar || HasFeeds || HasPastLayers;

		/// <summary>The FEED, LAST, NEXT table shows (NowCast, ForeCast) - PastCast has its own.</summary>
		public bool HasFeedTable => HasRadar || HasFeeds;

		/// <summary>There's a one-line <see cref="Summary"/> to show.</summary>
		public bool HasSummary => HasFeeds || HasPastLayers;

		// -- The FEED SUMMARY: one line that names a feed only when it has a problem --

		/// <summary>"All 6 feeds current, last 12:04:31 PM", "Tropical failed at 12:00 PM", "2 feeds failed: ...",
		/// "4 of 6 feeds current, ..." while some haven't reported yet, "Feeds starting" before any have.</summary>
		public string Summary { get => _summary; private set => SetProperty(ref _summary, value); }

		/// <summary>The summary is about a failure (the view gives it the failed dot).</summary>
		public bool SummaryHasFailure { get => _summaryHasFailure; private set => SetProperty(ref _summaryHasFailure, value); }

		private string _nextLine = string.Empty;

		/// <summary>The feeds' next check: "Next ~2:00 PM" (the soonest), "Next when issued" while a live source carries them all,
		/// empty before one is scheduled. ForeCast's.</summary>
		public string NextLine { get => _nextLine; private set => SetProperty(ref _nextLine, value); }

		private void RefreshNext()
		{
			NextLine = Feeds.Min(f => f.NextCheck) is { } next ? $"Next ~{FeedStatus.ClockMinutes(next)}"
				: Feeds.Any(f => f.IsLive) ? "Next when issued"
				: string.Empty;
		}

		private void OnFeedChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(FeedStatus.NextText)) { RefreshNext(); }
			if (e.PropertyName is nameof(FeedStatus.State) or nameof(FeedStatus.LastUpdated) or nameof(FeedStatus.FailedAt) or nameof(FeedStatus.LastText))
			{
				RefreshSummary();
			}
			if (e.PropertyName is nameof(FeedStatus.Line) or nameof(FeedStatus.State) && ReferenceEquals(sender, _picked)) RefreshPicked();
		}

		private void RefreshSummary()
		{
			if (HasPastLayers)
			{
				RefreshPastSummary();
				return;
			}
			RefreshNext();
			var failed = Feeds.Where(f => f.State == FeedState.Failed).ToList();
			SummaryHasFailure = failed.Count > 0;
			if (failed.Count == 1)
			{
				var at = failed[0].FailedAt is { } t ? $" at {FeedStatus.ClockMinutes(t)}" : string.Empty;
				Summary = $"{failed[0].Name} failed{at}";
				return;
			}
			if (failed.Count > 1)
			{
				Summary = $"{failed.Count} feeds failed: {string.Join(", ", failed.Select(f => f.Name))}";
				return;
			}
			// A feed whose LAST is words (a model run's progress) LEADS the line in its own words - "HRRR 17Z, 7/18, ..." -
			// and the rest are summed up after it as usual.
			var noted = Feeds.Where(f => f.HasNote).ToList();
			var lead = string.Join(" · ", noted.Select(f => $"{f.Name} {f.LastText}"));
			var rest = Feeds.Where(f => !f.HasNote).ToList();
			var restLine = SummaryOf(rest);
			Summary = lead.Length == 0 ? restLine : restLine.Length == 0 ? lead : $"{lead} · {restLine}";
		}

		private string SummaryOf(IReadOnlyList<FeedStatus> feeds)
		{
			var current = feeds.Where(f => f.LastUpdated is not null).ToList();
			// ONE feed (ForeCast's outlooks) is named, not counted: "Outlooks current, last ...", "Outlooks starting".
			var single = feeds.Count == 1 ? feeds[0].Name : null;
			if (current.Count == 0)
			{
				return feeds.Count == 0 ? string.Empty : single is not null ? $"{single} starting" : "Feeds starting";
			}
			var last = FeedStatus.Clock(current.Max(f => f.LastUpdated!.Value));
			if (single is not null) return $"{single} current · last {last}";
			return current.Count == feeds.Count
				? $"All {feeds.Count} feeds current · last {last}"
				: $"{current.Count} of {feeds.Count} feeds current · last {last}";
		}

		// PastCast's line (both states): "Load an event to see what it downloads", "Loading, 6 of 9 layers in",
		// "All 9 layers loaded", "8 of 9 layers loaded, Damage surveys failed", "7 of 9 ..., 2 failed: a, b".
		private void RefreshPastSummary()
		{
			var total = PastLayers.Count;
			var failed = PastLayers.Where(l => l.State == PastLayerState.Failed).ToList();
			var done = PastLayers.Count(l => l.IsIn);
			SummaryHasFailure = failed.Count > 0;
			LoadState = PastLayers.All(l => l.State == PastLayerState.Waiting) ? PastLayerState.Waiting
				: PastLayers.Any(l => l.State == PastLayerState.Loading) ? PastLayerState.Loading
				: failed.Count > 0 ? PastLayerState.Failed
				: PastLayerState.Loaded;
			CanRetry = LoadState == PastLayerState.Failed && failed.Any(l => l.CanRetry);
			Summary = PastSummary(total, done, failed);
			ShortSummary = LoadState == PastLayerState.Failed ? $"{failed.Count} of {total} layers failed" : Summary;
		}

		private string PastSummary(int total, int done, List<PastLayerStatus> failed) => LoadState switch
		{
			PastLayerState.Waiting => "Load an event to see what it downloads",
			PastLayerState.Loading => $"Loading · {done} of {total} layers in",
			_ => failed.Count switch
			{
				0 when done == total => $"All {total} layers loaded",
				0 => $"{done} of {total} layers loaded",
				1 => $"{done} of {total} layers loaded · {failed[0].Name} failed",
				_ => $"{done} of {total} layers loaded · {failed.Count} failed: {string.Join(", ", failed.Select(l => l.Name))}",
			},
		};

		// -- Row order --

		/// <summary>Re-sort <see cref="Feeds"/> and <see cref="PastLayers"/> to the window's layer order (top first);
		/// unknown ids keep their place at the end.</summary>
		public void ApplyLayerOrder(IReadOnlyList<string> topFirst)
		{
			// First place wins if a saved order ever repeats an id (a plain ToDictionary would throw).
			var rank = topFirst.Select((id, i) => (id, i)).GroupBy(p => p.id).ToDictionary(g => g.Key, g => g.First().i);
			Sort(Feeds, f => f.LayerId);
			Sort(PastLayers, l => l.LayerId);

			void Sort<T>(ObservableCollection<T> rows, Func<T, string> idOf)
			{
				var sorted = rows.OrderBy(r => rank.TryGetValue(idOf(r), out var n) ? n : int.MaxValue).ToList();
				for (var i = 0; i < sorted.Count; i++)
				{
					var at = rows.IndexOf(sorted[i]);
					if (at != i) rows.Move(at, i);
				}
			}
		}
	}
}
