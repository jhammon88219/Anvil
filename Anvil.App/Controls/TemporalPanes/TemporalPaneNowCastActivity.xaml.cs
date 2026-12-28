using System;
using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock;
using DragDock.WinUI;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// NowCast's Activity section (see the XAML header). Everything it says is <see cref="TemporalActivityViewModel"/>'s (and its radar's
	/// and feeds'); this draws it, as much as its size takes.
	/// </summary>
	public sealed partial class TemporalPaneNowCastActivity : UserControl
	{
		// Tone literals (see the XAML header's Important:): radar = the gate's built-bar blue; done / failed = the old site-check
		// toast's green / red; waiting / housekeeping = a neutral that reads on both themes.
		private static readonly SolidColorBrush RadarBrush = new(ColorHelper.FromArgb(0xFF, 0x5B, 0x8D, 0xEF));
		private static readonly SolidColorBrush NeutralBrush = new(ColorHelper.FromArgb(0xFF, 0x8A, 0x8F, 0x98));
		private static readonly SolidColorBrush DoneBrush = new(ColorHelper.FromArgb(0xFF, 0x3F, 0xB9, 0x50));
		private static readonly SolidColorBrush FailedBrush = new(ColorHelper.FromArgb(0xFF, 0xF8, 0x51, 0x49));

		// Dimmer than the other lines, but it can be the only one there is.
		private const double IdleOpacity = 0.63;

		private TemporalActivityViewModel? _activity;
		private BarActivityViewModel? _radar;
		private DockSlot? _slot;

		public TemporalPaneNowCastActivity()
		{
			InitializeComponent();
			// In code because XAML's own size trigger looks at the whole window, and this follows its section.
			SizeChanged += (_, _) => ShowShape();
			// Follow on Loaded too: the visual states only apply once the control is in the tree, and one that is unloaded and
			// loaded again keeps the same Activity (no property change to follow it again).
			Loaded += (_, _) =>
			{
				FollowSlot(DockSlot.Of(this));
				FollowActivity(Activity);
			};
			Unloaded += (_, _) =>
			{
				FollowSlot(null);
				FollowActivity(null);
			};
		}

		/// <summary>NowCast's activity (MapViewModel.NowCastActivity).</summary>
		public TemporalActivityViewModel? Activity
		{
			get => (TemporalActivityViewModel?)GetValue(ActivityProperty);
			set => SetValue(ActivityProperty, value);
		}

		public static readonly DependencyProperty ActivityProperty =
			DependencyProperty.Register(nameof(Activity), typeof(TemporalActivityViewModel), typeof(TemporalPaneNowCastActivity),
				new PropertyMetadata(null, (d, e) => ((TemporalPaneNowCastActivity)d).FollowActivity(e.NewValue as TemporalActivityViewModel)));

		private void OnPickPreviousClick(object sender, RoutedEventArgs e) => Activity?.PickPrevious();

		private void OnPickNextClick(object sender, RoutedEventArgs e) => Activity?.PickNext();

		// -- What shows: by its size, and by whether the section has a title row or a grip --

		private void FollowSlot(DockSlot? slot)
		{
			if (_slot is not null) _slot.ShapeChanged -= OnShapeChanged;
			_slot = slot;
			if (_slot is not null) _slot.ShapeChanged += OnShapeChanged;
			ShowShape();
		}

		private void OnShapeChanged(object? sender, EventArgs e) => ShowShape();

		private void ShowShape()
		{
			if (ActualWidth <= 0 || ActualHeight <= 0) return;
			VisualStateManager.GoToState(this, NowCastActivityShapes.For(ActualWidth, ActualHeight, _slot?.Shape == DockShape.Strip).ToString(), false);
			VisualStateManager.GoToState(this, NowCastActivityShapes.HasArrows(ActualWidth) ? "ArrowsShown" : "ArrowsHidden", false);
		}

		// -- x:Bind helpers --

		// Only the RADAR's line dims, and only at rest: a picked feed's is full strength (a failed one must read red, not a faded red).
		public double LineOpacity(bool active, bool radarPicked) => active || !radarPicked ? 1 : IdleOpacity;

		// A busy bar keeps its room and only shows while the radar is busy.
		public double BusyOpacity(bool busy, bool has) => busy && has ? 1 : 0;

		public Visibility HasText(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		public GridLength Filled(double fraction) => new(Math.Clamp(fraction, 0, 1), GridUnitType.Star);

		public GridLength Rest(double fraction) => new(1 - Math.Clamp(fraction, 0, 1), GridUnitType.Star);

		public Brush ToneBrush(BarActivityTone tone) => tone switch
		{
			BarActivityTone.Housekeeping or BarActivityTone.Idle => NeutralBrush,
			BarActivityTone.Done => DoneBrush,
			BarActivityTone.Failed => FailedBrush,
			_ => RadarBrush,
		};

		// -- The tone edge follows the radar's tone; the red states follow the activity --

		private void FollowActivity(TemporalActivityViewModel? activity)
		{
			if (_activity is not null) _activity.PropertyChanged -= OnActivityPropertyChanged;
			if (_radar is not null) _radar.PropertyChanged -= OnRadarPropertyChanged;
			_activity = activity;
			_radar = activity?.Radar;
			if (_activity is not null) _activity.PropertyChanged += OnActivityPropertyChanged;
			if (_radar is not null) _radar.PropertyChanged += OnRadarPropertyChanged;
			ApplyTone();
			ApplyFailedStates();
		}

		private void OnActivityPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(TemporalActivityViewModel.PickedFailed) or nameof(TemporalActivityViewModel.LiveFailed)
				or nameof(TemporalActivityViewModel.SummaryHasFailure)) ApplyFailedStates();
		}

		private void ApplyFailedStates()
		{
			VisualStateManager.GoToState(this, _activity?.PickedFailed == true ? "PickedFailed" : "PickedNormal", false);
			VisualStateManager.GoToState(this, _activity?.SummaryHasFailure == true ? "FeedsFailed" : "FeedsNormal", false);
			VisualStateManager.GoToState(this, _activity?.LiveFailed == true ? "LiveFailed" : "LiveNormal", false);
		}

		private void OnRadarPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(BarActivityViewModel.Tone) or nameof(BarActivityViewModel.IsShown)) ApplyTone();
		}

		// THE TONE EDGE: a loud tone (radar work / done / failed) while active colours the top line; otherwise it fades out keeping its
		// last brush, so a flash fades in its own colour.
		private void ApplyTone()
		{
			var loud = _radar is { IsShown: true } r && r.Tone is not (BarActivityTone.Idle or BarActivityTone.Housekeeping);
			if (loud) TemporalPaneNowCastActivityToneEdge.Background = ToneBrush(_radar!.Tone);
			TemporalPaneNowCastActivityToneEdge.Opacity = loud ? 1 : 0;
		}
	}
}
