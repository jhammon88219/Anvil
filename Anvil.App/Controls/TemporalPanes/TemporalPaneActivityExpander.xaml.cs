using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// A temporal pane's activity band in three states (see the XAML header). Every state is
	/// <see cref="TemporalActivityViewModel"/>'s (and its radar's / feeds'); this only draws it and forwards the tab.
	/// </summary>
	public sealed partial class TemporalPaneActivityExpander : UserControl
	{
		// Tone / state literals (see the XAML header's Important:): radar = the gate's built-bar blue; done / failed = the old
		// site-check toast's green / red; waiting / housekeeping = a neutral that reads on both themes.
		private static readonly SolidColorBrush RadarBrush = new(ColorHelper.FromArgb(0xFF, 0x5B, 0x8D, 0xEF));
		private static readonly SolidColorBrush NeutralBrush = new(ColorHelper.FromArgb(0xFF, 0x8A, 0x8F, 0x98));
		private static readonly SolidColorBrush DoneBrush = new(ColorHelper.FromArgb(0xFF, 0x3F, 0xB9, 0x50));
		private static readonly SolidColorBrush FailedBrush = new(ColorHelper.FromArgb(0xFF, 0xF8, 0x51, 0x49));

		private const double IdleOpacity = 0.45;

		private BarActivityViewModel? _radar;

		public TemporalPaneActivityExpander()
		{
			InitializeComponent();
			// Attach on Loaded too: the visual states only apply once the control is in the tree, and a pane that is
			// unloaded and loaded again keeps the same Activity (no property change to re-attach it).
			Loaded += (_, _) => AttachRadar();
			Unloaded += (_, _) => DetachRadar();
		}

		/// <summary>This window's activity (MapViewModel.ActivityFor(mode)).</summary>
		public TemporalActivityViewModel? Activity
		{
			get => (TemporalActivityViewModel?)GetValue(ActivityProperty);
			set => SetValue(ActivityProperty, value);
		}

		public static readonly DependencyProperty ActivityProperty =
			DependencyProperty.Register(nameof(Activity), typeof(TemporalActivityViewModel), typeof(TemporalPaneActivityExpander),
				new PropertyMetadata(null, (d, e) => ((TemporalPaneActivityExpander)d).AttachRadar()));

		private void OnTabClicked(object sender, RoutedEventArgs e) => Activity?.Advance();

		private void OnPickPreviousClick(object sender, RoutedEventArgs e) => Activity?.PickPrevious();

		private void OnPickNextClick(object sender, RoutedEventArgs e) => Activity?.PickNext();

		// -- x:Bind helpers --

		public Visibility Shown(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

		public Visibility ShownWhen(bool a, bool b) => a && b ? Visibility.Visible : Visibility.Collapsed;

		// Hidden's summary line only where there's no radar line to be the one line (ForeCast, PastCast).
		public Visibility SummaryShown(bool hidden, bool has, bool radar) => hidden && has && !radar ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>This expander is the RIGHT-edge pane's (ForeCast): its Hidden one-line summary sits RIGHT-aligned, clear of
		/// the time strip's scan line that ends at the pane's left edge (the user's call, 2026-11-20). Set once by the pane.</summary>
		public bool IsRightPane
		{
			get => (bool)GetValue(IsRightPaneProperty);
			set => SetValue(IsRightPaneProperty, value);
		}

		public static readonly DependencyProperty IsRightPaneProperty =
			DependencyProperty.Register(nameof(IsRightPane), typeof(bool), typeof(TemporalPaneActivityExpander), new PropertyMetadata(false));

		public HorizontalAlignment SummaryAlignment(bool right) => right ? HorizontalAlignment.Right : HorizontalAlignment.Left;

		public bool Not(bool value) => !value;

		public string TabHint(bool opensMore, bool past) => !opensMore ? "Show less" : past ? "Show what this event downloaded" : "Show every feed's times";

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
