using System;
using System.Globalization;
using Anvil.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>Where a feed's refresh stands.</summary>
	public enum FeedState { Waiting, Checking, Ok, Failed }

	/// <summary>
	/// ONE live feed's timing for the mode's Activity section - a row of its FEED, LAST, NEXT table
	/// (warnings, watches, reports, cells, tropical, MDs, and the radar's live poll). Each feed VM owns one (<c>Status</c>);
	/// its refresh LOOP ends every cycle with <c>LiveFeedChannel.Schedule(Status)</c> (-> <see cref="Scheduled"/> or
	/// <see cref="Live"/>), its FETCH calls <see cref="Checking"/> /
	/// <see cref="Succeeded"/> / <see cref="Failed"/>.
	/// </summary>
	/// <remarks>
	/// Important: CLOCK TIMES, NEVER COUNTDOWNS (the user's call, 2026-10-19: several counting lines were distracting). Nothing here
	/// ticks - every text changes only when the feed does something.
	/// Important: THREAD-SAFE BY POSTING: the loops run on pool threads, so every mutation hops to the UI thread through the
	/// dispatcher before it touches a property (no dispatcher = the caller is already on the UI thread - the radar's row).
	/// Important: TRUTH ONLY: LAST is a fetch that pulled data; a failed cycle leaves it alone (its age is the staleness).
	/// </remarks>
	public sealed class FeedStatus : ObservableObject
	{
		private const string RetryWords = "retry"; // Every's word during a failed fetch's quick retries

		private readonly IDispatcher? _dispatcher;
		private FeedState _state = FeedState.Waiting;
		private DateTimeOffset? _lastUpdated, _failedAt, _nextCheck;
		private string _every = string.Empty, _lastText = "—", _nextText = "—";
		private string? _lastNote; // SucceededWith's words for LAST, instead of the clock
		private bool _live;

		/// <param name="layerId">The feed's <c>Models.LayerOrder</c> id - its place in the window's layer order.</param>
		/// <param name="dispatcher">Null = every call already arrives on the UI thread.</param>
		public FeedStatus(string layerId, string name, IDispatcher? dispatcher)
		{
			LayerId = layerId;
			Name = name;
			_dispatcher = dispatcher;
			_line = LineNow();
		}

		public string LayerId { get; }
		public string Name { get; }

		public FeedState State { get => _state; private set => SetProperty(ref _state, value); }

		/// <summary>How often the feed checks: "15 s" / "2 min" / "scan" / "live". No column since 2026-12-11; the row's
		/// hover hint says it (<see cref="EveryHint"/>).</summary>
		public string Every { get => _every; private set => SetProperty(ref _every, value); }

		/// <summary>The row's hover hint (the EVERY column moved here, 2026-12-11, as PastCast's SOURCE did):
		/// "Checks every 2 min", "Checks each radar scan", "Live, arrives when issued"; empty before the first schedule.</summary>
		public string EveryHint => _live ? "Live, arrives when issued"
			: _every == RetryWords ? "The last check failed, trying again"
			: _every == "scan" ? "Checks each radar scan"
			: _every.Length == 0 ? string.Empty
			: $"Checks every {_every}";

		private string _line = string.Empty;
		/// <summary>This feed as the Activity section's ONE line, when the arrows pick it (2026-12-11):
		/// "Watches current · next 11:01:27 AM", "Warnings live · last 10:59:57 AM", "Storm cells failed · retry 11:01:25 AM".</summary>
		public string Line { get => _line; private set => SetProperty(ref _line, value); }

		private bool _isPicked;
		/// <summary>The expander's arrows picked this feed (TemporalActivityViewModel): its row is shaded.</summary>
		public bool IsPicked { get => _isPicked; internal set => SetProperty(ref _isPicked, value); }

		/// <summary>The LAST column: "12:04:31 PM" (last pulled data), "Checking", "failed 12:00 PM", "-".</summary>
		public string LastText { get => _lastText; private set => SetProperty(ref _lastText, value); }

		/// <summary>The NEXT column: the clock time of the next check, or "-" before one is scheduled.</summary>
		public string NextText { get => _nextText; private set => SetProperty(ref _nextText, value); }

		public DateTimeOffset? LastUpdated => _lastUpdated;

		/// <summary>The clock time of the next check; null before one is scheduled, and while a live source carries the feed.</summary>
		public DateTimeOffset? NextCheck => _nextCheck;

		/// <summary>A connected live source carries it: the next fetch is when something is issued.</summary>
		public bool IsLive => _live;

		/// <summary>LAST is words, not a clock (<see cref="SucceededWith"/>) - the summary line quotes them.</summary>
		public bool HasNote => _lastNote is not null && _state != FeedState.Failed;
		public DateTimeOffset? FailedAt => _failedAt;

		// -- Feed hooks (any thread) --

		/// <summary>The loop set its next cycle <paramref name="interval"/> from now.</summary>
		internal void Scheduled(TimeSpan interval) => Run(() =>
		{
			_live = false;
			_nextCheck = DateTimeOffset.Now + interval;
			Every = EveryWords(interval);
			Refresh();
		});

		/// <summary>The next check is at <paramref name="next"/> (a planner that knows the moment, like the radar's).</summary>
		internal void ScheduledAt(DateTimeOffset? next, string every) => Run(() =>
		{
			_live = false;
			_nextCheck = next;
			Every = every;
			Refresh();
		});

		/// <summary>A connected live source carries this feed: EVERY "live", NEXT "when issued" (no clock time - the next
		/// fetch is whenever the NWS issues something; LiveFeedChannel).</summary>
		internal void Live() => Run(() =>
		{
			_nextCheck = null;
			_live = true;
			Every = "live";
			Refresh();
		});

		/// <summary>The last fetch failed and a quick retry is due <paramref name="delay"/> from now. NEXT shows its clock
		/// time, even while a live source carries the feed (the retry does not wait for a product).</summary>
		internal void Retrying(TimeSpan delay) => Run(() =>
		{
			_live = false;
			_nextCheck = DateTimeOffset.Now + delay;
			Every = RetryWords;
			Refresh();
		});

		/// <summary>A fetch started.</summary>
		internal void Checking() => Run(() => { State = FeedState.Checking; Refresh(); });

		/// <summary>A fetch pulled data (or confirmed nothing newer exists).</summary>
		internal void Succeeded() => Run(() =>
		{
			_lastNote = null;
			_lastUpdated = DateTimeOffset.Now;
			_failedAt = null;
			State = FeedState.Ok;
			OnPropertyChanged(nameof(LastUpdated));
			OnPropertyChanged(nameof(FailedAt));
			Refresh();
		});

		/// <summary>A fetch pulled data, and LAST should say what rather than when - a model run's progress ("17Z, 7/18").
		/// The clock time still counts as the feed's last update (the summary's "last ...").</summary>
		internal void SucceededWith(string lastText) => Run(() =>
		{
			_lastNote = lastText;
			_lastUpdated = DateTimeOffset.Now;
			_failedAt = null;
			State = FeedState.Ok;
			OnPropertyChanged(nameof(LastUpdated));
			OnPropertyChanged(nameof(FailedAt));
			Refresh();
		});

		/// <summary>A fetch failed (the feed keeps its last good data on screen).</summary>
		internal void Failed() => Run(() =>
		{
			_failedAt = DateTimeOffset.Now;
			State = FeedState.Failed;
			OnPropertyChanged(nameof(FailedAt));
			Refresh();
		});

		private void Run(Action action)
		{
			if (_dispatcher is null) action();
			else _dispatcher.Post(action);
		}

		private void Refresh()
		{
			LastText = State switch
			{
				FeedState.Checking => "Checking",
				FeedState.Failed when _failedAt is { } f => $"failed {ClockMinutes(f)}",
				_ => _lastNote ?? (_lastUpdated is { } u ? Clock(u) : "—"),
			};
			NextText = _live ? "when issued" : _nextCheck is { } n ? Clock(n) : "—";
			OnPropertyChanged(nameof(EveryHint));
			Line = LineNow();
		}

		private string LineNow()
		{
			var next = _live ? null : _nextCheck is { } n ? Clock(n) : null;
			return State switch
			{
				FeedState.Failed => next is null ? $"{Name} failed" : $"{Name} failed · retry {next}",
				FeedState.Checking => $"{Name} checking",
				FeedState.Ok when _lastNote is not null => $"{Name} {_lastNote}",
				FeedState.Ok when _live && _lastUpdated is { } u => $"{Name} live · last {Clock(u)}",
				FeedState.Ok => next is null ? $"{Name} current" : $"{Name} current · next {next}",
				_ => next is null ? $"{Name} waiting" : $"{Name} waiting · next {next}",
			};
		}

		/// <summary>The EVERY column's words for an interval: "15 s" under 90 s, else whole minutes ("2 min").</summary>
		internal static string EveryWords(TimeSpan interval) =>
			interval.TotalSeconds < 90 ? $"{interval.TotalSeconds:0} s" : $"{interval.TotalMinutes:0} min";

		// Settings -> Units (clock + zone). Activity texts are rebuilt on every feed event, so a change shows at the next one.
		internal static string Clock(DateTimeOffset t) => Models.UnitFormat.ClockSeconds(t);

		internal static string ClockMinutes(DateTimeOffset t) => Models.UnitFormat.Clock(t);
	}
}
