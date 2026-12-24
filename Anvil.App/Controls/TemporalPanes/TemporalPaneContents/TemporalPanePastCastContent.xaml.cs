using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Controls.Primitives;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes.TemporalPaneContents
{
	/// <summary>
	/// The PastCast window's Content (see the XAML header) - the casting card
	/// (TemporalPanePastCastCastingCard) and Selected Details, then the Layers. Bound to the coordinator
	/// <see cref="MapViewModel"/>.
	/// </summary>
	public sealed partial class TemporalPanePastCastContent : UserControl
	{
		public TemporalPanePastCastContent()
		{
			InitializeComponent();
			SizeChanged += (_, _) => FitSelectedDetails();
			// The layers floated, hid or docked: Selected Details may take their room, or must give it back.
			TemporalPanePastCastLayersBand.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => FitSelectedDetails());
		}

		// Selected Details grows only until a few layer rows are left (as in TemporalPaneNowCastContent).
		private void OnFixedBlockSizeChanged(object sender, SizeChangedEventArgs e) => FitSelectedDetails();

		private void FitSelectedDetails()
		{
			var layersHere = TemporalPanePastCastLayersBand.Visibility == Visibility.Visible;
			TemporalPaneSelectedDetails.FitTo(ActualHeight,
				TemporalPanePastCastFixedBlock.ActualHeight + (layersHere ? TemporalPaneLayersHeading.TakenHeight : 0),
				layersHere ? TemporalPaneSelectedDetails.LayerRoom : 0);
		}

		/// <summary>The docked layer list, null while it floats or is hidden - the MINIMIZED pane's keys are its layers (TemporalPane).</summary>
		internal DragMoveLayerExpanders.DragMoveLayerExpanderHost? LayerHost =>
			(TemporalPanePastCastLayersSlot.ContentTemplateRoot as TemporalPaneLayers.TemporalPanePastCastLayers)?.LayerHost;

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPanePastCastContent), new PropertyMetadata(null));

		// The Casting title's mode words: Timeframe opens with Show on the OTHER mode; nothing changes until Load there.
		private void OnCastingModeClick(object? sender, EventArgs e)
		{
			if (ViewModel is not { } map) return;
			_ = TemporalPanePastCastCastingCard.OpenTimeframeAsync(showReportsOnly: !map.PastCast.IsReportsOnly);
		}
	}
}
