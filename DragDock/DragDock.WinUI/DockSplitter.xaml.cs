using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace DragDock.WinUI
{
	/// <summary>
	/// The handle between two docked sections (see the XAML header). It reports how far it has been dragged and changes
	/// nothing itself: the host resizes its sections, with <see cref="DockSplit"/>'s rule.
	/// </summary>
	public sealed partial class DockSplitter : UserControl
	{
		// A press that never really moves is no drag, so a plain click changes and saves nothing.
		private const double DragSlop = 2;

		// One press of Up or Down. Over half of the tallest least height a section is likely to have, so one press is enough
		// to open a shut one.
		private const double KeyStep = 48;

		private bool _held;
		private bool _dragging;
		private double _pressY;

		/// <summary>Makes a handle at rest.</summary>
		public DockSplitter()
		{
			InitializeComponent();
			// Only a subclass can set its cursor, never XAML.
			ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);
		}

		/// <summary>The handle began to move: note the heights the drag starts from.</summary>
		public event EventHandler? DragStarted;

		/// <summary>How far the handle has moved since <see cref="DragStarted"/>, in px, down positive. The whole way each time,
		/// not the last step.</summary>
		public event EventHandler<double>? DragDelta;

		/// <summary>The drag is over, let go or taken away: keep the heights reached.</summary>
		public event EventHandler? DragEnded;

		/// <summary>The hairlines at rest.</summary>
		public Brush? LineBrush
		{
			get => (Brush?)GetValue(LineBrushProperty);
			set => SetValue(LineBrushProperty, value);
		}

		/// <summary>Identifies <see cref="LineBrush"/>.</summary>
		public static readonly DependencyProperty LineBrushProperty =
			DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(DockSplitter), new PropertyMetadata(null));

		/// <summary>The ground the handle sits on.</summary>
		public Brush? SurfaceBrush
		{
			get => (Brush?)GetValue(SurfaceBrushProperty);
			set => SetValue(SurfaceBrushProperty, value);
		}

		/// <summary>Identifies <see cref="SurfaceBrush"/>.</summary>
		public static readonly DependencyProperty SurfaceBrushProperty =
			DependencyProperty.Register(nameof(SurfaceBrush), typeof(Brush), typeof(DockSplitter), new PropertyMetadata(null));

		/// <summary>The tooltip, which is also what a screen reader says.</summary>
		public string Hint
		{
			get => (string)GetValue(HintProperty);
			set => SetValue(HintProperty, value);
		}

		/// <summary>Identifies <see cref="Hint"/>.</summary>
		public static readonly DependencyProperty HintProperty =
			DependencyProperty.Register(nameof(Hint), typeof(string), typeof(DockSplitter),
				new PropertyMetadata("", (d, e) => AutomationProperties.SetName(d, (string)e.NewValue)));

		/// <inheritdoc/>
		protected override void OnPointerEntered(PointerRoutedEventArgs e)
		{
			base.OnPointerEntered(e);
			ShowActive(true);
		}

		/// <inheritdoc/>
		protected override void OnPointerExited(PointerRoutedEventArgs e)
		{
			base.OnPointerExited(e);
			if (!_held) ShowActive(false);
		}

		/// <inheritdoc/>
		protected override void OnPointerPressed(PointerRoutedEventArgs e)
		{
			base.OnPointerPressed(e);
			// The handle keeps the pointer for the whole drag, so its up-down cursor shows everywhere.
			if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
			_held = true;
			// In the WINDOW's own coordinates: the handle moves with every resize, so it can't be its own ruler.
			_pressY = e.GetCurrentPoint(null).Position.Y;
			// A tooltip opening resets the cursor to the arrow, so one already up closes and none opens during the drag.
			DockSplitterToolTip.IsOpen = false;
			ToolTipService.SetToolTip(DockSplitterGrip, null);
			ShowActive(true);
			e.Handled = true;
		}

		/// <inheritdoc/>
		protected override void OnPointerMoved(PointerRoutedEventArgs e)
		{
			base.OnPointerMoved(e);
			if (!_held) return;
			var moved = e.GetCurrentPoint(null).Position.Y - _pressY;
			if (!_dragging)
			{
				if (Math.Abs(moved) < DragSlop) return;
				_dragging = true;
				DragStarted?.Invoke(this, EventArgs.Empty);
			}
			DragDelta?.Invoke(this, moved);
			e.Handled = true;
		}

		/// <inheritdoc/>
		protected override void OnPointerReleased(PointerRoutedEventArgs e)
		{
			base.OnPointerReleased(e);
			if (!_held) return;
			EndDrag();
			ReleasePointerCapture(e.Pointer);
			e.Handled = true;
		}

		/// <inheritdoc/>
		protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
		{
			base.OnPointerCaptureLost(e);
			// Taken away mid-drag (Alt+Tab): the heights reached are kept. After a normal release there is nothing left to end.
			EndDrag();
			ShowActive(false);
		}

		/// <inheritdoc/>
		protected override void OnKeyDown(KeyRoutedEventArgs e)
		{
			base.OnKeyDown(e);
			if (_held || e.Key is not (VirtualKey.Up or VirtualKey.Down)) return;
			DragStarted?.Invoke(this, EventArgs.Empty);
			DragDelta?.Invoke(this, e.Key == VirtualKey.Down ? KeyStep : -KeyStep);
			DragEnded?.Invoke(this, EventArgs.Empty);
			e.Handled = true;
		}

		// The flags are cleared FIRST, so the capture-lost that a release raises finds no drag.
		private void EndDrag()
		{
			if (!_held) return;
			var dragged = _dragging;
			_held = _dragging = false;
			ToolTipService.SetToolTip(DockSplitterGrip, DockSplitterToolTip);
			if (dragged) DragEnded?.Invoke(this, EventArgs.Empty);
		}

		private void ShowActive(bool active) =>
			VisualStateManager.GoToState(this, active ? "DockSplitterActive" : "DockSplitterIdle", false);
	}
}
