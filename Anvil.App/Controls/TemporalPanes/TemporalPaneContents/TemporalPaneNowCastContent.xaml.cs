using System;
using System.Globalization;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Anvil.Controls.Primitives;
using Anvil.ViewModels;
using Anvil.Diagnostics;
using DragDock;

namespace Anvil.Controls.TemporalPanes.TemporalPaneContents
{
	/// <summary>
	/// The NowCast pane's body (see the XAML header): the warning cards, Selected Details and the Layers. Bound to the
	/// coordinator <see cref="MapViewModel"/>. The code is the handle between the first two and the room they may take.
	/// </summary>
	public sealed partial class TemporalPaneNowCastContent : UserControl
	{
		public TemporalPaneNowCastContent()
		{
			InitializeComponent();
			SizeChanged += (_, _) => FitSelectedDetails();
			// The layers floated, hid or docked: the sections above may take their room, or must give it back.
			TemporalPaneNowCastLayersBand.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => FitSelectedDetails());
		}

		// Selected Details grows only until a few layer rows are left; the pane's height and the cards' both move that limit.
		private void OnFixedBlockSizeChanged(object sender, SizeChangedEventArgs e) => FitSelectedDetails();

		private void FitSelectedDetails() =>
			TemporalPaneSelectedDetails.FitTo(ActualHeight, FixedHeight, LayersLeast);

		private bool AreLayersHere => TemporalPaneNowCastLayersBand.Visibility == Visibility.Visible;

		// What doesn't scroll: the sections above the layers, and the layers' own title row.
		private double FixedHeight =>
			TemporalPaneNowCastFixedBlock.ActualHeight + (AreLayersHere ? TemporalPaneLayersHeading.TakenHeight : 0);

		private double LayersLeast => AreLayersHere ? TemporalPaneSelectedDetails.LayerRoom : 0;

		// -- THE HANDLE BETWEEN THE CARDS AND SELECTED DETAILS (DockSplit has the rule). Every step is worked out from the heights
		// the drag began with, so nothing adds up along the way and dragging back undoes it exactly. --

		private double _cardsAtDragStart;
		private double _detailsAtDragStart;
		private double _cardsMost;

		// The docked copy of the cards; DockSlot builds it from its template and drops it when they float.
		private TemporalPaneNowCastWarningCards? WarningCards =>
			TemporalPaneNowCastWarningCardsSlot.ContentTemplateRoot as TemporalPaneNowCastWarningCards;

		private void OnWarningCardsSplitterDragStarted(object? sender, EventArgs e)
		{
			if (WarningCards is not { } cards) { return; }
			cards.BeginResize();
			TemporalPaneSelectedDetails.BeginResize();
			_cardsAtDragStart = cards.ShownHeight;
			_detailsAtDragStart = TemporalPaneSelectedDetails.ShownHeight;
			_cardsMost = Math.Min(cards.MostHeight, DockSplit.Most(
				_cardsAtDragStart,
				_detailsAtDragStart, TemporalPaneSelectedDetails.LeastHeight,
				ActualHeight - FixedHeight, LayersLeast));
		}

		private void OnWarningCardsSplitterDragDelta(object? sender, double moved)
		{
			if (WarningCards is not { } cards) { return; }
			cards.ResizeTo(DockSplit.Stop(_cardsAtDragStart + moved, TemporalPaneNowCastWarningCards.LeastHeight, _cardsMost));
			// What the cards really took: they go in whole steps, so Selected Details gives that and not what the pointer asked.
			TemporalPaneSelectedDetails.ResizeTo(DockSplit.Yield(
				_detailsAtDragStart, TemporalPaneSelectedDetails.LeastHeight, cards.ShownHeight - _cardsAtDragStart));
		}

		private void OnWarningCardsSplitterDragEnded(object? sender, EventArgs e)
		{
			WarningCards?.EndResize();
			TemporalPaneSelectedDetails.EndResize();
		}

		/// <summary>The docked layer list, null while it floats or is hidden - the MINIMIZED pane's keys are its layers (TemporalPane).</summary>
		internal DragMoveLayerExpanders.DragMoveLayerExpanderHost? LayerHost =>
			(TemporalPaneNowCastLayersSlot.ContentTemplateRoot as TemporalPaneLayers.TemporalPaneNowCastLayers)?.LayerHost;

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneNowCastContent), new PropertyMetadata(null));
	}
}
