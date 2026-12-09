using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The body of one pane's notch: that pane's product selector, its colour-ramp legend, and the tilt
	/// (see PaneNotchContent.xaml for the layout and for why tilt is drawn per pane while it is still one
	/// global value).
	///
	/// <para>Two view-model DPs rather than one: <see cref="Pane"/> carries what differs between panes
	/// (product, ramp, inspect read-out) and <see cref="Radar"/> what does not (the tilt, and whether a
	/// loop is loaded at all). When per-pane tilt lands, the Tilt combo moves onto Pane and this control's
	/// shape does not otherwise change.</para>
	///
	/// <para>A third DP, <see cref="Model"/>, swaps the whole row for the model form while a ForeCast model draws
	/// (NowCast is off then).</para>
	/// </summary>
	public sealed partial class PaneNotchContent : UserControl
	{
		public PaneNotchContent()
		{
			InitializeComponent();
		}

		/// <summary>The pane this notch belongs to.</summary>
		public RadarPaneViewModel Pane
		{
			get => (RadarPaneViewModel)GetValue(PaneProperty);
			set => SetValue(PaneProperty, value);
		}

		public static readonly DependencyProperty PaneProperty =
			DependencyProperty.Register(nameof(Pane), typeof(RadarPaneViewModel), typeof(PaneNotchContent),
				new PropertyMetadata(null));

		/// <summary>The shared radar view model (tilt + whether the transport is live).</summary>
		public RadarViewModel Radar
		{
			get => (RadarViewModel)GetValue(RadarProperty);
			set => SetValue(RadarProperty, value);
		}

		public static readonly DependencyProperty RadarProperty =
			DependencyProperty.Register(nameof(Radar), typeof(RadarViewModel), typeof(PaneNotchContent),
				new PropertyMetadata(null));

		/// <summary>The ForeCast Short Range model: while it draws, the notch shows its name + legend instead.</summary>
		public ShortRangeViewModel Model
		{
			get => (ShortRangeViewModel)GetValue(ModelProperty);
			set => SetValue(ModelProperty, value);
		}

		public static readonly DependencyProperty ModelProperty =
			DependencyProperty.Register(nameof(Model), typeof(ShortRangeViewModel), typeof(PaneNotchContent),
				new PropertyMetadata(null));

		// Which form: the model's while THIS pane shows the model (every pane while it draws; pane 1 only while comparing
		// with radar) - ShortRangeViewModel.ModelInPane, the page's own split rule.
		public Visibility RadarFormVisibility(bool drawing, bool comparing, int pane) =>
			ShortRangeViewModel.ModelInPane(drawing, comparing, pane) ? Visibility.Collapsed : Visibility.Visible;

		public Visibility ModelFormVisibility(bool drawing, bool comparing, int pane) =>
			ShortRangeViewModel.ModelInPane(drawing, comparing, pane) ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The model name column's width - FIXED per form, for the same reason as <see cref="RampWidth"/>.</summary>
		public double ModelNameWidth(bool compact) => compact ? 132 : 110;

		/// <summary>Full = model over product; compact = one line ("HRRR Composite"), like the radar form's one line.</summary>
		public Orientation ModelNameOrientation(bool compact) => compact ? Orientation.Horizontal : Orientation.Vertical;

		public double ModelNameSpacing(bool compact) => compact ? 5 : 0;

		/// <summary>
		/// The tighter form: no scale numbers under the ramp and a shorter ramp. Set by the host for the
		/// layouts where a pane is only half the window wide (quad today).
		/// </summary>
		public bool IsCompact
		{
			get => (bool)GetValue(IsCompactProperty);
			set => SetValue(IsCompactProperty, value);
		}

		/// <summary>
		/// The tilt combo's tooltip: normally what the control is, but the AVSET fallback reason when a
		/// picked tilt turned out not to be in the volume. Important: The tooltip is deliberately the surface -
		/// the notch's readouts carry reserved widths, so appending to the LABEL would resize it every
		/// time a fallback fired. Same pattern as the Location key carrying its status in a tooltip.
		/// </summary>
		// Important: INSTANCE, not static: x:Bind resolves a function call against the page instance, and a static
		// member there is a compile error (CS0176).
		public string TiltTooltip(string notice) =>
			string.IsNullOrEmpty(notice)
				? "Elevation angle (tilt). Shared by every pane for now."
				: notice;

		public static readonly DependencyProperty IsCompactProperty =
			DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(PaneNotchContent),
				new PropertyMetadata(false, OnCompactChanged));

		// x:Bind functions do not re-evaluate on their own when a DP they read changes, so nudge the
		// generated bindings. (Both functions below take IsCompact as an argument for the same reason -
		// that is what makes them re-run at all.)
		private static void OnCompactChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
			((PaneNotchContent)d).Bindings?.Update();

		/// <summary>
		/// How wide the legend's ramp is drawn. FIXED per form, deliberately: the notch is content-sized,
		/// so a ramp left to stretch would let its own contents set the island's width and slide it around
		/// under the pane's centre line every time a product changed.
		/// <para>
		/// Important: These two numbers are the ONLY lever on the notch's width - everything else in the row is
		/// content-sized - so widening the notch means widening the ramp. Raised from 190/108 once the
		/// official NWS tables landed: those are 254-band scales where the old ones were 8-19 stops, so
		/// the bar now has real detail to show and the extra width buys resolution rather than padding.
		/// </para>
		/// </summary>
		public double RampWidth(bool compact) => compact ? 126 : 216;

		/// <summary>Compact hides the min/max row, which is also what takes the notch down to one line.</summary>
		public bool ShowScale(bool compact) => !compact;

		/// <summary>
		/// Dim the whole row while the notch is DORMANT - up on screen, but with no loop behind it, so
		/// every control in it is disabled. One opacity for the group rather than each control inventing
		/// its own disabled look, and the same cue the scrubber uses for the same state.
		/// </summary>
		public double DormantOpacity(bool hasLoop) => hasLoop ? 1.0 : 0.45;
	}
}
