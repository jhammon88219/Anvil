using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Anvil.Diagnostics;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The name row every temporal pane opens with (see TemporalPaneHeader.xaml): the status block, the title, and
	/// the band (the block's foot carried on under the title) with the subline and the minimize chevron. The same
	/// control in all three windows; only the contents differ.
	/// </summary>
	[ContentProperty(Name = nameof(Readout))]
	public sealed partial class TemporalPaneHeader : UserControl
	{
		public TemporalPaneHeader()
		{
			InitializeComponent();
		}

		// Pane-build hunt (PartMeasureProbe): this control's first layout, logged.
		private bool _measured;
		protected override global::Windows.Foundation.Size MeasureOverride(global::Windows.Foundation.Size availableSize) =>
			PartMeasureProbe.First(ref _measured, "Header " + Title, () => base.MeasureOverride(availableSize));

		/// <summary>The status block's colour - DATA (a literal), never a theme brush.</summary>
		public Brush? StatusFill
		{
			get => (Brush?)GetValue(StatusFillProperty);
			set => SetValue(StatusFillProperty, value);
		}
		public static readonly DependencyProperty StatusFillProperty =
			DependencyProperty.Register(nameof(StatusFill), typeof(Brush), typeof(TemporalPaneHeader), new PropertyMetadata(null));

		/// <summary>What the status colour means, in words.</summary>
		public string? StatusToolTip
		{
			get => (string?)GetValue(StatusToolTipProperty);
			set => SetValue(StatusToolTipProperty, value);
		}
		public static readonly DependencyProperty StatusToolTipProperty =
			DependencyProperty.Register(nameof(StatusToolTip), typeof(string), typeof(TemporalPaneHeader), new PropertyMetadata(null));

		/// <summary>The window's name: "NowCast" / "PastCast" / "ForeCast".</summary>
		public string Title
		{
			get => (string)GetValue(TitleProperty);
			set => SetValue(TitleProperty, value);
		}
		public static readonly DependencyProperty TitleProperty =
			DependencyProperty.Register(nameof(Title), typeof(string), typeof(TemporalPaneHeader), new PropertyMetadata(""));

		/// <summary>The line under the title (a date or day).</summary>
		public string Subtitle
		{
			get => (string)GetValue(SubtitleProperty);
			set => SetValue(SubtitleProperty, value);
		}
		public static readonly DependencyProperty SubtitleProperty =
			DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(TemporalPaneHeader), new PropertyMetadata(""));

		/// <summary>The subline as a control instead of words (PastCast's mode chip). Shown under the title.</summary>
		public object? SubtitleContent
		{
			get => GetValue(SubtitleContentProperty);
			set => SetValue(SubtitleContentProperty, value);
		}
		public static readonly DependencyProperty SubtitleContentProperty =
			DependencyProperty.Register(nameof(SubtitleContent), typeof(object), typeof(TemporalPaneHeader), new PropertyMetadata(null));

		// The subline and the right slot hide when empty, so they take no room (PastCast has no Readout).
		public Visibility ShownWhenText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
		public Visibility ShownWhenSet(object? content) => content is null ? Visibility.Collapsed : Visibility.Visible;

		/// <summary>The right slot: the mode's TemporalPaneHeader...Readout control. Hidden, hairline and all, when unset.</summary>
		public object? Readout
		{
			get => GetValue(ReadoutProperty);
			set => SetValue(ReadoutProperty, value);
		}
		public static readonly DependencyProperty ReadoutProperty =
			DependencyProperty.Register(nameof(Readout), typeof(object), typeof(TemporalPaneHeader), new PropertyMetadata(null));

		/// <summary>This header's pane sits on the window's RIGHT (ForeCast): the minimize button goes first and points >.</summary>
		public bool IsRightPane
		{
			get => (bool)GetValue(IsRightPaneProperty);
			set => SetValue(IsRightPaneProperty, value);
		}
		public static readonly DependencyProperty IsRightPaneProperty =
			DependencyProperty.Register(nameof(IsRightPane), typeof(bool), typeof(TemporalPaneHeader), new PropertyMetadata(false));

		/// <summary>The minimize button was clicked (TemporalPane minimizes its pane).</summary>
		public event RoutedEventHandler? MinimizeClick;

		private void OnMinimizeClick(object sender, RoutedEventArgs e) => MinimizeClick?.Invoke(this, e);

		// The minimize button stands on the MAP side and points the way the pane will MOVE (the bar tabs' rule):
		// the band's end for the left panes, the block's foot for ForeCast. Both are declared; one shows.
		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
		public Visibility HiddenWhen(bool on) => on ? Visibility.Collapsed : Visibility.Visible;

		// The band's words are upper case (XAML has no text-transform).
		public string BandText(string? text) => text?.ToUpper(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;

		/// <summary>The band's height (the XAML's second row); the title row takes the rest of the 64.</summary>
		private const double BandHeight = 24;

		/// <summary>Where the minimize chevron's middle sits, from this control's top (the band's middle).
		/// TemporalPane lines the minimized key column's expand button up with it.</summary>
		internal double MinimizeCenterY => ActualHeight - BandHeight / 2;
	}
}
