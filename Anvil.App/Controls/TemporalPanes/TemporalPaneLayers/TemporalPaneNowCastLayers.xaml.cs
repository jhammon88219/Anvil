using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>NowCast's layer list (see the XAML header).</summary>
	public sealed partial class TemporalPaneNowCastLayers : UserControl
	{
		private readonly TemporalPaneLayersLink _link;

		public TemporalPaneNowCastLayers()
		{
			InitializeComponent();
			_link = new TemporalPaneLayersLink(DragMoveLayerExpanderHost, TemporalMode.Now, "now");
			Loaded += (_, _) => _link.Attach(ViewModel);
			Unloaded += (_, _) => _link.Detach();
		}

		/// <summary>The rows. The MINIMIZED pane's keys are its layers (TemporalPane).</summary>
		internal DragMoveLayerExpanders.DragMoveLayerExpanderHost LayerHost => DragMoveLayerExpanderHost;

		/// <summary>The coordinator view model; set by the template (Controls/DockItemTemplates.xaml).</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		// The template's Binding may set this after x:Bind has run once with nothing, and the one-time binds never look again.
		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneNowCastLayers),
				new PropertyMetadata(null, (d, e) => { if (e.NewValue is not null) ((TemporalPaneNowCastLayers)d).Bindings.Update(); }));

		// A ghost row shows only while its box is on and its mode runs (MapViewModel.AreForeCastGhostsShown).
		public Visibility GhostVisibility(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		// Header select-all boxes. IsChecked is bound ONE-WAY: the CheckBox has already flipped itself by the
		// time Click fires, and the VM's answer (raised through AllShown / ShowRadarLayer) overwrites it.
		private void OnRadarHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel.Radar.ShowRadarLayer = !ViewModel.Radar.ShowRadarLayer;

		private void OnWarningsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Warnings.ToggleAll();

		private void OnWatchesHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Watches.ToggleAll();

		private void OnStormReportsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.StormReports.ToggleAll();

		private void OnStormCellsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.StormCells.ToggleAll();

		private void OnDiscussionsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Discussions.ToggleAll();

		private void OnTropicalHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Tropical.ToggleAll();
	}
}
