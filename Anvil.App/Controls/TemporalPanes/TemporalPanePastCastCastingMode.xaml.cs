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

		// Timeframe opens with Show on the OTHER mode; nothing changes until Load there.
		private async void OnModeClick(object sender, RoutedEventArgs e)
		{
			if (ViewModel is { } map) await TemporalPanePastCastCastingCard.OpenTimeframeAsync(this, map, showReportsOnly: !map.PastCast.IsReportsOnly);
		}

		/// <summary>The coordinator view model; set by the template (Controls/DockItemTemplates.xaml).</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPanePastCastCastingMode), new PropertyMetadata(null));
	}
}
