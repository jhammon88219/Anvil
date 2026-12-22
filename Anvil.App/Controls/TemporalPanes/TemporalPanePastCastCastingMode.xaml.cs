using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>What PastCast is replaying, on the Casting title row (see the XAML header).</summary>
	public sealed partial class TemporalPanePastCastCastingMode : UserControl
	{
		public TemporalPanePastCastCastingMode()
		{
			InitializeComponent();
		}

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The words were clicked. The host opens Timeframe with Show on the other mode.</summary>
		public event EventHandler? ModeClick;

		private void OnModeClick(object sender, RoutedEventArgs e) => ModeClick?.Invoke(this, EventArgs.Empty);

		/// <summary>The radar subsystem; bound from the host.</summary>
		public RadarViewModel ViewModel
		{
			get => (RadarViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(RadarViewModel), typeof(TemporalPanePastCastCastingMode), new PropertyMetadata(null));

		/// <summary>What PastCast has loaded (a Reports only range shows here); bound from the host.</summary>
		public PastCastSpan Span
		{
			get => (PastCastSpan)GetValue(SpanProperty);
			set => SetValue(SpanProperty, value);
		}

		public static readonly DependencyProperty SpanProperty =
			DependencyProperty.Register(nameof(Span), typeof(PastCastSpan), typeof(TemporalPanePastCastCastingMode), new PropertyMetadata(null));
	}
}
