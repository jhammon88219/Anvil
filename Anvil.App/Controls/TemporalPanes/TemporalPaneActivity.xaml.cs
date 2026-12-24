using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A mode's Activity section (see the XAML header). Everything it says is <see cref="TemporalActivityViewModel"/>'s (and its
	/// radar's / feeds'); this draws it, and picks one line or the table by its own height.
	/// </summary>
	public sealed partial class TemporalPaneActivity : UserControl
	{
		// Tone / state literals (see the XAML header's Important:): radar = the gate's built-bar blue; done / failed = the old
		// site-check toast's green / red; waiting / housekeeping = a neutral that reads on both themes.
		private static readonly SolidColorBrush RadarBrush = new(ColorHelper.FromArgb(0xFF, 0x5B, 0x8D, 0xEF));
		private static readonly SolidColorBrush NeutralBrush = new(ColorHelper.FromArgb(0xFF, 0x8A, 0x8F, 0x98));
		private static readonly SolidColorBrush DoneBrush = new(ColorHelper.FromArgb(0xFF, 0x3F, 0xB9, 0x50));
		private static readonly SolidColorBrush FailedBrush = new(ColorHelper.FromArgb(0xFF, 0xF8, 0x51, 0x49));

		private const double IdleOpacity = 0.45;

		// From this height on, the table: its first rows are in view and the rest scrolls. Below it, one line.
		private const double FullFrom = 130;

		private BarActivityViewModel? _radar;

		public TemporalPaneActivity()
		{
			InitializeComponent();
			// Attach on Loaded too: the visual states only apply once the control is in the tree, and a pane that is
			// unloaded and loaded again keeps the same Activity (no property change to re-attach it).
			Loaded += (_, _) => AttachRadar();
			Unloaded += (_, _) => DetachRadar();
			// The card is stretched to the section, so what it shows never changes its height and this cannot loop.
			SizeChanged += (_, e) => IsFull = e.NewSize.Height >= FullFrom;
		}

		/// <summary>This window's activity (MapViewModel.ActivityFor(mode)).</summary>
		public TemporalActivityViewModel? Activity
		{
			get => (TemporalActivityViewModel?)GetValue(ActivityProperty);
			set => SetValue(ActivityProperty, value);
		}

		public static readonly DependencyProperty ActivityProperty =
			DependencyProperty.Register(nameof(Activity), typeof(TemporalActivityViewModel), typeof(TemporalPaneActivity),
				new PropertyMetadata(null, (d, e) => ((TemporalPaneActivity)d).AttachRadar()));

		/// <summary>The section is tall enough for the table.</summary>
		public bool IsFull
		{
			get => (bool)GetValue(IsFullProperty);
			private set => SetValue(IsFullProperty, value);
		}

		public static readonly DependencyProperty IsFullProperty =
			DependencyProperty.Register(nameof(IsFull), typeof(bool), typeof(TemporalPaneActivity), new PropertyMetadata(false));

		private void OnPickPreviousClick(object sender, RoutedEventArgs e) => Activity?.PickPrevious();

		private void OnPickNextClick(object sender, RoutedEventArgs e) => Activity?.PickNext();

		// -- x:Bind helpers --

		public Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;


		// The radar's bar on the top edge: one line, and a radar to show.
		public Visibility EdgeProgressShown(bool full, bool radar) => !full && radar ? Visibility.Visible : Visibility.Collapsed;

		// The summary line only where there's no radar line to be the one line (ForeCast, PastCast).
		public Visibility SummaryShown(bool full, bool has, bool radar) => !full && has && !radar ? Visibility.Visible : Visibility.Collapsed;

		// Active = full strength; idle = dimmed, NEVER gone (the idle line stays readable). Only the RADAR's line dims: a
		// picked feed's line is full strength (a failed one must read red, not a faded red).
		public double LinesOpacity(bool active, bool radarPicked) => active || !radarPicked ? 1 : IdleOpacity;

		// A busy bar keeps its slot (the height holds) and only shows while the radar is busy - the idle countdown fill
		// is gone with every other countdown (2026-10-19).
		public double BusyOpacity(bool busy, bool has) => busy && has ? 1 : 0;

		public Visibility HasText(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		public GridLength Filled(double fraction) => new(System.Math.Clamp(fraction, 0, 1), GridUnitType.Star);

		public GridLength Rest(double fraction) => new(1 - System.Math.Clamp(fraction, 0, 1), GridUnitType.Star);

		public Brush ToneBrush(BarActivityTone tone) => tone switch
		{
			BarActivityTone.Housekeeping or BarActivityTone.Idle => NeutralBrush,
			BarActivityTone.Done => DoneBrush,
			BarActivityTone.Failed => FailedBrush,
			_ => RadarBrush,
		};

		// -- The tone edge follows the radar's tone; the red states follow the activity --

		private void AttachRadar()
		{
			DetachRadar();
			_activity = Activity;
			if (_activity is not null) _activity.PropertyChanged += OnActivityPropertyChanged;
			_radar = _activity?.Radar;
			if (_radar is not null) _radar.PropertyChanged += OnRadarPropertyChanged;
			ApplyTone();
			ApplyFailedStates();
		}

		private void DetachRadar()
		{
			if (_activity is not null) _activity.PropertyChanged -= OnActivityPropertyChanged;
			_activity = null;
			if (_radar is not null) _radar.PropertyChanged -= OnRadarPropertyChanged;
			_radar = null;
		}

		private TemporalActivityViewModel? _activity;

		private void OnActivityPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(TemporalActivityViewModel.PickedFailed) or nameof(TemporalActivityViewModel.LiveFailed)) ApplyFailedStates();
		}

		private void ApplyFailedStates()
		{
			VisualStateManager.GoToState(this, _activity?.PickedFailed == true ? "PickedFailed" : "PickedNormal", false);
			VisualStateManager.GoToState(this, _activity?.LiveFailed == true ? "LiveFailed" : "LiveNormal", false);
		}

		private void OnRadarPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(BarActivityViewModel.Tone) or nameof(BarActivityViewModel.IsShown)) ApplyTone();
		}

		// THE TONE EDGE: a loud tone (radar work / done / failed) while active colours the top line; otherwise it fades
		// out keeping its last brush, so a flash fades in its own colour.
		private void ApplyTone()
		{
			var r = _radar;
			var loud = r is { IsShown: true } && r.Tone is not (BarActivityTone.Idle or BarActivityTone.Housekeeping);
			if (loud) ToneEdge.Background = ToneBrush(r!.Tone);
			ToneEdge.Opacity = loud ? 1 : 0;
		}
	}
}
