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
	/// The gap between two docked sections (see the XAML header). It reports how far it has been dragged and changes
	/// nothing itself: <see cref="DockHost"/> passes it on to the dock tree (<see cref="DockLineDrag"/>).
	/// </summary>
	public sealed partial class DockSplitter : UserControl
	{
		/// <summary>The gap between two sections' frames, logical px.</summary>
		public const double Thickness = 6;

		/// <summary>How far it reaches over the frame on either side, to be easier to grab.</summary>
		internal const double Reach = 2;

		// A press that never really moves is no drag, so a plain click changes and saves nothing.
		private const double DragSlop = 2;

		// One press of an arrow key. Enough to show something of a shut section.
		private const double KeyStep = 48;

		private bool _held;
		private bool _dragging;
		private double _pressAt;
		private NativeMethods.POINT? _pressCursor;

		/// <summary>Makes a handle at rest.</summary>
		public DockSplitter()
		{
			InitializeComponent();
			ShowCursor();
		}

		// Only a subclass can set its cursor, never XAML.
		private void ShowCursor() => ProtectedCursor =
			InputSystemCursor.Create(IsUpright ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.SizeNorthSouth);

		/// <summary>True = it stands between two sections side by side, and drags left and right.</summary>
		public bool IsUpright
		{
			get => (bool)GetValue(IsUprightProperty);
			set => SetValue(IsUprightProperty, value);
		}

		/// <summary>Identifies <see cref="IsUpright"/>.</summary>
		public static readonly DependencyProperty IsUprightProperty =
			DependencyProperty.Register(nameof(IsUpright), typeof(bool), typeof(DockSplitter), new PropertyMetadata(false, (d, _) => ((DockSplitter)d).ShowCursor()));

		/// <summary>The line began to move.</summary>
		public event EventHandler? DragStarted;

		/// <summary>How far the line has moved since <see cref="DragStarted"/>, in px, down or right positive. The whole way each time,
		/// not the last step.</summary>
		public event EventHandler<double>? DragDelta;

		/// <summary>The drag is over, let go or taken away: keep the sizes reached.</summary>
		public event EventHandler? DragEnded;

		/// <summary>What fills the gap: the sections' own surface.</summary>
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
		protected override void OnPointerPressed(PointerRoutedEventArgs e)
		{
			base.OnPointerPressed(e);
			// The handle keeps the pointer for the whole drag, so its cursor shows everywhere.
			if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
			_held = true;
			// In the WINDOW's own coordinates: the handle moves with every resize, so it can't be its own ruler.
			_pressAt = Along(e);
			_pressCursor = Cursor(e);
			DockLineTrace.Step("press", IsUpright, _pressAt, 0, e); // line trace (temporary)
			// A tooltip opening resets the cursor to the arrow, so one already up closes and none opens during the drag.
			DockSplitterToolTip.IsOpen = false;
			ToolTipService.SetToolTip(DockSplitterGrip, null);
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
				if (Math.Abs(moved) < DragSlop) return;
				_dragging = true;
				DragStarted?.Invoke(this, EventArgs.Empty);
			}
			DockLineTrace.Step("move", IsUpright, Along(e), moved, e); // line trace (temporary)
			DragDelta?.Invoke(this, moved);
			e.Handled = true;
		}

		/// <inheritdoc/>
		protected override void OnPointerReleased(PointerRoutedEventArgs e)
		{
			base.OnPointerReleased(e);
			DockLineTrace.Step("release", IsUpright, Along(e), Moved(e), e); // line trace (temporary)
			if (!_held) return;
			EndDrag();
			ReleasePointerCapture(e.Pointer);
			e.Handled = true;
		}

		/// <inheritdoc/>
		protected override void OnPointerCaptureLost(PointerRoutedEventArgs e)
		{
			base.OnPointerCaptureLost(e);
			DockLineTrace.Step($"capture lost, held={_held}", IsUpright, Along(e), Moved(e), e); // line trace (temporary)
			// Taken away mid-drag (Alt+Tab): the sizes reached are kept. After a normal release there is nothing left to end.
			EndDrag();
		}

		/// <inheritdoc/>
		protected override void OnKeyDown(KeyRoutedEventArgs e)
		{
			base.OnKeyDown(e);
			var (back, on) = IsUpright ? (VirtualKey.Left, VirtualKey.Right) : (VirtualKey.Up, VirtualKey.Down);
			if (_held || (e.Key != back && e.Key != on)) return;
			DockLineTrace.Step($"key {e.Key}", IsUpright, 0, 0); // line trace (temporary)
			DragStarted?.Invoke(this, EventArgs.Empty);
			DragDelta?.Invoke(this, e.Key == on ? KeyStep : -KeyStep);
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

		// How far the pointer has gone since the press, along the way the line moves.
		// Important: a mouse is read from the REAL CURSOR, never from the event. While sections are laid out again under the pointer,
		// WinUI now and then sends a move with a false position (10 or 13, with the cursor hundreds of px away). Obeying one shut the
		// section, and it stayed shut if that was the last move before the release (docs/bugs.md U22).
		private double Moved(PointerRoutedEventArgs e)
		{
			if (_pressCursor is not { } from || Cursor(e) is not { } now) return Along(e) - _pressAt;
			return (IsUpright ? now.X - from.X : now.Y - from.Y) / (XamlRoot?.RasterizationScale ?? 1);
		}

		// Null for a finger or a pen: the cursor does not follow those.
		internal static NativeMethods.POINT? Cursor(PointerRoutedEventArgs e) =>
			e.Pointer.PointerDeviceType is PointerDeviceType.Mouse or PointerDeviceType.Touchpad && NativeMethods.GetCursorPos(out var cursor) ? cursor : null;

		// The pointer's place along the way the line moves, in the window's own coordinates.
		private double Along(PointerRoutedEventArgs e) =>
			IsUpright ? e.GetCurrentPoint(null).Position.X : e.GetCurrentPoint(null).Position.Y;

		// -- x:Bind helpers --

		private Microsoft.UI.Xaml.Thickness GapMargin(bool upright) => upright ? new(Reach, 0, Reach, 0) : new(0, Reach, 0, Reach);
	}
}
