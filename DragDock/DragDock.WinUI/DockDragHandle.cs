using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>
	/// A Grid that pulls its dock item out of its place when dragged: a docked section's title row, or its tab. Press on it (not on
	/// a button inside it) and move past the system's drag distance, and the item tears off into its floating window, held by the
	/// title bar under the pointer (<see cref="DockFloatingWindows"/> runs the rest of the drag). Let go before that, it is a
	/// <see cref="Click"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A Grid, not a wrapper, so the row's children are laid out as in any other. It adds three things: the move
	/// cursor (an arrow over the row's buttons, which keep their clicks), the <see cref="HoverBackground"/> while the
	/// pointer is on it, and the drag.
	/// </para>
	/// <para>
	/// Only a DOCKED item tears off; a floating one is dragged by its window's own title bar.
	/// </para>
	/// </remarks>
	public sealed partial class DockDragHandle : Grid
	{
		private static readonly InputSystemCursor s_moveCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
		private static readonly InputSystemCursor s_arrowCursor = InputSystemCursor.Create(InputSystemCursorShape.Arrow);

		private bool _pressed;
		private NativeMethods.POINT _pressScreen;
		private Windows.Foundation.Point _pressInHandle;
		private Brush? _restingBackground;

		/// <summary>Makes a handle with a see-through background, so all of it takes the pointer.</summary>
		public DockDragHandle()
		{
			Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
			ProtectedCursor = s_moveCursor;
			PointerEntered += OnPointerEntered;
			PointerExited += OnPointerExited;
			PointerPressed += OnPointerPressed;
			PointerMoved += OnPointerMoved;
			PointerReleased += OnPointerReleased;
			PointerCaptureLost += (_, _) => _pressed = false;
			KeyDown += OnKeyDown;
			Loaded += (_, _) => Prepare();
		}

		/// <summary>Pressed and let go without a drag, or Enter or Space on it.</summary>
		public event EventHandler? Click;

		/// <summary>Whether the pointer turns into the move cursor on it. False for something that is clicked more than dragged.</summary>
		public bool HasMoveCursor
		{
			get => _hasMoveCursor;
			set
			{
				_hasMoveCursor = value;
				ProtectedCursor = value ? s_moveCursor : s_arrowCursor;
			}
		}

		private bool _hasMoveCursor = true;

		// It can be pulled from now on: have the item's window ready before it is.
		private void Prepare()
		{
			if (IsLoaded && Item is { } item) DockFloatingWindows.Prepare(item);
		}

		private void OnKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (Click is null || !ReferenceEquals(e.OriginalSource, this) || e.Key is not (Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Space)) return;
			Click(this, EventArgs.Empty);
			e.Handled = true;
		}

		/// <summary>The item this handle pulls out.</summary>
		public DockItem? Item
		{
			get => (DockItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		/// <summary>Identifies <see cref="Item"/>.</summary>
		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(DockItem), typeof(DockDragHandle), new PropertyMetadata(null, (d, _) => ((DockDragHandle)d).Prepare()));

		/// <summary>The background while the pointer is on the handle (the app's theme brush). Null = no change.</summary>
		public Brush? HoverBackground
		{
			get => (Brush?)GetValue(HoverBackgroundProperty);
			set => SetValue(HoverBackgroundProperty, value);
		}

		/// <summary>Identifies <see cref="HoverBackground"/>.</summary>
		public static readonly DependencyProperty HoverBackgroundProperty =
			DependencyProperty.Register(nameof(HoverBackground), typeof(Brush), typeof(DockDragHandle), new PropertyMetadata(null));

		private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
		{
			if (HoverBackground is null) return;
			_restingBackground = Background;
			Background = HoverBackground;
		}

		private void OnPointerExited(object sender, PointerRoutedEventArgs e)
		{
			if (_restingBackground is not null) Background = _restingBackground;
			_restingBackground = null;
		}

		// A button inside the row handles its own press (so none reaches here) and shows the arrow.
		private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
		{
			if (Item is not { IsDocked: true } || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
			if (!NativeMethods.GetCursorPos(out _pressScreen) || !CapturePointer(e.Pointer)) return;
			_pressed = true;
			_pressInHandle = e.GetCurrentPoint(this).Position;
			e.Handled = true;
		}

		private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (!_pressed)
			{
				ProtectedCursor = !HasMoveCursor || IsInButton(e.OriginalSource as DependencyObject) ? s_arrowCursor : s_moveCursor;
				return;
			}
			if (!NativeMethods.GetCursorPos(out var now)) return;
			var (dx, dy) = NativeMethods.DragThreshold();
			if (Math.Abs(now.X - _pressScreen.X) < dx && Math.Abs(now.Y - _pressScreen.Y) < dy) return;

			_pressed = false;
			ReleasePointerCapture(e.Pointer);
			e.Handled = true;
			var scale = XamlRoot?.RasterizationScale ?? 1.0;
			// Where in the row the pointer took hold, in physical px: the window's title bar is held at the same spot.
			var grabX = (int)Math.Round(_pressInHandle.X * scale);
			if (Item is { } item) DockFloatingWindows.TryBeginDragOut(item, grabX);
		}

		private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (!_pressed) return;
			_pressed = false;
			ReleasePointerCapture(e.Pointer);
			Click?.Invoke(this, EventArgs.Empty);
		}

		private bool IsInButton(DependencyObject? element)
		{
			for (var d = element; d is not null && !ReferenceEquals(d, this); d = VisualTreeHelper.GetParent(d))
			{
				if (d is ButtonBase) return true;
			}
			return false;
		}
	}
}
