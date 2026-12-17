using System;
using Anvil.Converters;
using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The card that opens where a map feature was clicked (see the XAML header). Shows <see cref="Popup"/>; its host
	/// places it so the tip, the card's bottom centre, sits on the feature, and closes it on <see cref="CloseRequested"/>.
	/// </summary>
	public sealed partial class MapPopupCard : UserControl
	{
		// A plain card is 300 wide; one with a band (a warning) carries long text and gets 400.
		private const double PlainWidth = 300;
		private const double BandWidth = 400;

		public MapPopupCard()
		{
			InitializeComponent();
		}

		/// <summary>What the card says; null while it is closed.</summary>
		public MapPopup? Popup
		{
			get => (MapPopup?)GetValue(PopupProperty);
			set => SetValue(PopupProperty, value);
		}

		public static readonly DependencyProperty PopupProperty =
			DependencyProperty.Register(nameof(Popup), typeof(MapPopup), typeof(MapPopupCard), new PropertyMetadata(null));

		/// <summary>The close button was pressed.</summary>
		public event EventHandler? CloseRequested;

		/// <summary>The Map | Pane switch was pressed: the DetailsPlace token the text should move to.</summary>
		public event EventHandler<string>? PlaceRequested;

		/// <summary>The user dragged the card away from its feature: no tip.</summary>
		public bool IsMoved
		{
			get => (bool)GetValue(IsMovedProperty);
			set => SetValue(IsMovedProperty, value);
		}

		public static readonly DependencyProperty IsMovedProperty =
			DependencyProperty.Register(nameof(IsMoved), typeof(bool), typeof(MapPopupCard), new PropertyMetadata(false));

		public double TipOpacity(bool isMoved) => isMoved ? 0 : 1;

		/// <summary>The card's height without its tip's row.</summary>
		public double BoxHeight => Math.Max(0, ActualHeight - MapPopupCardTip.ActualHeight - MapPopupCardTip.Margin.Top);

		// -- The header's drag --

		/// <summary>The header is being dragged: raised once, before the first <see cref="Dragged"/>.</summary>
		public event EventHandler? DragStarted;

		/// <summary>How far the pointer is from where the drag began, in view pixels.</summary>
		public event EventHandler<global::Windows.Foundation.Point>? Dragged;

		/// <summary>The header was double-clicked: back to the feature.</summary>
		public event EventHandler? PutBackRequested;

		// A press that moves less than this is a click, so the two of a double-click do not nudge the card.
		private const double DragSlop = 4;
		private global::Windows.Foundation.Point? _dragFrom;
		private bool _dragging;

		/// <summary>Drops a drag or a resize under way: the card was given something else to say.</summary>
		public void EndDrag()
		{
			EndMove();
			EndResize(close: false);
		}

		private void EndMove()
		{
			_dragFrom = null;
			_dragging = false;
			MapPopupCardGrip.ReleasePointerCaptures();
		}

		// Positions are the window's (no element), not the card's: the card itself moves under the pointer.
		private void OnGripPointerPressed(object sender, PointerRoutedEventArgs e)
		{
			var point = e.GetCurrentPoint(null);
			if (!point.Properties.IsLeftButtonPressed) return;
			e.Handled = true;
			_dragFrom = MapPopupCardGrip.CapturePointer(e.Pointer) ? point.Position : null;
			_dragging = false;
		}

		private void OnGripPointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom is not { } from) return;
			e.Handled = true;
			var at = e.GetCurrentPoint(null).Position;
			var by = new global::Windows.Foundation.Point(at.X - from.X, at.Y - from.Y);
			if (!_dragging)
			{
				if (Math.Abs(by.X) + Math.Abs(by.Y) < DragSlop) return;
				_dragging = true;
				DragStarted?.Invoke(this, EventArgs.Empty);
			}
			Dragged?.Invoke(this, by);
		}

		private void OnGripPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom is null) return;
			e.Handled = true;
			EndMove();
		}

		private void OnGripPointerCaptureLost(object sender, PointerRoutedEventArgs e)
		{
			_dragFrom = null;
			_dragging = false;
		}

		private void OnGripDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
		{
			e.Handled = true;
			EndMove();
			PutBackRequested?.Invoke(this, EventArgs.Empty);
		}

		// -- The height (DetailsHeight has the stops; the pane's section is TemporalPaneSelectedDetails) --

		private double _size = DetailsHeight.Full;
		private double _mostHeight = double.PositiveInfinity;

		/// <summary>How much of the text shows: a <see cref="DetailsHeight"/> size. <see cref="Resized"/> when the user changed it.</summary>
		public double DetailsSize
		{
			get => _size;
			set
			{
				_size = value;
				ApplyHeight();
			}
		}

		/// <summary>The tallest the card may be, without its tip: the open map's height.</summary>
		public double MostHeight
		{
			get => _mostHeight;
			set
			{
				_mostHeight = value;
				ApplyHeight();
			}
		}

		// What the map leaves for the body, beside the header, the grip and the border.
		private double Room => Math.Max(0, _mostHeight - MapPopupCardHeader.ActualHeight - MapPopupCardResizeGrip.Height
			- MapPopupCardBox.BorderThickness.Top - MapPopupCardBox.BorderThickness.Bottom);

		// The body with all of its text, or as much as the map has room for.
		private double FullHeight => Math.Max(MapPopupDetails.FactsHeight, Math.Min(MapPopupDetails.FullHeight, Room));

		private void ApplyHeight()
		{
			var height = DetailsHeight.Shown(_size, MapPopupDetails.FactsHeight, Room);
			if (MapPopupCardBody.MaxHeight != height) MapPopupCardBody.MaxHeight = height;
		}

		private void OnHeaderSizeChanged(object sender, SizeChangedEventArgs e) => ApplyHeight();

		private void OnPartsChanged(object? sender, EventArgs e) => ApplyHeight();

		// -- The resize grip --

		/// <summary>The bottom edge is being dragged: raised once, before the first change.</summary>
		public event EventHandler? ResizeStarted;

		/// <summary>The edge was let go at a new <see cref="DetailsSize"/>.</summary>
		public event EventHandler? Resized;

		private bool _resizing;
		private bool _resized;
		private bool _dropCloses;
		private double _resizeFromY;
		private double _heightAtPress;
		private double _sizeAtPress;

		private void OnResizePointerEntered(object sender, PointerRoutedEventArgs e)
		{
			if (!_resizing) VisualStateManager.GoToState(this, "MapPopupCardResizeHover", false);
		}

		private void OnResizePointerExited(object sender, PointerRoutedEventArgs e)
		{
			if (!_resizing) VisualStateManager.GoToState(this, "MapPopupCardResizeIdle", false);
		}

		// The window's positions, as for the header's drag: near the map's bottom a growing card moves up under the pointer.
		private void OnResizePointerPressed(object sender, PointerRoutedEventArgs e)
		{
			var point = e.GetCurrentPoint(null);
			if (!point.Properties.IsLeftButtonPressed) return;
			e.Handled = true;
			if (!MapPopupCardResizeGrip.CapturePointer(e.Pointer)) return;
			_resizing = true;
			_resized = false;
			_dropCloses = false;
			_resizeFromY = point.Position.Y;
			_heightAtPress = MapPopupCardBody.ActualHeight;
			_sizeAtPress = _size;
			// A tooltip opening resets the cursor to the arrow (docs/bugs.md U15), so one already up closes now.
			MapPopupCardResizeGripToolTip.IsOpen = false;
			ToolTipService.SetToolTip(MapPopupCardResizeGrip, null);
			VisualStateManager.GoToState(this, "MapPopupCardResizeHover", false);
		}

		private void OnResizePointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (!_resizing) return;
			e.Handled = true;
			var dy = e.GetCurrentPoint(null).Position.Y - _resizeFromY;
			if (!_resized)
			{
				// A press that never really moves leaves the card on its feature and the size alone.
				if (Math.Abs(dy) < 2) return;
				_resized = true;
				ResizeStarted?.Invoke(this, EventArgs.Empty);
			}
			(_size, _dropCloses) = DetailsHeight.Drag(_heightAtPress + dy, MapPopupDetails.FactsHeight, FullHeight, _sizeAtPress);
			ApplyHeight();
			VisualStateManager.GoToState(this, _dropCloses ? "MapPopupCardResizeReleaseToClose" : "MapPopupCardResizeHover", false);
		}

		private void OnResizePointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (!_resizing) return;
			e.Handled = true;
			EndResize(_dropCloses);
		}

		// Capture taken away mid-drag (Alt+Tab, a lost pointer): keep the size reached, close nothing.
		private void OnResizePointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndResize(close: false);

		// Every way a resize ends comes through here; the flag is cleared FIRST, so the capture-lost that follows finds none.
		private void EndResize(bool close)
		{
			if (!_resizing) return;
			_resizing = false;
			MapPopupCardResizeGrip.ReleasePointerCaptures();
			VisualStateManager.GoToState(this, "MapPopupCardResizeIdle", false);
			ToolTipService.SetToolTip(MapPopupCardResizeGrip, MapPopupCardResizeGripToolTip);
			if (close)
			{
				// The next card opens at the size from before this drag, not at the header it was pushed up to.
				DetailsSize = _sizeAtPress;
				CloseRequested?.Invoke(this, EventArgs.Empty);
			}
			else if (_resized) Resized?.Invoke(this, EventArgs.Empty);
		}

		private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

		// The action closes the card first (what it opens, such as the Timeframe window, takes over), then runs.
		private void OnActionClick(object? sender, EventArgs e)
		{
			var action = Popup?.Action;
			CloseRequested?.Invoke(this, EventArgs.Empty);
			action?.Invoke();
		}

		// The card is only ever on the map, so "Map" is always lit; pressing it again changes nothing.
		private void OnPlaceMapClick(object sender, RoutedEventArgs e) => MapPopupCardPlaceMapButton.IsChecked = true;

		private void OnPlacePaneClick(object sender, RoutedEventArgs e)
		{
			MapPopupCardPlacePaneButton.IsChecked = false;
			PlaceRequested?.Invoke(this, DetailsPlace.Pane);
		}

		// The chip's colour is DATA (the feature's own colour on the map), so it comes from the popup, not a theme.
		public Brush ChipBrush(string? hex) => new SolidColorBrush(ColorUtil.FromHex(hex));

		public CornerRadius ChipCorners(bool round) => new(round ? 6 : 2);

		// The band's fill and ink are DATA too (the hazard's colours); no band = nothing painted.
		public Brush BandBrush(string? hex) =>
			string.IsNullOrEmpty(hex) ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : new SolidColorBrush(ColorUtil.FromHex(hex));

		public double CardWidth(MapPopup? popup) => popup is { HasBand: true } ? BandWidth : PlainWidth;
	}
}
