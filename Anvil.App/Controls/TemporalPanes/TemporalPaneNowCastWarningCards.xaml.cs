using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Anvil.ViewModels;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// NowCast's warning cards (see the XAML header). One copy lives in the NowCast pane's DockSlot while docked; the
	/// floating window has its own, which exists (hidden) while they are docked too, so both follow one saved order.
	/// </summary>
	public sealed partial class TemporalPaneNowCastWarningCards : UserControl
	{
		private bool _savedStateApplied;

		public TemporalPaneNowCastWarningCards()
		{
			InitializeComponent();
			Loaded += (_, _) => ApplySavedState();
			Unloaded += (_, _) =>
			{
				EndCardsDrag(collapse: false);
				if (_followed is not null) { _followed.NowCastWarningCardsOrderChanged -= OnOrderChanged; }
				_followed = null;
				_savedStateApplied = false;
			};
			SizeChanged += OnSizeChanged;
		}

		// The view model whose order this copy follows while loaded.
		private MapViewModel? _followed;

		// The other copy's cards were reordered (or this one's own: already in that order, so nothing moves).
		private void OnOrderChanged(object? sender, EventArgs e) =>
			TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);

		/// <summary>True for the floating window's copy (set by Controls/DockItemTemplates.xaml): no grip, and the window's
		/// height is the tiles' room. Never saved as the docked cards' height.</summary>
		public bool IsFloating
		{
			get => (bool)GetValue(IsFloatingProperty);
			set => SetValue(IsFloatingProperty, value);
		}

		public static readonly DependencyProperty IsFloatingProperty =
			DependencyProperty.Register(nameof(IsFloating), typeof(bool), typeof(TemporalPaneNowCastWarningCards),
				new PropertyMetadata(false, (d, e) =>
				{
					var cards = (TemporalPaneNowCastWarningCards)d;
					VisualStateManager.GoToState(cards, (bool)e.NewValue ? "WarningCardsFloating" : "WarningCardsDocked", false);
				}));

		// Floating: the control is stretched to the window's body, so its height is the room the rows open into (the panel
		// snaps it to whole rows and steps, as the grip's drag does). Setting it re-measures the panel only, never this
		// control, so it cannot loop.
		private void OnSizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (!IsFloating) { return; }
			TemporalPaneNowCastWarningTilePanel.OpenHeight = e.NewSize.Height;
		}

		// Once per load; while the copy lives, every change is saved as it happens and the order follows the other copy's.
		private void ApplySavedState()
		{
			if (_savedStateApplied || ViewModel is null) { return; }
			_savedStateApplied = true;
			_followed = ViewModel;
			_followed.NowCastWarningCardsOrderChanged += OnOrderChanged;
			TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);
			// Floating: the window sizes the tiles (OnSizeChanged); the saved height and collapse are the docked cards'.
			if (IsFloating) { return; }
			// Nothing saved (0) = the top row alone at its max, the cards as they first came.
			var saved = ViewModel.NowCastWarningCardsHeight;
			TemporalPaneNowCastWarningTilePanel.OpenHeight = saved > 0 ? saved : TemporalPaneNowCastWarningTilePanel.FullRowHeight;
			SetCardsCollapsed(ViewModel.NowCastWarningCardsCollapsed);
		}

		// -- THE GRIP (the rules are TemporalPaneNowCastWarningTilePanel's; the looks are the XAML's states) --
		// Down grows the top row to its max, then opens the rows under it, live. Up runs that backwards; once the top row is
		// at its min, 24 px more dims the tiles, and the release collapses them to the strip (the pane's own
		// release-to-minimize). From the strip, a small drag down opens them again, the top row at its min.
		// The height is saved on the release, never per move.

		private const double CardsOpenSlop = 8;
		// How far past the top row's MIN height the drag must go up to collapse (the user's call, 2026-12-11: soon after
		// the cards reach their min, not up at the top row's titles).
		private const double CardsCollapseSlop = 24;
		private bool _cardsHeld;
		private bool _cardsCollapsed;
		private bool _dropCollapse;
		private double _cardsPressY;
		private double _cardsHeightAtPress;

		private void SetCardsCollapsed(bool collapsed)
		{
			_cardsCollapsed = collapsed;
			VisualStateManager.GoToState(this, collapsed ? "WarningCardsCollapsed" : "WarningCardsOpen", false);
		}

		// A card dragged to a new place (the panel owns that drag): save the order.
		private void OnWarningCardsReordered(object? sender, EventArgs e) =>
			ViewModel.NowCastWarningCardsOrder = TemporalPaneNowCastWarningTilePanel.Order;

		private void OnWarningCardsStripClick(object sender, RoutedEventArgs e)
		{
			SetCardsCollapsed(false);
			ViewModel.NowCastWarningCardsCollapsed = false;
		}

		private void OnWarningCardsGripEntered(object sender, PointerRoutedEventArgs e)
		{
			if (!_cardsHeld) { VisualStateManager.GoToState(this, "WarningCardsGripHover", false); }
		}

		private void OnWarningCardsGripExited(object sender, PointerRoutedEventArgs e)
		{
			if (!_cardsHeld) { VisualStateManager.GoToState(this, "WarningCardsGripIdle", false); }
		}

		private void OnWarningCardsGripPressed(object sender, PointerRoutedEventArgs e)
		{
			if (ViewModel is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { return; }
			// The grip holds the pointer for the whole drag, so its up-down cursor applies everywhere (TemporalPane's rule).
			if (sender is not UIElement grip || !grip.CapturePointer(e.Pointer)) { return; }
			_cardsHeld = true;
			_dropCollapse = false;
			_cardsPressY = e.GetCurrentPoint(this).Position.Y;
			var panel = TemporalPaneNowCastWarningTilePanel;
			// From what is SHOWING (the rows snap to whole lines), so the cards don't jump when the drag starts.
			_cardsHeightAtPress = _cardsCollapsed ? 0 : panel.ShownHeight;
			// A tooltip opening resets the cursor to the arrow (docs/bugs.md U15), so one already up closes now.
			TemporalPaneNowCastWarningCardsGripToolTip.IsOpen = false;
			ToolTipService.SetToolTip(TemporalPaneNowCastWarningCardsGrip, null);
			VisualStateManager.GoToState(this, "WarningCardsGripDragging", false);
			e.Handled = true;
		}

		private void OnWarningCardsGripMoved(object sender, PointerRoutedEventArgs e)
		{
			if (!_cardsHeld) { return; }
			var panel = TemporalPaneNowCastWarningTilePanel;
			var dy = e.GetCurrentPoint(this).Position.Y - _cardsPressY;
			if (_cardsCollapsed)
			{
				if (dy <= CardsOpenSlop) { return; }
				SetCardsCollapsed(false);
				panel.OpenHeight = 0;
				// Out of the strip: the top row opens at its min here, and grows as the drag carries on.
				_cardsHeightAtPress = TemporalPaneNowCastWarningTilePanel.MinRowHeight - dy;
			}
			var wanted = _cardsHeightAtPress + dy;
			_dropCollapse = wanted < TemporalPaneNowCastWarningTilePanel.MinRowHeight - CardsCollapseSlop;
			panel.OpenHeight = Math.Clamp(wanted, 0, Math.Max(panel.MaxOpenHeight, TemporalPaneNowCastWarningTilePanel.FullRowHeight));
			VisualStateManager.GoToState(this, _dropCollapse ? "WarningCardsGripReleaseToCollapse" : "WarningCardsGripDragging", false);
			e.Handled = true;
		}

		private void OnWarningCardsGripReleased(object sender, PointerRoutedEventArgs e)
		{
			if (!_cardsHeld) { return; }
			var collapse = _dropCollapse;
			EndCardsDrag(collapse);
			(sender as UIElement)?.ReleasePointerCapture(e.Pointer);
			e.Handled = true;
		}

		// Capture taken away mid-drag (Alt+Tab, a lost pointer): keep the height reached, collapse nothing.
		private void OnWarningCardsGripCaptureLost(object sender, PointerRoutedEventArgs e) => EndCardsDrag(collapse: false);

		// Every way a drag ends comes through here; the flag is cleared FIRST so a capture-lost raised by the release that
		// follows finds no drag.
		private void EndCardsDrag(bool collapse)
		{
			if (!_cardsHeld) { return; }
			_cardsHeld = false;
			_dropCollapse = false;
			var panel = TemporalPaneNowCastWarningTilePanel;
			if (collapse)
			{
				// Reopens at the height it had before this drag, not at the stub it was pushed up to.
				panel.OpenHeight = Math.Max(0, _cardsHeightAtPress);
				SetCardsCollapsed(true);
			}
			else
			{
				// Kept at what is showing, so the next drag and the saved height start where the grip really is.
				panel.OpenHeight = panel.ShownHeight;
			}
			VisualStateManager.GoToState(this, "WarningCardsGripIdle", false);
			ToolTipService.SetToolTip(TemporalPaneNowCastWarningCardsGrip, TemporalPaneNowCastWarningCardsGripToolTip);
			if (ViewModel is null) { return; }
			ViewModel.NowCastWarningCardsHeight = panel.OpenHeight;
			ViewModel.NowCastWarningCardsCollapsed = _cardsCollapsed;
		}

		/// <summary>The coordinator view model. Set by a {Binding} in Controls/DockItemTemplates.xaml, so it can arrive
		/// after the control is built: the x:Binds are refreshed when it does.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneNowCastWarningCards),
				new PropertyMetadata(null, (d, _) =>
				{
					var cards = (TemporalPaneNowCastWarningCards)d;
					cards.Bindings.Update();
					if (cards.IsLoaded) { cards.ApplySavedState(); }
				}));
	}
}
