using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Anvil.Diagnostics;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The name row every temporal pane opens with (see TemporalPaneHeader.xaml): the status block, the title, and
	/// the subline at the right end of the title's line. The same control in all three panes; only the contents differ.
	/// </summary>
	[ContentProperty(Name = nameof(Readout))]
	public sealed partial class TemporalPaneHeader : UserControl
	{
		public TemporalPaneHeader()
		{
			InitializeComponent();
		}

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

		/// <summary>The words at the right end of the title's line (a date or day).</summary>
		public string Subtitle
		{
			get => (string)GetValue(SubtitleProperty);
			set => SetValue(SubtitleProperty, value);
		}
		public static readonly DependencyProperty SubtitleProperty =
			DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(TemporalPaneHeader), new PropertyMetadata(""));

		/// <summary>The subline as a control instead of words (PastCast's mode chip). Shown in the same place.</summary>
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

		// The band's words are upper case (XAML has no text-transform).
		public string BandText(string? text) => text?.ToUpper(System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
	}
}
