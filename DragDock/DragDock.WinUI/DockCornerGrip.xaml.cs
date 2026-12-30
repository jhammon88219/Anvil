using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// A corner of the background's own section (see the XAML header). It reports how far it has been dragged and changes nothing
	/// itself: <see cref="DockHost"/> passes it on to the dock tree (<see cref="DockCornerDrag"/>).
	/// </summary>
	public sealed partial class DockCornerGrip : UserControl
	{
		/// <summary>Its size each way.</summary>
		internal const double Side = 30;

		/// <summary>How far it reaches outside the frame's corner.</summary>
		internal const double Reach = 3;

		// A press that never really moves is no drag, so a click changes and saves nothing.
		private const double DragSlop = 2;

		private bool _held;
		private bool _dragging;
		private bool _isOver;
		private Point _pressAt;
		private NativeMethods.POINT? _pressCursor;

		/// <summary>Makes a corner at rest.</summary>
		public DockCornerGrip()
		{
			InitializeComponent();
			ShowCursor();
		}

		/// <summary>It is on the right, not the left.</summary>
		public bool IsRight
		{
			get => (bool)GetValue(IsRightProperty);
			set => SetValue(IsRightProperty, value);
		}

		/// <summary>Identifies <see cref="IsRight"/>.</summary>
		public static readonly DependencyProperty IsRightProperty =
			DependencyProperty.Register(nameof(IsRight), typeof(bool), typeof(DockCornerGrip), new PropertyMetadata(false, (d, _) => ((DockCornerGrip)d).ShowCursor()));

		/// <summary>It is at the bottom, not the top.</summary>
		public bool IsBottom
		{
			get => (bool)GetValue(IsBottomProperty);
			set => SetValue(IsBottomProperty, value);
		}

		/// <summary>Identifies <see cref="IsBottom"/>.</summary>
		public static readonly DependencyProperty IsBottomProperty =
			DependencyProperty.Register(nameof(IsBottom), typeof(bool), typeof(DockCornerGrip), new PropertyMetadata(false, (d, _) => ((DockCornerGrip)d).ShowCursor()));

		/// <summary>The tooltip, which is also what a screen reader says.</summary>
		public string Hint
		{
			get => (string)GetValue(HintProperty);
			set => SetValue(HintProperty, value);
		}

		/// <summary>Identifies <see cref="Hint"/>.</summary>
		public static readonly DependencyProperty HintProperty =
			DependencyProperty.Register(nameof(Hint), typeof(string), typeof(DockCornerGrip),
				new PropertyMetadata("", (d, e) => AutomationProperties.SetName(d, (string)e.NewValue)));

		/// <summary>The corner began to move.</summary>
		public event EventHandler? DragStarted;

		/// <summary>How far it has moved since <see cref="DragStarted"/>, in px, right and down positive. The whole way each time.</summary>
		public event EventHandler<Point>? DragDelta;

		/// <summary>The drag is over, let go or taken away: keep the size reached.</summary>
		public event EventHandler? DragEnded;

		/// <summary>Double-clicked: the section takes the open room beside it.</summary>
		public event EventHandler? FillRequested;

		// Only a subclass can set its cursor, never XAML.
		private void ShowCursor() => ProtectedCursor = InputSystemCursor.Create(
			IsRight == IsBottom ? InputSystemCursorShape.SizeNorthwestSoutheast : InputSystemCursorShape.SizeNortheastSouthwest);

		private void ShowMark() => DockCornerGripMark.Opacity = _isOver || _held ? 1 : 0;

		/// <inheritdoc/>
		protected override void OnPointerEntered(PointerRoutedEventArgs e)
		{
			base.OnPointerEntered(e);
			_isOver = true;
			ShowMark();
		}

		/// <inheritdoc/>
		protected override void OnPointerExited(PointerRoutedEventArgs e)
		{
			base.OnPointerExited(e);
			_isOver = false;
			ShowMark();
		}

		/// <inheritdoc/>
		protected override void OnPointerPressed(PointerRoutedEventArgs e)
		{
			base.OnPointerPressed(e);
			if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
			_held = true;
			// In the window's own coordinates: the corner moves with the section, so it can't be its own ruler.
			_pressAt = e.GetCurrentPoint(null).Position;
			_pressCursor = DockSplitter.Cursor(e);
			// A tooltip opening resets the cursor to the arrow, so one already up closes and none opens during the drag.
			DockCornerGripToolTip.IsOpen = false;
			ToolTipService.SetToolTip(DockCornerGripArea, null);
			ShowMark();
			e.Handled = true;
		}

		/// <inheritdoc/>
		protected override void OnPointerMoved(PointerRoutedEventArgs e)
		{
			base.OnPointerMoved(e);
			if (!_held) return;
			var moved = Moved(e);
			if (!_dragging)
			{
				if (Math.Abs(moved.X) < DragSlop && Math.Abs(moved.Y) < DragSlop) return;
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
			EndDrag(); // taken away mid-drag (Alt+Tab): the size reached is kept
		}

		/// <inheritdoc/>
		protected override void OnDoubleTapped(DoubleTappedRoutedEventArgs e)
		{
			base.OnDoubleTapped(e);
			FillRequested?.Invoke(this, EventArgs.Empty);
			e.Handled = true;
		}

		// The flags are cleared FIRST, so the capture-lost that a release raises finds no drag.
		private void EndDrag()
		{
			if (!_held) return;
			var dragged = _dragging;
			_held = _dragging = false;
			ToolTipService.SetToolTip(DockCornerGripArea, DockCornerGripToolTip);
			ShowMark();
			if (dragged) DragEnded?.Invoke(this, EventArgs.Empty);
		}

		// Important: a mouse is read from the real cursor, never from the event, whose position is now and then false while sections are
		// laid out again under it (DockSplitter.Moved has the whole reason).
		private Point Moved(PointerRoutedEventArgs e)
		{
			if (_pressCursor is { } from && DockSplitter.Cursor(e) is { } now)
			{
				var scale = XamlRoot?.RasterizationScale ?? 1;
				return new Point((now.X - from.X) / scale, (now.Y - from.Y) / scale);
			}
			var at = e.GetCurrentPoint(null).Position;
			return new Point(at.X - _pressAt.X, at.Y - _pressAt.Y);
		}

		// -- x:Bind helpers --

		private double Mirrored(bool isMirrored) => isMirrored ? -1 : 1;
	}
}
