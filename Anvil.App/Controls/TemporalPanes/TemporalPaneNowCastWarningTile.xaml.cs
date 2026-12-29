using System;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Anvil.Models;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// One warning tile under the NowCast header (see the XAML header): a band with the label and < >, the count,
	/// the state lines and the tag line. One control, nine uses (TemporalPaneNowCastWarningCards).
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningTile : UserControl
	{
		public TemporalPaneNowCastWarningTile()
		{
			InitializeComponent();
		}

		/// <summary>The hazard's stepper: < > walk its warnings, its state lines fill the tile. Bound from the host.</summary>
		public WarningStepper ViewModel
		{
			get => (WarningStepper)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}
		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(WarningStepper), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(null));

		/// <summary>Every warning of this hazard in effect nationwide - never the ticked rows (user's call).</summary>
		public int Count
		{
			get => (int)GetValue(CountProperty);
			set => SetValue(CountProperty, value);
		}
		public static readonly DependencyProperty CountProperty =
			DependencyProperty.Register(nameof(Count), typeof(int), typeof(TemporalPaneNowCastWarningTile),
				new PropertyMetadata(0, (d, _) => ((TemporalPaneNowCastWarningTile)d).CountChanged?.Invoke(d, EventArgs.Empty)));

		/// <summary>The tag line (WarningThreatCounts, this hazard's split).</summary>
		public string Threats
		{
			get => (string)GetValue(ThreatsProperty);
			set => SetValue(ThreatsProperty, value);
		}
		public static readonly DependencyProperty ThreatsProperty =
			DependencyProperty.Register(nameof(Threats), typeof(string), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(""));

		/// <summary>The name on the band: "Tornado" / "Severe" / "Flash flood".</summary>
		public string Label
		{
			get => (string)GetValue(LabelProperty);
			set => SetValue(LabelProperty, value);
		}
		public static readonly DependencyProperty LabelProperty =
			DependencyProperty.Register(nameof(Label), typeof(string), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(""));

		/// <summary>The hazard in words, lower case, for the tooltips: "tornado" / "severe thunderstorm" / "flash flood".</summary>
		public string Hazard
		{
			get => (string)GetValue(HazardProperty);
			set => SetValue(HazardProperty, value);
		}
		public static readonly DependencyProperty HazardProperty =
			DependencyProperty.Register(nameof(Hazard), typeof(string), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(""));

		/// <summary>The band's DEEP colour - a data literal, never themed.</summary>
		public Brush? BandFill
		{
			get => (Brush?)GetValue(BandFillProperty);
			set => SetValue(BandFillProperty, value);
		}
		public static readonly DependencyProperty BandFillProperty =
			DependencyProperty.Register(nameof(BandFill), typeof(Brush), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(null));

		/// <summary>The BRIGHT colour of the label and the < > - a data literal, never themed.</summary>
		public Brush? Ink
		{
			get => (Brush?)GetValue(InkProperty);
			set => SetValue(InkProperty, value);
		}
		public static readonly DependencyProperty InkProperty =
			DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(null));

		// -- x:Bind functions --

		/// <summary>A tile with nothing in effect is DIMMED, never hidden - the three keep their places.</summary>
		public double TileOpacity(int count) => count == 0 ? 0.4 : 1.0;

		/// <summary>An arrow's glyph wears Ink, which the button's disabled grey can't reach - so a disabled arrow dims itself.</summary>
		public double ArrowOpacity(bool enabled) => enabled ? 1.0 : 0.35;

		/// <summary>The pager's "x/x": full white on a warning, secondary strength (0.62 of white) otherwise.</summary>
		public double PagerOpacity(bool onWarning) => onWarning ? 1.0 : 0.62;

		// The tag line (off for now) hides while the arrows have you somewhere.
		public Visibility Shown(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
		public Visibility Hidden(bool on) => on ? Visibility.Collapsed : Visibility.Visible;

		// The rule above the state lines: only when there are warnings (a zero tile keeps its old shape).
		public Visibility NonZero(int count) => count > 0 ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The tile's own tooltip, when its count is not "warnings in effect" (the tropical tiles count zones).</summary>
		public string CountTip
		{
			get => (string)GetValue(CountTipProperty);
			set => SetValue(CountTipProperty, value);
		}
		public static readonly DependencyProperty CountTipProperty =
			DependencyProperty.Register(nameof(CountTip), typeof(string), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(""));

		public string TileTip(string hazard, string countTip) => countTip.Length > 0 ? countTip :
			$"{Capitalized(hazard)} warnings in effect nationwide — all of them, whatever the Warnings rows below show";
		public string BackTip(string hazard) => $"Back to the last {hazard} warning you visited";
		public string ForwardTip(string hazard) => $"Fly to the next {hazard} warning (worst first)";

		private static string Capitalized(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

		// -- The stepper --

		private void OnBackClick(object sender, RoutedEventArgs e) => ViewModel?.Back();

		private void OnForwardClick(object sender, RoutedEventArgs e) => ViewModel?.Forward();

		private void OnCountTapped(object sender, TappedRoutedEventArgs e) => ViewModel?.Reset();

		// -- THE CARD'S FIXED PARTS -- (Core's, which adds them up: WarningCardsLayout.CardHeight)

		/// <summary>The band.</summary>
		public static double BandHeight => WarningCardsLayout.CardBand;

		/// <summary>The count's line (34 px SemiLight).</summary>
		public static double CountHeight => WarningCardsLayout.CardCount;

		/// <summary>One state line (TemporalPaneNowCastWarningTileStateLinesPanel stacks them at this).</summary>
		public static double LineHeight => WarningCardsLayout.CardLine;

		// -- Its form, set by the section --

		/// <summary>Which of the three forms it takes. Only that one is built.</summary>
		public WarningCardsShape Shape
		{
			get => (WarningCardsShape)GetValue(ShapeProperty);
			set => SetValue(ShapeProperty, value);
		}
		public static readonly DependencyProperty ShapeProperty =
			DependencyProperty.Register(nameof(Shape), typeof(WarningCardsShape), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(WarningCardsShape.None));

		/// <summary>There is room for it. Off, it has no size, and the keyboard passes it by.</summary>
		public bool IsOnScreen
		{
			get => (bool)GetValue(IsOnScreenProperty);
			set => SetValue(IsOnScreenProperty, value);
		}
		public static readonly DependencyProperty IsOnScreenProperty =
			DependencyProperty.Register(nameof(IsOnScreen), typeof(bool), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(true));

		/// <summary>A line in a column right of another.</summary>
		public bool IsDivided
		{
			get => (bool)GetValue(IsDividedProperty);
			set => SetValue(IsDividedProperty, value);
		}
		public static readonly DependencyProperty IsDividedProperty =
			DependencyProperty.Register(nameof(IsDivided), typeof(bool), typeof(TemporalPaneNowCastWarningTile), new PropertyMetadata(false));

		/// <summary><see cref="Count"/> changed: what fits and what goes first can change with it.</summary>
		public event EventHandler? CountChanged;

		public bool IsCounts(WarningCardsShape shape) => shape == WarningCardsShape.Counts;
		public bool IsLines(WarningCardsShape shape) => shape == WarningCardsShape.Lines;
		public bool IsCards(WarningCardsShape shape) => shape == WarningCardsShape.Cards;

		public Color ColorOf(Brush? brush) => (brush as SolidColorBrush)?.Color ?? Colors.Transparent;
		public double HereOpacity(bool here) => here ? 1 : 0;
		public string CountName(string label, int count) => $"{label} {count}";

		// The tropical types (they have a CountTip) and a type with none in effect have nothing to fly to.
		public string CountBodyTip(string hazard, string countTip, int count) =>
			countTip.Length > 0 || count == 0 ? TileTip(hazard, countTip) : ForwardTip(hazard);

		// -- Drag to a new place: the grip reports, the panel decides (the layer list's split) --

		private TemporalPaneNowCastWarningTilePanel? Host => Parent as TemporalPaneNowCastWarningTilePanel;

		private void OnGripPressed(object sender, PointerRoutedEventArgs e) => Host?.CardPressed(this, (UIElement)sender, e);

		private void OnGripMoved(object sender, PointerRoutedEventArgs e) => Host?.CardMoved(this, e);

		private void OnGripReleased(object sender, PointerRoutedEventArgs e) => Host?.CardReleased(this, (UIElement)sender, e);

		private void OnGripCaptureLost(object sender, PointerRoutedEventArgs e) => Host?.CardCaptureLost(this);

		/// <summary>The lifted look on or off. Also takes the tile's tooltip away while it is lifted: a tooltip opening
		/// resets the cursor to the arrow (docs/bugs.md U15), the pane edge's fix.</summary>
		internal void SetLifted(bool lifted)
		{
			VisualStateManager.GoToState(this, lifted ? "WarningTileLifted" : "WarningTileResting", false);
			if (WarningTileBody is null) { return; } // the section got too low for cards mid-drag
			if (lifted)
			{
				WarningTileToolTip.IsOpen = false;
				ToolTipService.SetToolTip(WarningTileBody, null);
			}
			else
			{
				ToolTipService.SetToolTip(WarningTileBody, WarningTileToolTip);
			}
		}
	}
}
