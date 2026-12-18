namespace Anvil.ViewModels
{
	/// <summary>
	/// The loop's transport from the KEYBOARD: Space plays or stops, Left and Right step a frame. The keys drive the
	/// console that is showing: the ForeCast model's while it plays a run (<see cref="ShortRangeViewModel.IsModelConsoleShown"/>),
	/// radar's otherwise.
	/// </summary>
	/// <remarks>
	/// Important: each action does exactly what that console's own button does (RadarControls, ModelConsole), through the
	/// same public methods and the same gates, so a key can't do what a greyed button refuses. Only those methods are
	/// called: the radar loop's own code is in the sealed engine and is not changed here.
	/// Each action returns whether it acted, so the window marks the key handled only then.
	/// </remarks>
	public sealed class RadarLoopKeysViewModel
	{
		private readonly RadarViewModel _radar;
		private readonly ShortRangeViewModel _model;

		public RadarLoopKeysViewModel(RadarViewModel radar, ShortRangeViewModel model)
		{
			_radar = radar;
			_model = model;
		}

		/// <summary>The play / stop button: stop returns radar to the newest frame and the model to the frame nearest now.</summary>
		public bool PlayStop()
		{
			if (_model.IsModelConsoleShown)
			{
				var playback = _model.Playback;
				if (!playback.IsTransportEnabled) { return false; }
				if (playback.IsPlaying) { playback.Stop(); } else { playback.TogglePlay(); }
				return true;
			}
			if (!_radar.HasRadarLoop || !_radar.IsTransportEnabled) { return false; }
			if (_radar.IsPlaying) { _radar.StopRadarLoop(); } else { _radar.ToggleRadarPlay(); }
			return true;
		}

		/// <summary>The previous (-1) or next (+1) frame button. Stepping pauses playback, as the buttons do.</summary>
		public bool Step(int delta)
		{
			if (_model.IsModelConsoleShown)
			{
				if (!_model.Playback.IsTransportEnabled) { return false; }
				_model.Playback.StepFrame(delta);
				return true;
			}
			if (!_radar.HasRadarLoop || !_radar.IsTransportEnabled) { return false; }
			_radar.StepFrame(delta);
			return true;
		}
	}
}
