using System;
using System.ComponentModel;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// PastCast's Casting section in its low forms: what is casting, as <see cref="PastCastCastingWords"/>, and which of its buttons are of
	/// use. It only listens: to the radar's readouts, the Reports only range and the picked event.
	/// </summary>
	/// <remarks>The texts come from the PICKERS, which are the loaded window once a load has run (see TemporalPanePastCastCastingCard).</remarks>
	public sealed class PastCastCastingViewModel : ObservableObject
	{
		private readonly RadarViewModel _radar;
		private readonly PastCastSpan _span;
		private readonly SavedEventsViewModel _events;
		private PastCastCastingWords _words = PastCastCastingWords.For(new());
		private bool _canLoadAgain, _canClear;

		// All three live as long as this does, so nothing is ever unhooked.
		public PastCastCastingViewModel(RadarViewModel radar, PastCastSpan span, SavedEventsViewModel events)
		{
			_radar = radar;
			_span = span;
			_events = events;
			_radar.PropertyChanged += OnRadarChanged;
			_span.WindowChanged += (_, _) => Refresh();
			_events.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SavedEventsViewModel.PlayingTitle)) Refresh(); };
			Refresh();
		}

		public PastCastCastingWords Words { get => _words; private set => SetProperty(ref _words, value); }

		/// <summary>The map holds only part of the timeframe (a cancelled load), or the last load failed.</summary>
		public bool CanLoadAgain { get => _canLoadAgain; private set => SetProperty(ref _canLoadAgain, value); }

		/// <summary>Something is loaded: a radar timeframe or a Reports only range.</summary>
		public bool CanClear
		{
			get => _canClear;
			private set { if (SetProperty(ref _canClear, value)) OnPropertyChanged(nameof(TimeframeChoice)); }
		}

		/// <summary>The first choice's name. The other is always "Atlas Event".</summary>
		public string TimeframeChoice => CanClear ? "New timeframe" : "Own timeframe";

		// The radar's PropertyChanged fires on every playback tick, so by name.
		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(RadarViewModel.HasLoadedReplayWindow) or nameof(RadarViewModel.IsReplaySelectionDirty)
				or nameof(RadarViewModel.ReplayError) or nameof(RadarViewModel.HasReplayError) or nameof(RadarViewModel.ReplayCount)
				or nameof(RadarViewModel.ReplayCaption) or nameof(RadarViewModel.ReplaySite) or nameof(RadarViewModel.PastEventDateText)
				or nameof(RadarViewModel.PastEventRangeText) or nameof(RadarViewModel.PastEventDurationIndex))
			{
				Refresh();
			}
		}

		private void Refresh()
		{
			CanLoadAgain = _radar.IsReplaySelectionDirty || _radar.HasReplayError;
			CanClear = _radar.HasLoadedReplayWindow || _span.IsReportsOnly;
			Words = PastCastCastingWords.For(Facts());
		}

		private PastCastCastingFacts Facts()
		{
			var facts = new PastCastCastingFacts(_radar.HasLoadedReplayWindow, _span.IsReportsOnly, _radar.ReplayError, Days: _span.RangeTitle,
				Count: _radar.ReplayCount, Caption: _radar.ReplayCaption, Site: _radar.ReplaySite);
			if (_radar.PastEventDate is not { } day) return facts;
			var at = Math.Clamp(_radar.PastEventDurationIndex, 0, _radar.PastEventDurationOptions.Count - 1);
			return facts with
			{
				EventName = _events.PlayingName,
				Day = _events.HasPlaying ? _events.PlayingDay : UnitFormat.Day(day.DateTime),
				Times = LoopHoldingGateViewModel.EventTimesOf(day + _radar.PastEventTime, RadarViewModel.PastEventMinutesByIndex[at]),
				Length = _radar.PastEventDurationOptions[at],
			};
		}
	}
}
