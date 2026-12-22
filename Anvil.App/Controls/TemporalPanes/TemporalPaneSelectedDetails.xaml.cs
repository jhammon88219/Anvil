using System;
using System.ComponentModel;
using Anvil.Converters;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The Selected Details section of the NowCast and PastCast panes (see the XAML header): the clicked warning's or storm
	/// report's text, the Map | Pane toggle, and the grip that sizes and collapses it. The map side is MapOverlayStack's.
	/// </summary>
	public sealed partial class TemporalPaneSelectedDetails : UserControl
	{
		// What FitTo leaves for the layer list under the section: three closed rows and their gaps.
		private const double LayerRoom = 120;
		// The warning cards' own distance: a small drag down opens the strip.
		private const double OpenSlop = 8;

		// How much of the text shows while the section is open: a DetailsHeight size.
		private double _size = DetailsHeight.Full;
		private double _room = double.PositiveInfinity;
		private bool _collapsed;

		private bool _held;
		private bool _moved;
		private bool _dropCollapse;
		private double _pressY;
		private double _heightAtPress;
		private double _sizeAtPress;

		public TemporalPaneSelectedDetails()
		{
			InitializeComponent();
			ShowOpenOrStrip();
			ApplyHeight();
			// Every load, not once: the other pane may have changed the shared size or collapse since.
			Loaded += (_, _) => Restore();
			Unloaded += (_, _) => EndDrag(collapse: false);
		}

		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneSelectedDetails),
				new PropertyMetadata(null, OnViewModelChanged));

		/// <summary>The mode this copy belongs to, shown before the title ("NowCast"). Set once by the host.</summary>
		public string Group
		{
			get => (string)GetValue(GroupProperty);
			set => SetValue(GroupProperty, value);
		}

		public static readonly DependencyProperty GroupProperty =
			DependencyProperty.Register(nameof(Group), typeof(string), typeof(TemporalPaneSelectedDetails), new PropertyMetadata(""));

		private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var control = (TemporalPaneSelectedDetails)d;
			if (e.OldValue is MapViewModel old)
			{
				old.PaneDetailsArrived -= control.OnPaneDetailsArrived;
				old.PropertyChanged -= control.OnViewModelPropertyChanged;
			}
			if (e.NewValue is MapViewModel vm)
			{
				vm.PaneDetailsArrived += control.OnPaneDetailsArrived;
				vm.PropertyChanged += control.OnViewModelPropertyChanged;
				control.Restore();
			}
		}

		private void Restore()
		{
			if (ViewModel is not { } vm) return;
			_size = vm.SelectedDetailsPaneSize;
			_collapsed = vm.SelectedDetailsCollapsed;
			ShowOpenOrStrip();
			ApplyHeight();
		}

		// -- OPEN OR THE STRIP --

		// No warning or report is selected, here or on a card on the map.
		private bool IsEmpty => ViewModel?.ClickedDetails is null;

		// The strip shows while nothing is selected, while the user collapsed the section, and while the text is set to the map.
		private bool IsStrip => IsEmpty || _collapsed || ViewModel is { IsDetailsOnMap: true };

		private void ShowOpenOrStrip()
		{
			VisualStateManager.GoToState(this, IsStrip ? "SelectedDetailsCollapsed" : "SelectedDetailsOpen", false);
			VisualStateManager.GoToState(this, IsEmpty ? "SelectedDetailsEmpty" : "SelectedDetailsFilled", false);
		}

		private void SetCollapsed(bool collapsed)
		{
			_collapsed = collapsed;
			if (ViewModel is { } vm) vm.SelectedDetailsCollapsed = collapsed;
			ShowOpenOrStrip();
		}

		// Opening the section means "read it here": the text comes back from the map too.
		private void Open()
		{
			SetCollapsed(false);
			SetPlace(DetailsPlace.Pane);
		}

		private void OnPaneDetailsArrived(object? sender, EventArgs e) => SetCollapsed(false);

		// The place can change on the map card's switch too: the pane chosen there opens the section, the map leaves the strip.
		private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(MapViewModel.ClickedDetails))
			{
				// Cleared under a drag (PastCast's Clear by keyboard, a new timeframe landing): there is nothing left to size.
				if (IsEmpty) EndDrag(collapse: false);
				ShowOpenOrStrip();
				return;
			}
			if (e.PropertyName != nameof(MapViewModel.AlertDetailsPlace)) return;
			if (ViewModel is { IsDetailsInPane: true }) SetCollapsed(false);
			else ShowOpenOrStrip();
		}

		private void OnStripClick(object sender, RoutedEventArgs e) => Open();

		private void OnPlaceFlipRequested(object? sender, EventArgs e)
		{
			if (ViewModel is { IsDetailsOnMap: true }) Open();
			else SetPlace(DetailsPlace.Map);
		}

		private void SetPlace(string place)
		{
			if (ViewModel is { } vm) vm.AlertDetailsPlace = place;
		}

		// The action ("Load radar here" on a storm report) just runs: the section stays where it is.
		private void OnActionClicked(object? sender, EventArgs e) => ViewModel?.PaneDetails?.Action?.Invoke();

		// -- THE HEIGHT --

		// The body with the header alone: a report's facts, with the gap above them.
		private double FactsHeight => MapPopupDetails.FactsHeight is > 0 and var facts ? facts + MapPopupDetails.Margin.Top : 0;

		// The body with all of its text, or as much as the pane has room for.
		private double FullHeight => Math.Max(FactsHeight, Math.Min(MapPopupDetails.FullHeight + MapPopupDetails.Margin.Top, _room));

		// A MAXIMUM, so a short text takes less. The saved size is kept as it is when the pane has less room for now.
		private void ApplyHeight()
		{
			var height = DetailsHeight.Shown(_size, FactsHeight, _room);
			if (TemporalPaneSelectedDetailsBody.MaxHeight != height) TemporalPaneSelectedDetailsBody.MaxHeight = height;
		}

		private void OnPartsChanged(object? sender, EventArgs e) => ApplyHeight();

		/// <summary>
		/// The pane's host says how much there is (its own height) and how much its fixed block takes (this section in it), on
		/// every size change of either: the text may grow until only <see cref="LayerRoom"/> is left for the layer list.
		/// </summary>
		internal void FitTo(double paneHeight, double fixedBlockHeight)
		{
			if (paneHeight <= 0) return;
			var body = IsStrip ? 0 : TemporalPaneSelectedDetailsBody.ActualHeight;
			_room = Math.Max(0, paneHeight - (fixedBlockHeight - body) - LayerRoom);
			ApplyHeight();
		}

		// -- THE GRIP (the NowCast warning cards' drag: TemporalPaneNowCastContent.xaml.cs) --
		// Down shows more of the text, live, until the pane is out of room. Up shows less, then snaps to the header alone; further
		// up dims the section, and the release collapses it (DetailsHeight.Drag has the stops). From the strip, a small drag down
		// opens it. Saved on the release.

		private void OnGripEntered(object sender, PointerRoutedEventArgs e)
		{
			if (!_held) VisualStateManager.GoToState(this, "SelectedDetailsGripHover", false);
		}

		private void OnGripExited(object sender, PointerRoutedEventArgs e)
		{
			if (!_held) VisualStateManager.GoToState(this, "SelectedDetailsGripIdle", false);
		}

		private void OnGripPressed(object sender, PointerRoutedEventArgs e)
		{
			if (IsEmpty || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
			// The grip holds the pointer for the whole drag, so its up-down cursor applies everywhere (TemporalPane's rule).
			if (sender is not UIElement grip || !grip.CapturePointer(e.Pointer)) return;
			_held = true;
			_moved = false;
			_dropCollapse = false;
			_pressY = e.GetCurrentPoint(this).Position.Y;
			// From what is SHOWING (a short text takes less than its maximum), so the edge moves with the first pixel.
			_heightAtPress = IsStrip ? 0 : TemporalPaneSelectedDetailsBody.ActualHeight;
			_sizeAtPress = _size;
			// A tooltip opening resets the cursor to the arrow (docs/bugs.md U15), so one already up closes now.
			TemporalPaneSelectedDetailsGripToolTip.IsOpen = false;
			ToolTipService.SetToolTip(TemporalPaneSelectedDetailsGrip, null);
			VisualStateManager.GoToState(this, "SelectedDetailsGripHover", false);
			e.Handled = true;
		}

		private void OnGripMoved(object sender, PointerRoutedEventArgs e)
		{
			if (!_held) return;
			var dy = e.GetCurrentPoint(this).Position.Y - _pressY;
			if (IsStrip)
			{
				if (dy <= OpenSlop) return;
				Open();
				// Out of the strip: it opens as the header alone here, and grows as the drag carries on. The body was hidden until
				// now, so its parts have no heights before this layout.
				UpdateLayout();
				_heightAtPress = FactsHeight - dy;
			}
			// A press that never really moves must not save the showing height over the user's own.
			if (!_moved && Math.Abs(dy) < 2) return;
			_moved = true;
			(_size, _dropCollapse) = DetailsHeight.Drag(_heightAtPress + dy, FactsHeight, FullHeight, _sizeAtPress);
			ApplyHeight();
			VisualStateManager.GoToState(this, _dropCollapse ? "SelectedDetailsGripReleaseToCollapse" : "SelectedDetailsGripHover", false);
			e.Handled = true;
		}

		private void OnGripReleased(object sender, PointerRoutedEventArgs e)
		{
			if (!_held) return;
			EndDrag(_dropCollapse);
			(sender as UIElement)?.ReleasePointerCapture(e.Pointer);
			e.Handled = true;
		}

		// Capture taken away mid-drag (Alt+Tab, a lost pointer): keep the size reached, collapse nothing.
		private void OnGripCaptureLost(object sender, PointerRoutedEventArgs e) => EndDrag(collapse: false);

		// Every way a drag ends comes through here; the flag is cleared FIRST so a capture-lost raised by the release that
		// follows finds no drag.
		private void EndDrag(bool collapse)
		{
			if (!_held) return;
			_held = false;
			_dropCollapse = false;
			// Collapsed: it reopens at the size it had before this drag, not at the header it was pushed up to.
			if (collapse) _size = _sizeAtPress;
			VisualStateManager.GoToState(this, "SelectedDetailsGripIdle", false);
			if (collapse) SetCollapsed(true);
			ApplyHeight();
			ToolTipService.SetToolTip(TemporalPaneSelectedDetailsGrip, TemporalPaneSelectedDetailsGripToolTip);
			if (_moved && ViewModel is { } vm) vm.SelectedDetailsPaneSize = _size;
		}

		// -- x:Bind helpers: what the header shows for the details (null while nothing is selected, or the text is on the map) --

		public string? EmptyHint(ClickedDetails? clicked) =>
			clicked is null ? "Click a warning or a storm report on the map to read it" : null;

		public string TitleText(MapPopup? details) => details?.Title ?? "";

		public Visibility ShowsHazardBand(MapPopup? details) => Shown(details is { HasBand: true });

		public Visibility ShowsPlainBand(MapPopup? details) => Shown(details is not { HasBand: true });

		private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		public Brush BandFill(MapPopup? details) => HazardBrush(details?.BandFill);

		public Brush BandInk(MapPopup? details) => HazardBrush(details?.BandInk);

		// The band's colours are DATA (the hazard's); no band = nothing painted.
		private static Brush HazardBrush(string? hex) =>
			new SolidColorBrush(string.IsNullOrEmpty(hex) ? Microsoft.UI.Colors.Transparent : ColorUtil.FromHex(hex));
	}
}
