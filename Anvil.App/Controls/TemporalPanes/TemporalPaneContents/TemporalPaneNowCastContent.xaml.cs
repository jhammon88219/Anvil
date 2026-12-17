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

namespace Anvil.Controls.TemporalPanes.TemporalPaneContents
{
	/// <summary>
	/// The NowCast window body (see the XAML header) - watch boxes, storm-based warnings and today's storm
	/// reports, one section each. Bound to the coordinator <see cref="MapViewModel"/>.
	/// <para>No formatting helpers here: every section is a shared control that owns its own. The code is
	/// the four header select-all clicks, which hand the decision to the VM, and the layer ORDER: the saved
	/// one applied on first load, and a re-order handed back to the VM.</para>
	/// </summary>
	public sealed partial class TemporalPaneNowCastContent : UserControl
	{
		private bool _orderApplied;

		// The header clock. Ticks 4x/s but only WRITES when the shown second changes, so a timer that drifts
		// against the wall clock never skips or doubles a second. Runs only while this body is loaded.
		private readonly DispatcherTimer _clock = new() { Interval = System.TimeSpan.FromMilliseconds(250) };
		private long _shownSecond = -1;

		public TemporalPaneNowCastContent()
		{
			InitializeComponent();
			_clock.Tick += (_, _) => UpdateClock();
			Loaded += (_, _) => { _shownSecond = -1; UpdateClock(); _clock.Start(); };
			Unloaded += (_, _) => _clock.Stop();
			// The Now + Fore order is SHARED: a drag in the ForeCast window (its ghost rows) moves these too.
			Loaded += (_, _) => { if (ViewModel is not null) { ViewModel.LayerOrderChanged += OnLayerOrderChanged; } };
			Unloaded += (_, _) => { if (ViewModel is not null) { ViewModel.LayerOrderChanged -= OnLayerOrderChanged; } };
			// Once: Loaded fires again every time the window re-shows this body, and by then the sections
			// already ARE the order (a re-order is saved as it happens).
			Loaded += (_, _) =>
			{
				if (_orderApplied || ViewModel is null) { return; }
				_orderApplied = true;
				DragMoveLayerExpanderHost.ApplyLayerOrder(ViewModel.LayerOrderFor(TemporalMode.Now));
				DragMoveLayerExpanderHost.PersistExpansion("now", ViewModel.IsSectionExpanded, ViewModel.SetSectionExpanded);
				// The warning cards come back as they were left: their order, height and collapse.
				TemporalPaneNowCastWarningTilePanel.ApplyOrder(ViewModel.NowCastWarningCardsOrder);
				// Nothing saved (0) = the top row alone at its max, the cards as they first came.
				var saved = ViewModel.NowCastWarningCardsHeight;
				TemporalPaneNowCastWarningTilePanel.OpenHeight = saved > 0 ? saved : TemporalPaneNowCastWarningTilePanel.FullRowHeight;
				SetCardsCollapsed(ViewModel.NowCastWarningCardsCollapsed);
			};
			Unloaded += (_, _) => EndCardsDrag(collapse: false);
			SizeChanged += (_, _) => FitSelectedDetails();
		}

		// Selected Details grows only until a few layer rows are left; the pane's height and the cards' both move that limit.
		private void OnFixedBlockSizeChanged(object sender, SizeChangedEventArgs e) => FitSelectedDetails();

		private void FitSelectedDetails() =>
			TemporalPaneSelectedDetails.FitTo(ActualHeight, TemporalPaneNowCastFixedBlock.ActualHeight);

		// -- THE WARNING CARDS' GRIP (the rules are TemporalPaneNowCastWarningTilePanel's; the looks are the XAML's states) --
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

		private void OnLayersReordered(object? sender, System.EventArgs e) =>
			ViewModel.SetLayerOrder(TemporalMode.Now, DragMoveLayerExpanderHost.LayerOrder);

		// Re-apply the shared order (a no-op when this window made the change - it is already in that order).
		private void OnLayerOrderChanged(object? sender, TemporalMode mode)
		{
			if (mode == TemporalMode.Now) { DragMoveLayerExpanderHost.ApplyLayerOrder(ViewModel.LayerOrderFor(TemporalMode.Now)); }
		}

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

		// -- Header (the tiles are TemporalPaneNowCastWarningTile; their helpers live there) --

		private void UpdateClock()
		{
			var now = System.DateTimeOffset.Now;
			var second = now.ToUnixTimeSeconds();
			if (second == _shownSecond) { return; }
			_shownSecond = second;

			// The date goes in the header's band (no clock since 2026-12-08). The status colour is bound in XAML
			// (WarningsViewModel.HeaderSquareFill).
			// Full weekday + the date part per Settings -> Units -> Date ("Sunday Nov 16", "Sunday 11/16" ...), in the display zone.
			TemporalPaneHeader.Subtitle = Anvil.Models.UnitFormat.Date(now, "dddd") + " " + Anvil.Models.UnitFormat.DateShort(now);
		}

		/// <summary>The layer list - the MINIMIZED pane's keys are its layers (TemporalPane).</summary>
		internal DragMoveLayerExpanders.DragMoveLayerExpanderHost LayerHost => DragMoveLayerExpanderHost;

		/// <summary>The name row - its < minimizes the pane, and the key column's > stands level with it.</summary>
		internal TemporalPaneHeader HeaderRow => TemporalPaneHeader;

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
