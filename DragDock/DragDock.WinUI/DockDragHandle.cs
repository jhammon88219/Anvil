using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>
	/// A Grid that moves what it stands for when dragged: a docked section's title row, which takes everything tabbed there, or one
	/// tab. Press on it (not on a button inside it) and move past the system's drag distance, and it tears off into a floating window,
	/// held by the title bar under the pointer (<see cref="DockFloatingWindows"/> runs the rest of the drag). Let go before that, it is a
	/// <see cref="Click"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A Grid, not a wrapper, so the row's children are laid out as in any other. It adds the move
	/// cursor (an arrow over the row's buttons, which keep their clicks), the <see cref="HoverBackground"/> while the
	/// pointer is on it, the drag, and Ctrl+double-click, which floats it or puts it back.
	/// </para>
	/// <para>
	/// A TAB (<see cref="Tab"/>) moves along its strip while the pointer is on the strip, and tears off once it leaves.
	/// </para>
	/// <para>
	/// The title of a floating window is not one of these: Windows drags that window by its own title bar.
	/// </para>
	/// </remarks>
	internal sealed partial class DockDragHandle : Grid
	{
		private static readonly InputSystemCursor s_moveCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
		private static readonly InputSystemCursor s_arrowCursor = InputSystemCursor.Create(InputSystemCursorShape.Arrow);

		// How far off the strip a tab may be dragged before it tears off, up or down.
		private const double StripSlack = 10;

		private bool _pressed;
		// What was pressed. Item can change under the pointer: a strip gives its elements other items when tabs move.
		private DockItem? _held;
		private bool _isAlongStrip;
		private bool _isDoubleClick;
		private (NativeMethods.POINT At, long Ms, DockItem Item)? _lastPress;
		private NativeMethods.POINT _pressScreen;
		private Windows.Foundation.Point _pressInHandle;
		private Windows.Foundation.Point _pressInStrip;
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

		/// <summary>The tab it is, or null for a title row.</summary>
		public DockTabPlace? Tab { get; set; }

		/// <summary>What it moves now.</summary>
		public DockGroup? Group => Item is { } item ? GroupOf(item) : null;

		private DockGroup GroupOf(DockItem item) => Tab is null ? item.Layout.GroupOf(item) : DockGroup.Only(item);

		/// <summary>The item this handle stands for: the one in front, for a title row.</summary>
		public DockItem? Item
		{
			get => (DockItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		/// <summary>Identifies <see cref="Item"/>.</summary>
		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(DockItem), typeof(DockDragHandle), new PropertyMetadata(null, (d, _) => ((DockDragHandle)d).OnItemChanged()));

		private void OnItemChanged()
		{
			// One that was removed from its layout: this handle goes on with another, and must not keep it in memory.
			if (IsRemoved(_held)) _held = null;
			if (IsRemoved(_lastPress?.Item)) _lastPress = null;
			if (ContextFlyout is DockMenu menu && menu.Group?.Items.Any(IsRemoved) == true) menu.Group = null;
			Prepare();
		}

		private static bool IsRemoved(DockItem? item) => item is not null && !ReferenceEquals(item.Layout.Find(item.Id), item);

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
			if (Item is not { IsVisible: true } item || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
			if (!NativeMethods.GetCursorPos(out _pressScreen) || !CapturePointer(e.Pointer)) return;
			_pressed = true;
			_held = item;
			_isAlongStrip = false;
			var now = Environment.TickCount64;
			_isDoubleClick = NativeMethods.IsDown(NativeMethods.VK_CONTROL) && _lastPress is { } last && ReferenceEquals(last.Item, item)
				&& NativeMethods.IsDoubleClick(last.At, last.Ms, _pressScreen, now);
			_lastPress = _isDoubleClick ? null : (_pressScreen, now, item);
			_pressInHandle = e.GetCurrentPoint(this).Position;
			if (Tab?.Tabs.Panel is { } strip) _pressInStrip = e.GetCurrentPoint(strip).Position;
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
			if (!_isAlongStrip && Math.Abs(now.X - _pressScreen.X) < dx && Math.Abs(now.Y - _pressScreen.Y) < dy) return;

			_lastPress = null;
			_isDoubleClick = false;
			if (_held is not { } item) return;
			if (Tab?.Tabs is { Panel: { } strip } tabs)
			{
				// From the real cursor, not the event: WinUI can report a position that is not the pointer's (DockSplitter.Moved).
				var px = XamlRoot?.RasterizationScale ?? 1.0;
				var at = new Windows.Foundation.Point(_pressInStrip.X + (now.X - _pressScreen.X) / px, _pressInStrip.Y + (now.Y - _pressScreen.Y) / px);
				if (at.X >= -StripSlack && at.X <= strip.ActualWidth + StripSlack && at.Y >= -StripSlack && at.Y <= strip.ActualHeight + StripSlack)
				{
					_isAlongStrip = true;
					tabs.DragTo(item, at.X);
					e.Handled = true;
					return;
				}
			}

			_pressed = false;
			ReleasePointerCapture(e.Pointer);
			e.Handled = true;
			var scale = XamlRoot?.RasterizationScale ?? 1.0;
			// Where in the row the pointer took hold, in physical px: the window's title bar is held at the same spot.
			var grabX = (int)Math.Round(_pressInHandle.X * scale);
			DockFloatingWindows.TryBeginDragOut(GroupOf(item), grabX);
		}

		private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (!_pressed) return;
			_pressed = false;
			ReleasePointerCapture(e.Pointer);
			if (_isAlongStrip) return;
			// On the release: a window that opened on the press would come up under a button still held.
			if (_isDoubleClick && _held is { } item) Toggle(GroupOf(item));
			else Click?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Floats a docked group (what of it can: <see cref="DockLayout.Float"/>), puts a floating one back.</summary>
		internal static void Toggle(DockGroup group)
		{
			if (group.Front.IsFloating) group.Front.Layout.DockBack(group);
			else group.Front.Layout.Float(group);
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
