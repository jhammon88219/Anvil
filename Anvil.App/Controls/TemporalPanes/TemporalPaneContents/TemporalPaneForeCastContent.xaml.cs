using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneContents
{
	/// <summary>The ForeCast pane's body (see the XAML header): its Layers section.</summary>
	public sealed partial class TemporalPaneForeCastContent : UserControl
	{
		public TemporalPaneForeCastContent() => InitializeComponent();

		/// <summary>The docked layer list, null while it floats or is hidden - the MINIMIZED pane's keys are its layers
		/// (TemporalPane; ghosts excluded).</summary>
		internal DragMoveLayerExpanders.DragMoveLayerExpanderHost? LayerHost =>
			(TemporalPaneForeCastLayersSlot.ContentTemplateRoot as TemporalPaneLayers.TemporalPaneForeCastLayers)?.LayerHost;

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneForeCastContent), new PropertyMetadata(null));
	}
}
