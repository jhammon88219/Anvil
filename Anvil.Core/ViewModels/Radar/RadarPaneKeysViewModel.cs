using System;
using System.ComponentModel;
using Anvil.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Anvil.ViewModels
{
	/// <summary>
	/// Product and tilt from the KEYBOARD and the Radar menu's pane lines: which pane the keys act on
	/// (<see cref="TargetPane"/>, the last one clicked), whether a pane can change right now, and the two actions
	/// (<see cref="PickProduct"/> for keys 1 to 7, <see cref="StepTilt"/> for up and down).
	/// </summary>
	/// <remarks>
	/// Important: it only writes the SAME values the Radar menu's pickers bind (<see cref="RadarPaneViewModel.ProductIndex"/>,
	/// <see cref="RadarPaneViewModel.TiltIndex"/>), so the section, the menu and a key can never disagree, and it uses their
	/// gates, so a key can't do what a greyed picker refuses.
	/// Each pane has its own tilt; with the chain link closed (<see cref="AreTiltsLinked"/>) one pane's pick moves them all.
	/// </remarks>
	public sealed class RadarPaneKeysViewModel : ObservableObject
	{
		private readonly RadarViewModel _radar;
		private readonly ShortRangeViewModel _model;
		private int _targetPane;

		public RadarPaneKeysViewModel(RadarViewModel radar, ShortRangeViewModel model)
		{
			_radar = radar;
			_model = model;
			_radar.PropertyChanged += OnRadarChanged;
			_model.PropertyChanged += OnModelChanged;
		}

		/// <summary>The pane the keys act on: the last one clicked, pane 0 at launch and again whenever the layout no
		/// longer shows it.</summary>
		public int TargetPane
		{
			get => _targetPane;
			private set
			{
				if (SetProperty(ref _targetPane, value)) { OnPropertyChanged(nameof(TargetNote)); }
			}
		}

		/// <summary>A pane was clicked (the map, its tile in Products and Tilts, or its menu line). A pane that isn't up is ignored.</summary>
		public void Target(int pane)
		{
			if (pane >= 0 && pane < _radar.VisiblePaneCount) { TargetPane = pane; }
		}

		/// <summary>A radar site is loaded, so product and tilt mean something.</summary>
		public bool IsReady => _radar.HasRadarLoop;

		/// <summary>The menu's note beside the keys: which pane they act on. Empty with one pane up, or no site.</summary>
		public string TargetNote => _radar.IsSinglePane || !_radar.HasRadarLoop
			? string.Empty
			: _radar.AreTiltsLinked
				? $"product on {_radar.Panes[_targetPane].Name}, tilt on all"
				: $"product and tilt on {_radar.Panes[_targetPane].Name}";

		/// <summary>The Radar menu's chain link. Closing it moves every pane to the target pane's tilt.</summary>
		public bool AreTiltsLinked
		{
			get => _radar.AreTiltsLinked;
			set => _radar.SetTiltsLinked(value, _targetPane);
		}

		/// <summary>The menu's line under the panes: why ALL of them are greyed. Empty otherwise; a pane that only isn't up
		/// gets no words (the user's call, 2026-12-15).</summary>
		/// <remarks>Important: raised on every layout change too, even when the words stay the same: the menu's lines
		/// refresh their greying on it.</remarks>
		public string PanesNote =>
			!_radar.HasRadarLoop ? "Pick a radar site first."
			: IsModelIn(0) ? "The ForeCast model is on the map, so radar products are off."
			: string.Empty;

		/// <summary>The pane is up and draws radar (not the ForeCast model).</summary>
		public bool IsPaneLive(int pane) =>
			_radar.HasRadarLoop && pane >= 0 && pane < _radar.VisiblePaneCount && !IsModelIn(pane);

		/// <summary>The pane's product can change now: <see cref="IsPaneLive"/> and the headers' own gate.</summary>
		public bool CanPickProduct(int pane) => IsPaneLive(pane) && _radar.IsTransportEnabled;

		/// <summary>The pane's tilt can change now: <see cref="IsPaneLive"/> and the headers' own gate.</summary>
		public bool CanPickTilt(int pane) => IsPaneLive(pane) && _radar.CanPickTilt;

		/// <summary>Key 1 to 7: the target pane draws that product, in the picker's order. False when it can't now.</summary>
		public bool PickProduct(int number)
		{
			if (!CanPickProduct(_targetPane) || number < 1 || number > _radar.RadarProductOptions.Count) { return false; }
			_radar.Panes[_targetPane].ProductIndex = number - 1;
			return true;
		}

		/// <summary>The target pane takes the tilt at this place in the list. False when it can't now.</summary>
		public bool PickTilt(int index)
		{
			if (!CanPickTilt(_targetPane) || index < 0 || index >= _radar.RadarTiltOptions.Count) { return false; }
			_radar.Panes[_targetPane].TiltIndex = index;
			return true;
		}

		/// <summary>Up (+1) or down (-1) one elevation, stopping at the ends. False when the tilt can't change now.</summary>
		public bool StepTilt(int step)
		{
			if (!CanPickTilt(_targetPane)) { return false; }
			var pane = _radar.Panes[_targetPane];
			pane.TiltIndex = Math.Clamp(pane.TiltIndex + step, 0, pane.TiltOptions.Count - 1);
			return true;
		}

		private bool IsModelIn(int pane) =>
			ShortRangeViewModel.ModelInPane(_model.IsDrawing, _model.IsCompareActive, pane);

		private void OnRadarChanged(object? sender, PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(RadarViewModel.VisiblePaneCount):
					if (_targetPane >= _radar.VisiblePaneCount) { TargetPane = 0; }
					RaiseAll();
					break;
				case nameof(RadarViewModel.AreTiltsLinked):
					OnPropertyChanged(nameof(AreTiltsLinked));
					OnPropertyChanged(nameof(TargetNote));
					break;
				case nameof(RadarViewModel.HasRadarLoop):
				case nameof(RadarViewModel.SelectedRadarOption):
					RaiseAll();
					break;
			}
		}

		private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(ShortRangeViewModel.IsDrawing) or nameof(ShortRangeViewModel.IsCompareActive))
			{
				RaiseAll();
			}
		}

		private void RaiseAll()
		{
			OnPropertyChanged(nameof(IsReady));
			OnPropertyChanged(nameof(TargetNote));
			OnPropertyChanged(nameof(PanesNote));
		}
	}
}
