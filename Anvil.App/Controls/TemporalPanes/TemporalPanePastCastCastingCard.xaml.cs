using System.ComponentModel;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Dialogs;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// PastCast's one card: what is casting, then the two doors (your own timeframe, or an Atlas event). See the XAML
	/// header. The timeframe door opens the Timeframe window (PastCastTimeframeDialog); its draft lives there.
	/// </summary>
	public sealed partial class TemporalPanePastCastCastingCard : UserControl
	{
		public TemporalPanePastCastCastingCard()
		{
			InitializeComponent();
			// Important: LIFETIME. Radar is an app singleton (its PropertyChanged fires on every playback tick) and the
			// PastCast window builds a new Content per open, so listen only while loaded, or each closed window leaks.
			Loaded += (_, _) =>
			{
				if (ViewModel?.Radar is not RadarViewModel radar) return;
				radar.PropertyChanged -= OnRadarPropertyChanged; // never twice
				radar.PropertyChanged += OnRadarPropertyChanged;
				ApplyStates(); // catch a change made while unloaded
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
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPanePastCastCastingCard),
				new PropertyMetadata(null, (d, e) => ((TemporalPanePastCastCastingCard)d).OnViewModelChanged(e)));

		// ===== The edge's and the error's states =====
		// Important: THIS LISTENER EXISTS ONLY BECAUSE THOSE BRUSHES ARE VISUAL STATES (theme brushes can't be resolved
		// in C#). Every other value here is a plain x:Bind; do not route more through here.
		private void OnViewModelChanged(DependencyPropertyChangedEventArgs e)
		{
			if (e.NewValue is not null) Bindings.Update(); // the template's Binding may set it after x:Bind has run once with nothing
			if (e.OldValue is MapViewModel old && old.Radar is RadarViewModel oldRadar)
			{
				oldRadar.PropertyChanged -= OnRadarPropertyChanged;
			}
			if (e.NewValue is MapViewModel now && now.Radar is RadarViewModel radar && IsLoaded)
			{
				radar.PropertyChanged += OnRadarPropertyChanged;
			}
			ApplyStates();
		}

		private void OnRadarPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(RadarViewModel.IsReplaySelectionDirty) or nameof(RadarViewModel.HasReplayError))
			{
				ApplyStates();
			}
		}

		private void ApplyStates()
		{
			var radar = ViewModel?.Radar;
			VisualStateManager.GoToState(this, radar?.IsReplaySelectionDirty == true ? "SelectionDirty" : "SelectionClean", false);
			VisualStateManager.GoToState(this, radar?.HasReplayError == true ? "ReplayErrorShown" : "NoReplayError", false);
		}

		// ===== x:Bind functions =====

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		// The readout's faces: an error wins, then loaded (own timeframe or a saved event), else "Nothing yet".
		public Visibility EmptyFace(bool loaded, bool error, bool reportsOnly) => ShownWhen(!loaded && !error && !reportsOnly);

		// Clear shows for a radar timeframe or a Reports only range.
		public Visibility AnyLoaded(bool loaded, bool reportsOnly) => ShownWhen(loaded || reportsOnly);
		public Visibility LoadedFace(bool loaded, bool error) => ShownWhen(loaded && !error);
		public Visibility OwnFace(bool loaded, bool error, bool playing) => ShownWhen(loaded && !error && !playing);
		public Visibility EventFace(bool loaded, bool error, bool playing) => ShownWhen(loaded && !error && playing);

		// Load again: the map holds only part of the timeframe (a cancelled load), or the last load failed.
		public Visibility LoadAgainShown(bool dirty, bool error) => ShownWhen(dirty || error);

		public double ClearHeight(bool dirty, bool error) => dirty || error ? 28 : 32;

		// The timeframe door's words follow what is casting (the Atlas door's are fixed in XAML). Two words each, no ellipsis: they must fit half the foot bar.
		public string TimeframeDoorText(bool loaded, bool reportsOnly) => loaded || reportsOnly ? "New timeframe" : "Own timeframe";

		// "10:30 PM -> 12:30 AM, 2 hours".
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

		// Your own timeframe: open the Timeframe window; Load there writes the pickers, and the load runs here once it has closed.
		private async void OnTimeframeClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel is MapViewModel map) await OpenTimeframeAsync(this, map);
		}

		/// <summary>Opens the Timeframe window (<paramref name="showReportsOnly"/> presets its Show switch, for the title
		/// row's mode words, which are a view of their own: TemporalPanePastCastCastingMode) and runs a radar load once it has closed. A Reports only range is loaded by the window itself (no
		/// radar), so only the focus moves here.</summary>
		internal static async Task OpenTimeframeAsync(FrameworkElement from, MapViewModel map, bool? showReportsOnly = null)
		{
			switch (await PastCastTimeframeDialog.ShowAsync(from, map, showReportsOnly))
			{
				case PastCastTimeframeLoad.Radar: await LoadAsync(from, map.Radar); break;
				case PastCastTimeframeLoad.ReportsOnly: FocusMap(from); break;
			}
		}

		// An Atlas event: the Anvil Atlas, on its Past events tab.
		private void OnOpenAtlasClick(object sender, RoutedEventArgs e) => ViewModel?.OpenAtlasOnEvents();

		private async void OnLoadAgainClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel?.Radar is RadarViewModel radar) await LoadAsync(this, radar);
		}

		private void OnClearClick(object sender, RoutedEventArgs e) => ViewModel?.ClearPastCastTimeframe();

		// On a successful load, hand focus back to the map so the user can click radar sites.
		internal static async Task LoadAsync(FrameworkElement from, RadarViewModel radar)
		{
			if (await radar.LoadSelectedPastEventAsync())
			{
				FocusMap(from);
			}
		}

		// Return focus to the map (the native map host). Docked, the section shares the main window's XamlRoot; floating, it
		// does not, and the focus stays in its own window.
		private static void FocusMap(FrameworkElement from)
		{
			if (from.XamlRoot?.Content is FrameworkElement root && root.FindName("NativeMapHost") is UIElement map)
			{
				map.Focus(FocusState.Programmatic);
			}
		}
	}
}
