using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The small tag at the top of one map pane: its name, product and tilt, to read only (see the XAML header).
	/// </summary>
	public sealed partial class PaneNameTag : UserControl
	{
		public PaneNameTag()
		{
			InitializeComponent();
		}

		/// <summary>What the pane is called and draws.</summary>
		public RadarPaneLabelViewModel Label
		{
			get => (RadarPaneLabelViewModel)GetValue(LabelProperty);
			set => SetValue(LabelProperty, value);
		}

		public static readonly DependencyProperty LabelProperty =
			DependencyProperty.Register(nameof(Label), typeof(RadarPaneLabelViewModel), typeof(PaneNameTag), new PropertyMetadata(null));

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public double LiveOpacity(bool live) => live ? 1.0 : 0.45;
	}
}
