using System.ComponentModel;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Dialogs;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// PastCast's Timeframe card and the row under it (see the XAML header). The card opens the Timeframe window
	/// (PastCastTimeframeDialog); the window's draft lives there, so nothing here syncs widgets.
	/// </summary>
	public sealed partial class TemporalPanePastCastTimeframePicker : UserControl
	{
		public TemporalPanePastCastTimeframePicker()
		{
			InitializeComponent();
			// ⚠️ LIFETIME: Radar is an app singleton (its PropertyChanged fires on every playback tick) and the PastCast
			// window builds a new Content per open — listen only while loaded, or each closed window leaks.
			Loaded += (_, _) =>
			{
				if (ViewModel?.Radar is not RadarViewModel radar) return;
				radar.PropertyChanged -= OnRadarPropertyChanged; // never twice
				radar.PropertyChanged += OnRadarPropertyChanged;
				ApplyErrorState(); // catch a change made while unloaded
			};
			Unloaded += (_, _) => { if (ViewModel?.Radar is RadarViewModel radar) radar.PropertyChanged -= OnRadarPropertyChanged; };
		}

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPanePastCastTimeframePicker),
				new PropertyMetadata(null, (d, e) => ((TemporalPanePastCastTimeframePicker)d).OnViewModelChanged(e)));

		// ===== Set Timeframe's error state =====
		// ⚠️ THIS LISTENER EXISTS ONLY BECAUSE THE ERROR'S BRUSHES ARE VISUAL STATES (theme brushes can't be resolved in
		// C#). Every other value here is a plain x:Bind; do not route more through here.
		private void OnViewModelChanged(DependencyPropertyChangedEventArgs e)
		{
			if (e.OldValue is MapViewModel old && old.Radar is RadarViewModel oldRadar)
			{
				oldRadar.PropertyChanged -= OnRadarPropertyChanged;
			}
			if (e.NewValue is MapViewModel now && now.Radar is RadarViewModel radar && IsLoaded)
			{
				radar.PropertyChanged += OnRadarPropertyChanged;
			}
			ApplyErrorState();
		}

		private void OnRadarPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(RadarViewModel.HasReplayError)) { ApplyErrorState(); }
		}

		private void ApplyErrorState() =>
			VisualStateManager.GoToState(this,
				ViewModel?.Radar?.HasReplayError == true ? "ReplayErrorShown" : "NoReplayError", false);

		// ===== x:Bind functions =====

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		// The card's three faces: an error wins, then loaded, else the empty "Pick a timeframe".
		public Visibility EmptyFace(bool loaded, bool error) => ShownWhen(!loaded && !error);
		public Visibility LoadedFace(bool loaded, bool error) => ShownWhen(loaded && !error);

		// The row under the card: once something is loaded, or a load failed (so Load again can retry it).
		public Visibility RowShown(bool loaded, bool error) => ShownWhen(loaded || error);

		// Load again: the map holds only part of the timeframe (a cancelled load), or the last load failed.
		public Visibility LoadAgainShown(bool dirty, bool error) => ShownWhen(dirty || error);

		// "10:30 PM → 12:30 AM · 2 hours".
		public string RangeLine(string range, int durationIndex)
		{
			var options = ViewModel?.Radar?.PastEventDurationOptions;
			return options is not null && durationIndex >= 0 && durationIndex < options.Count
				? $"{range} · {options[durationIndex]}"
				: range;
		}

		// The error's first line ends in a colon that leads into the hint below it.
		public string ErrorFirstLine(string error) => error + ":";

		// Collapse a readout part that has nothing to say.
		public Visibility HasText(string? value) =>
			string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;

		// ===== The buttons =====

		// The card: open the Timeframe window; Load there writes the pickers, and the load runs here once it has closed.
		private async void OnCardClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel?.Radar is not RadarViewModel radar) return;
			if (await PastCastTimeframeDialog.ShowAsync(this, radar))
			{
				await LoadAsync(radar);
			}
		}

		private void OnEarlierClick(object sender, RoutedEventArgs e) => Shift(-60);
		private void OnLaterClick(object sender, RoutedEventArgs e) => Shift(60);

		// Move the loaded window by an hour (across midnight too) and load it. Stops at the archive's first day and today.
		private async void Shift(int minutes)
		{
			if (ViewModel?.Radar is not RadarViewModel radar) return;
			var draft = PastCastTimeframeDraft.From(radar);
			if (!draft.ShiftBy(minutes)) return;
			draft.ApplyTo(radar);
			await LoadAsync(radar);
		}

		private async void OnLoadAgainClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel?.Radar is RadarViewModel radar) await LoadAsync(radar);
		}

		private void OnClearClick(object sender, RoutedEventArgs e) => ViewModel?.ClearPastCastTimeframe();

		// On a successful load, hand focus back to the map so the user can click radar sites.
		private async Task LoadAsync(RadarViewModel radar)
		{
			if (await radar.LoadSelectedPastEventAsync())
			{
				FocusMap();
			}
		}

		// Return focus to the map (the native map host). Finds it because the pane shares the main window's XamlRoot.
		private void FocusMap()
		{
			if (XamlRoot?.Content is FrameworkElement root && root.FindName("NativeMapHost") is UIElement map)
			{
				map.Focus(FocusState.Programmatic);
			}
		}
	}
}
