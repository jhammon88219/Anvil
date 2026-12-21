using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace DragDock.WinUI
{
	/// <summary>
	/// Keeps one floating window open for every item of a <see cref="DockLayout"/> that is floating, and none for the rest.
	/// The app makes one, adds every item to its layout, then calls <see cref="Attach"/> once its main window exists.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE WINDOWS: real top-level windows OWNED by the main window, so one can go to another monitor, it always stacks
	/// above the main window, and it minimizes and restores with it. NO taskbar or Alt-Tab entry (Visual Studio's floating
	/// tool windows behave the same): an owned window gets no taskbar button, and IsShownInSwitchers is off. For the same
	/// reason there is no minimize button (nothing to restore it from) and no maximize. Never topmost over other apps.
	/// </para>
	/// <para>
	/// THE STATE DECIDES: the item's state is the only truth (with <see cref="DockItem.IsAvailable"/>: an unavailable
	/// item's window stays closed, its state untouched). Float opens the window, Dock or Hide closes it, and the
	/// user's Close on the window HIDES the item (the app's menu shows it again). The window's frame is written to the
	/// item (<see cref="DockItem.FloatingBounds"/>) as the user moves or sizes it, so the layout's save point covers it.
	/// </para>
	/// <para>
	/// WHERE IT OPENS: at its saved frame if that is still on a screen. Otherwise beside where its slot just was, the same
	/// size as the slot plus the title row, so it reads as the part lifting out; over the slot's own spot if there is no
	/// room beside it.
	/// </para>
	/// <para>
	/// Important: CLOSED WITH THE OWNER: when the main window closes, every floating window closes too WITHOUT changing its
	/// item, so the saved layout still says floating and the window comes back next session.
	/// </para>
	/// <para>
	/// DRAG OUT (<see cref="DockDragHandle"/>): the item floats with its window's title bar under the pointer, and OUR loop
	/// moves the window with the cursor every frame until the button comes up (WinUI cannot hand a press in its content to
	/// Windows' own title-bar move; see Anvil's docs/research DragDock write-up). Esc puts the item back where it was.
	/// </para>
	/// <para>
	/// DRAG BACK (the user's design D, 2026-12-21): a floating window is dragged by its title bar, which is Windows' own
	/// move. A subclass on the window hears it start, move and end. While the pointer is over the item's
	/// <see cref="DockDropArea"/> the dock guide shows in the middle of the landing spot (in <see cref="DockGuideWindow"/>,
	/// above the window); on the guide it lights and the area shows the landing spot. Letting go ON the guide docks the
	/// item; anywhere else the window just moved. Ctrl held = no guide (Visual Studio's rule). The same guide works during
	/// a drag out, so one sweep can pull the item out and put it straight back.
	/// </para>
	/// </remarks>
	public sealed class DockFloatingWindows
	{
		// Which instance runs each item's windows, for DockDragHandle, which only knows its item.
		private static readonly Dictionary<DockItem, DockFloatingWindows> s_byItem = new();

		/// <summary>The title row's height in logical px (DockFloatingFrame.xaml's first row).</summary>
		private const double TitleHeight = 32;
		// The gap between the slot's old spot and a window opened beside it, logical px.
		private const double BesideGap = 16;
		// A window with no slot spot to go by: this size, this far in from the owner's top-left, logical px.
		private const double FallbackWidth = 400;
		private const double FallbackHeight = 360;
		private const double FallbackInset = 48;

		private readonly Dictionary<DockItem, Window> _windows = new();
		// Items whose window we are closing ourselves, so its Closed is not taken for the user's Close.
		private readonly HashSet<DockItem> _closingOurselves = new();
		private Window? _owner;
		private bool _ownerClosed;

		// The floating windows' HWNDs, for the subclass, which hears messages by HWND.
		private readonly Dictionary<IntPtr, DockItem> _byHwnd = new();
		// One delegate for every subclassed window, kept in a field so the GC never collects what Windows calls.
		private readonly NativeMethods.SubclassProc _subclassProc;

		private DockGuideWindow? _guide;
		private DockDropArea? _guideArea; // the area the guide is showing over, or null while hidden
		private bool _guideLit;

		// A drag out in progress: its item, where the title bar is held (physical px from the window's top-left), and the
		// frame the item had before, which Esc (or docking again in the same sweep) puts back.
		private DockItem? _dragOut;
		private DockItem? _dragOutOpening;
		private int _grabX;
		private int _grabY;
		private DockItemBounds? _boundsBeforeDragOut;

		// Windows' own title-bar move of a floating window: whose, and whether it has moved yet (a click is not a move).
		private DockItem? _moveLoopItem;
		private bool _moveLoopMoved;

		/// <summary>Makes the manager; call <see cref="Attach"/> once the main window exists.</summary>
		public DockFloatingWindows()
		{
			_subclassProc = OnSubclassMessage;
		}

		/// <summary>
		/// Starts managing the layout's floating windows, owned by <paramref name="owner"/>. Items already floating (a
		/// restored layout) open as soon as the owner has shown. Call once, on the UI thread, after every item is added.
		/// </summary>
		public void Attach(Window owner, DockLayout layout)
		{
			if (_owner is not null) throw new InvalidOperationException("DockFloatingWindows is already attached.");
			_owner = owner;
			foreach (var item in layout.Items)
			{
				item.StateChanged += OnItemStateChanged;
				item.AvailabilityChanged += OnItemStateChanged;
				s_byItem[item] = this;
			}
			owner.Closed += (_, _) =>
			{
				_ownerClosed = true;
				EndDragOut();
				HideGuide();
				foreach (var item in new List<DockItem>(_windows.Keys)) CloseWindow(item);
				// Closed while the owner still exists: an owned window torn down with its owner can take the process down.
				_guide?.Close();
				_guide = null;
			};
			// Low priority: after the owner's first show, so the windows have a placed, visible owner.
			owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				foreach (var item in layout.Items) Sync(item);
			});
		}

		/// <summary>Gives every open floating window the owner's current light or dark theme. Call when the app's theme
		/// changes: each window is its own XAML tree and does not follow the owner by itself.</summary>
		public void ApplyOwnerTheme()
		{
			if (_owner?.Content is not FrameworkElement ownerRoot) return;
			foreach (var window in _windows.Values)
			{
				if (window.Content is FrameworkElement content) content.RequestedTheme = ownerRoot.ActualTheme;
			}
			_guide?.ApplyTheme(ownerRoot.ActualTheme);
		}

		private void OnItemStateChanged(object? sender, EventArgs e)
		{
			if (sender is DockItem item) Sync(item);
		}

		private void Sync(DockItem item)
		{
			// Unavailable (the app switched its feature off): the window closes but the item stays floating, so it comes back.
			bool want = item.IsFloating && item.IsAvailable && !_ownerClosed;
			bool have = _windows.ContainsKey(item);
			DockTrace.Write($"sync {item.Id}: state={item.State}, available={item.IsAvailable}, want={want}, have={have}, "
				+ $"drop area live={DockDropArea.For(item) is not null}, dragging out={_dragOut is not null}, in move loop={_moveLoopItem is not null}");
			if (want && !have) OpenWindow(item);
			else if (!want && have) CloseWindow(item);
		}

		private void OpenWindow(DockItem item)
		{
			if (_owner is null) return;

			DockTrace.Write($"open {item.Id}: begins");
			// The window shell has to be made in code (a Window cannot be declared inside another window's XAML); what it
			// shows is declared in DockFloatingFrame.xaml and the app's templates.
			var frame = new DockFloatingFrame(item);
			if (_owner.Content is FrameworkElement ownerRoot) frame.RequestedTheme = ownerRoot.ActualTheme;

			var window = new Window { Title = item.Title, Content = frame };
			window.ExtendsContentIntoTitleBar = true;
			window.SetTitleBar(frame.DragArea);

			var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
			var appWindow = window.AppWindow;
			appWindow.IsShownInSwitchers = false;
			if (appWindow.Presenter is OverlappedPresenter presenter)
			{
				presenter.IsMinimizable = false;
				presenter.IsMaximizable = false;
				presenter.IsResizable = true;
				presenter.IsAlwaysOnTop = false;
			}
			NativeMethods.SetOwner(hwnd, WinRT.Interop.WindowNative.GetWindowHandle(_owner));

			// Placed BEFORE the first show, so it never flashes at WinUI's default size.
			if (ReferenceEquals(item, _dragOutOpening))
			{
				PlaceUnderPointer(item, appWindow);
			}
			else if (OnScreen(item.FloatingBounds) is { } saved)
			{
				appWindow.MoveAndResize(new RectInt32(saved.X, saved.Y, saved.Width, saved.Height));
			}
			else
			{
				PlaceBesideSlot(item, appWindow);
			}

			// Hears Windows' own title-bar move, for the drag back (OnSubclassMessage).
			_byHwnd[hwnd] = item;
			NativeMethods.SetWindowSubclass(hwnd, _subclassProc, UIntPtr.Zero, UIntPtr.Zero);

			window.Closed += (_, _) => OnWindowClosed(item);
			_windows[item] = window;
			DockTrace.Write($"open {item.Id}: hwnd={hwnd:X}, guide exists={_guide is not null}");
			_guide ??= new DockGuideWindow(_owner); // made now, not mid-drag: see DockGuideWindow
			DockTrace.Write($"open {item.Id}: guide ready");
			window.Activate();
			DockTrace.Write($"open {item.Id}: activated");
			frame.Unloaded += (_, _) => DockTrace.Write($"frame {item.Id}: unloaded");

			frame.Loaded += (_, _) =>
			{
				DockTrace.Write($"frame {item.Id}: loaded");
				if (frame.XamlRoot is { RasterizationScale: > 0 } root)
				{
					frame.SetCaptionInset(appWindow.TitleBar.RightInset / root.RasterizationScale);
				}
			};
			// Hooked only now: the placing above is ours, not the user's, and is not saved.
			appWindow.Changed += (sender, e) =>
			{
				if (!(e.DidPositionChange || e.DidSizeChange) || !_windows.ContainsKey(item)) return;
				item.FloatingBounds = new DockItemBounds(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
			};
		}

		// A saved frame whose title band still touches a connected screen, or null.
		private static DockItemBounds? OnScreen(DockItemBounds? bounds)
		{
			if (bounds is not { Width: > 0, Height: > 0 } b) return null;
			var titleBand = new RectInt32(b.X, b.Y, b.Width, (int)TitleHeight);
			return DisplayArea.GetFromRect(titleBand, DisplayAreaFallback.None) is null ? null : b;
		}

		// The default spot: beside the slot's last spot, its client area the slot's size plus the title row.
		private void PlaceBesideSlot(DockItem item, AppWindow appWindow)
		{
			if (_owner is null) return;
			var ownerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_owner);
			var origin = new NativeMethods.POINT();
			if (!NativeMethods.ClientToScreen(ownerHwnd, ref origin)) return;

			if (!SizeFromSlot(item, appWindow, out var slot, out var scale))
			{
				appWindow.Move(new PointInt32(origin.X + Px(FallbackInset, scale), origin.Y + Px(FallbackInset, scale)));
				return;
			}

			// The title row sits where the slot's top was, so the part itself lands level with where it came from.
			int top = origin.Y + Px(slot.Top - TitleHeight, scale);
			int beside = origin.X + Px(slot.Right + BesideGap, scale);
			int over = origin.X + Px(slot.Left, scale);
			var work = DisplayArea.GetFromPoint(new PointInt32(over, top), DisplayAreaFallback.Nearest).WorkArea;
			int left = beside + appWindow.Size.Width <= work.X + work.Width ? beside : over;
			top = Math.Clamp(top, work.Y, Math.Max(work.Y, work.Y + work.Height - appWindow.Size.Height));
			appWindow.Move(new PointInt32(left, top));
		}

		// Sizes the window to the slot's last spot plus the title row; false (and the fallback size) with no spot to go by.
		private bool SizeFromSlot(DockItem item, AppWindow appWindow, out Windows.Foundation.Rect slot, out double scale)
		{
			if (!DockSlot.TryGetLastBounds(item.Id, out slot, out scale) || slot.Width <= 0)
			{
				scale = (_owner?.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;
				appWindow.ResizeClient(new SizeInt32(Px(FallbackWidth, scale), Px(FallbackHeight, scale)));
				return false;
			}
			appWindow.ResizeClient(new SizeInt32(Px(slot.Width, scale), Px(slot.Height + TitleHeight, scale)));
			return true;
		}

		// A drag out: the size it last floated at (else the slot's), the title bar held under the pointer at the spot the
		// row was held, kept clear of the Dock and Close buttons.
		private void PlaceUnderPointer(DockItem item, AppWindow appWindow)
		{
			var scale = (_owner?.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;
			if (_boundsBeforeDragOut is { Width: > 0, Height: > 0 } last)
			{
				appWindow.Resize(new SizeInt32(last.Width, last.Height));
			}
			else
			{
				SizeFromSlot(item, appWindow, out _, out scale);
			}
			var width = appWindow.Size.Width;
			var edge = Px(8, scale);
			var buttons = Px(2 * 46, scale);
			_grabX = Math.Clamp(_grabX, edge, Math.Max(edge, width - buttons - edge));
			_grabY = Px(TitleHeight / 2, scale);
			NativeMethods.GetCursorPos(out var p);
			appWindow.Move(new PointInt32(p.X - _grabX, p.Y - _grabY));
		}

		private static int Px(double logical, double scale) => (int)Math.Round(logical * scale);

		// -- DRAG OUT --

		/// <summary>Starts a drag out of a docked item (DockDragHandle calls this once the press has moved far enough).
		/// <paramref name="grabX"/> is where along its row the pointer took hold, physical px.</summary>
		internal static void TryBeginDragOut(DockItem item, int grabX)
		{
			if (s_byItem.TryGetValue(item, out var manager)) manager.BeginDragOut(item, grabX);
		}

		private void BeginDragOut(DockItem item, int grabX)
		{
			if (_owner is null || _ownerClosed || _dragOut is not null || !item.IsDocked) return;
			_boundsBeforeDragOut = item.FloatingBounds;
			_grabX = grabX;
			_dragOutOpening = item;
			item.Float(); // opens the window under the pointer (OpenWindow, PlaceUnderPointer)
			_dragOutOpening = null;
			if (!_windows.ContainsKey(item)) return; // not available now: it stays floating with no window, as Float does
			_dragOut = item;
			CompositionTarget.Rendering += OnDragOutFrame;
		}

		// Every frame of a drag out: Esc puts the item back, the button coming up ends it (docking if on the guide), and
		// otherwise the window follows the cursor.
		private void OnDragOutFrame(object? sender, object e)
		{
			if (_dragOut is not { } item || !_windows.TryGetValue(item, out var window))
			{
				EndDragOut();
				HideGuide();
				return;
			}
			NativeMethods.GetCursorPos(out var p);
			bool cancel = NativeMethods.IsDown(NativeMethods.VK_ESCAPE);
			if (cancel || !NativeMethods.IsPrimaryButtonDown())
			{
				bool dock = cancel || _guideLit;
				EndDragOut();
				HideGuide();
				if (dock)
				{
					var before = _boundsBeforeDragOut;
					item.Dock();
					item.FloatingBounds = before; // this float never happened, as far as the next one is concerned
				}
				return;
			}
			window.AppWindow.Move(new PointInt32(p.X - _grabX, p.Y - _grabY));
			UpdateGuide(item, p);
		}

		private void EndDragOut()
		{
			if (_dragOut is null) return;
			_dragOut = null;
			CompositionTarget.Rendering -= OnDragOutFrame;
		}

		// -- DRAG BACK: Windows' own title-bar move, heard through the subclass --

		private IntPtr OnSubclassMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData)
		{
			// WM_ACTIVATE, WM_CLOSE, WM_DESTROY, WM_NCDESTROY, WM_CAPTURECHANGED, WM_ENTERSIZEMOVE, WM_EXITSIZEMOVE.
			if (msg is 0x0006 or 0x0010 or 0x0002 or 0x0082 or 0x0215 or 0x0231 or 0x0232)
			{
				DockTrace.Write($"message {msg:X4} to {hWnd:X}, wParam={wParam:X}");
			}
			switch (msg)
			{
				case NativeMethods.WM_ENTERSIZEMOVE:
					// Also starts for a resize; only a WM_MOVING makes it a move.
					_moveLoopItem = _byHwnd.TryGetValue(hWnd, out var item) ? item : null;
					_moveLoopMoved = false;
					break;
				case NativeMethods.WM_MOVING:
					if (_moveLoopItem is { } moving && _byHwnd.TryGetValue(hWnd, out var mover) && ReferenceEquals(mover, moving))
					{
						_moveLoopMoved = true;
						NativeMethods.GetCursorPos(out var p);
						UpdateGuide(moving, p);
					}
					break;
				case NativeMethods.WM_EXITSIZEMOVE:
					if (_moveLoopItem is { } moved)
					{
						// Esc during Windows' move puts the window back and ends the loop: never a drop.
						bool dock = _moveLoopMoved && _guideLit && !NativeMethods.IsDown(NativeMethods.VK_ESCAPE);
						_moveLoopItem = null;
						HideGuide();
						// After the move loop has fully unwound: docking closes this very window.
						if (dock) _owner?.DispatcherQueue.TryEnqueue(() => moved.Dock());
					}
					break;
				case WM_NCDESTROY:
					NativeMethods.RemoveWindowSubclass(hWnd, _subclassProc, UIntPtr.Zero);
					_byHwnd.Remove(hWnd);
					break;
			}
			return NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);
		}

		private const uint WM_NCDESTROY = 0x0082;

		// -- THE GUIDE --

		// Shows the guide while the cursor (physical px) is over the item's drop area, lit while it is on the guide, with
		// the landing preview while lit. Hidden anywhere else, with Ctrl held, or with no live drop area.
		private void UpdateGuide(DockItem item, NativeMethods.POINT p)
		{
			var area = NativeMethods.IsDown(NativeMethods.VK_CONTROL) ? null : DockDropArea.For(item);
			if (area is null || _guide is null || _owner is null || area.XamlRoot is not { } root)
			{
				HideGuide();
				return;
			}
			var origin = new NativeMethods.POINT();
			if (!NativeMethods.ClientToScreen(WinRT.Interop.WindowNative.GetWindowHandle(_owner), ref origin))
			{
				HideGuide();
				return;
			}
			var scale = root.RasterizationScale;
			var bounds = area.BoundsInWindow;
			var left = origin.X + Px(bounds.Left, scale);
			var top = origin.Y + Px(bounds.Top, scale);
			if (p.X < left || p.Y < top || p.X >= left + Px(bounds.Width, scale) || p.Y >= top + Px(bounds.Height, scale))
			{
				HideGuide();
				return;
			}

			var landing = area.LandingInWindow;
			var centre = new PointInt32(origin.X + Px(landing.Left + landing.Width / 2, scale),
			                            origin.Y + Px(landing.Top + landing.Height / 2, scale));
			var half = Px(DockGuide.Size / 2, scale);
			bool lit = Math.Abs(p.X - centre.X) <= half && Math.Abs(p.Y - centre.Y) <= half;

			if (_guideArea is not null && !ReferenceEquals(_guideArea, area)) _guideArea.ShowPreview(false);
			_guide.Show(centre, scale, lit);
			if (lit != _guideLit || !ReferenceEquals(_guideArea, area)) area.ShowPreview(lit);
			_guideArea = area;
			_guideLit = lit;
		}

		private void HideGuide()
		{
			_guide?.Hide();
			_guideArea?.ShowPreview(false);
			_guideArea = null;
			_guideLit = false;
		}

		private void OnWindowClosed(DockItem item)
		{
			DockTrace.Write($"window {item.Id}: Closed, by us={_closingOurselves.Contains(item)}, owner closed={_ownerClosed}");
			_windows.Remove(item);
			if (_closingOurselves.Remove(item) || _ownerClosed) return;
			// The user closed the window: the item hides, and the app's menu brings it back.
			item.Hide();
		}

		private void CloseWindow(DockItem item)
		{
			if (!_windows.TryGetValue(item, out var window)) return;
			_closingOurselves.Add(item);
			// Closing the foreground window hands activation to whatever Windows picks next, which can be another app.
			// Give it back to the owner first, so the app stays in front.
			if (_owner is not null && !_ownerClosed
				&& NativeMethods.GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(window))
			{
				DockTrace.Write($"close {item.Id}: it is in front, activating the owner");
				_owner.Activate();
				DockTrace.Write($"close {item.Id}: owner activated");
			}
			DockTrace.Write($"close {item.Id}: calling Close");
			window.Close();
			DockTrace.Write($"close {item.Id}: Close returned");
		}
	}
}
