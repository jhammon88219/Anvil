using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes.TemporalPaneHeaderReadouts
{
	/// <summary>The PastCast header's Readout: the mode chip only (see the XAML header).</summary>
	public sealed partial class TemporalPaneHeaderPastCastReadout : UserControl
	{
		public TemporalPaneHeaderPastCastReadout()
		{
			InitializeComponent();
		}

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The mode chip was clicked. The host opens Timeframe with Show on the other mode.</summary>
		public event EventHandler? ModeChipClick;

		private void OnModeChipClick(object sender, RoutedEventArgs e) => ModeChipClick?.Invoke(this, EventArgs.Empty);

		/// <summary>The radar subsystem; bound from the host.</summary>
		public RadarViewModel ViewModel
		{
			get => (RadarViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(RadarViewModel), typeof(TemporalPaneHeaderPastCastReadout), new PropertyMetadata(null));

		/// <summary>What PastCast has loaded (a Reports only range shows here); bound from the host.</summary>
		public PastCastSpan Span
		{
			get => (PastCastSpan)GetValue(SpanProperty);
			set => SetValue(SpanProperty, value);
		}

		public static readonly DependencyProperty SpanProperty =
			DependencyProperty.Register(nameof(Span), typeof(PastCastSpan), typeof(TemporalPaneHeaderPastCastReadout), new PropertyMetadata(null));
	}
}
