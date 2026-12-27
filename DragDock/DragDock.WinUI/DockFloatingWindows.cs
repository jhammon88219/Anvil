using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace DragDock.WinUI
{
	/// <summary>
	/// Shows one floating window for every item of a <see cref="DockLayout"/> that is floating, and none for the rest.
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
	/// item has no window showing, its state untouched). Float shows the window, Dock or Hide takes it away, and the
	/// user's Close on the window HIDES the item (the app's menu shows it again). The window's frame is written to the
	/// item (<see cref="DockItem.FloatingBounds"/>) as the user moves or sizes it, so the layout's save point covers it.
	/// </para>
	/// <para>
	/// MADE AHEAD, USED ONCE (2026-12-26): a window and its content take half a second or more to build, and building them
	/// once the pull had begun left the user dragging an empty frame. So a docked item with a drag handle gets its window
	/// made in the background (<see cref="Prepare"/>), content loaded, and hidden; pulling the item out only places and
	/// shows it. Docking or hiding CLOSES it, and a fresh one is made ahead for the next time. Important: never keep a window that has
	/// been used, hidden: WinUI goes on replaying the last pointer position it heard there, and all of an app's windows share one
	/// mouse, so hover came and went all over the main window and a drag there jumped (Anvil's docs/bugs.md, U22 to U24). The floating view therefore EXISTS WHILE
	/// THE ITEM IS DOCKED, beside the docked view. An app's view must follow its view model at all times, not read it
	/// once on loading.
	/// </para>
	/// <para>
	/// WHERE IT OPENS: at its saved frame if that is still on a screen. Otherwise beside where it was docked, the same
	/// size as it was there plus the title row, so it reads as the part lifting out; over that spot if there is no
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
	/// DRAG BACK: a floating window is dragged by its title bar, which is Windows' own move. A subclass on the window hears it
	/// start, move and end. While the pointer is over the <see cref="DockHost"/> the dock guides show (<see cref="DockGuides"/>, above
	/// the window): five round the middle of the section under the pointer and one at each edge, as in Visual Studio. On a guide it
	/// lights and the host shows the landing spot. Letting go ON a guide docks the item there; anywhere else the window just moved.
	/// Ctrl held = no guides. They work during a drag out too, so one sweep moves a section to another place.
	/// </para>
	/// <para>
	/// IN USE (<see cref="DockLayout.InUse"/>): a floating window that comes to the front makes its item the one in use, and its edge
	/// turns the accent color, as the outline does around a docked section (<see cref="DockHost"/>).
	/// </para>
	/// </remarks>
	public sealed class DockFloatingWindows
	{
		// Which instance runs each item's windows, for DockDragHandle, which only knows its item.
		private static readonly Dictionary<DockItem, DockFloatingWindows> s_byItem = new();
		// Items whose drag handle has appeared, kept for a handle that appears before Attach.
		private static readonly HashSet<DockItem> s_prepareAsked = new();

		// Where a window loads its content unseen, physical px.
		private const int OffScreenSpot = -32000;

		/// <summary>The title row's height in logical px (DockFloatingFrame.xaml's first row).</summary>
		private const double TitleHeight = 32;
		// The gap between where the item was docked and a window opened beside it, logical px.
		private const double BesideGap = 16;
		// A window with no docked spot to go by: this size, this far in from the owner's top-left, logical px.
		private const double FallbackWidth = 400;
		private const double FallbackHeight = 360;
		private const double FallbackInset = 48;

		private readonly Dictionary<DockItem, Window> _windows = new();
		// The items whose window is showing. A window in _windows but not here is made and waiting, hidden.
		private readonly HashSet<DockItem> _shown = new();
		// Used and hidden, about to close (HideWindow).
		private readonly HashSet<Window> _leaving = new();
		private Window? _owner;
		private DockHost? _host;
		private DockLayout? _layout;
		private bool _ownerClosed;

		// The floating windows' HWNDs, for the subclass, which hears messages by HWND.
		private readonly Dictionary<IntPtr, DockItem> _byHwnd = new();
		// One delegate for every subclassed window, kept in a field so the GC never collects what Windows calls.
		private readonly NativeMethods.SubclassProc _subclassProc;

		private DockGuides? _guides;

		// Tells when the user picks another accent color in Windows.
		private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();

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
		/// <paramref name="host"/> is the place in the owner where items dock.
		/// </summary>
		public void Attach(Window owner, DockLayout layout, DockHost host)
		{
			if (_owner is not null) throw new InvalidOperationException("DockFloatingWindows is already attached.");
			_owner = owner;
			_host = host;
			_layout = layout;
			_guides = new DockGuides(owner, host);
			foreach (var item in layout.Items)
			{
				item.StateChanged += OnItemStateChanged;
				item.AvailabilityChanged += OnItemStateChanged;
				item.FloatingBoundsChanged += OnItemFloatingBoundsChanged;
				s_byItem[item] = this;
			}
			layout.InUseChanged += (_, _) => ShowInUse();
			_uiSettings.ColorValuesChanged += OnSystemColorsChanged;
			owner.Closed += (_, _) =>
			{
				_ownerClosed = true;
				_uiSettings.ColorValuesChanged -= OnSystemColorsChanged;
				EndDragOut();
				_guides.Hide();
				foreach (var window in _windows.Values.Concat(_leaving).ToList()) window.Close();
				// Closed while the owner still exists: an owned window torn down with its owner can take the process down.
				_guides.Close();
			};
			// Low priority: after the owner's first show, so the windows have a placed, visible owner.
			owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				foreach (var item in layout.Items)
				{
					Sync(item);
					if (s_prepareAsked.Contains(item)) PrepareSoon(item);
				}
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
			_guides?.ApplyTheme(ownerRoot.ActualTheme);
		}

		// Raised on a thread of Windows' own. Low priority: after XAML has given its accent brushes the new color.
		private void OnSystemColorsChanged(Windows.UI.ViewManagement.UISettings sender, object args) =>
			_owner?.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ShowInUse);

		// The accent edge on the window of the item in use, Windows' own on the rest.
		private void ShowInUse()
		{
			if (_ownerClosed) return;
			foreach (var (item, window) in _windows)
			{
				var inUse = ReferenceEquals(item, _layout?.InUse);
				NativeMethods.SetEdgeColor(WinRT.Interop.WindowNative.GetWindowHandle(window), inUse ? (window.Content as DockFloatingFrame)?.AccentColor : null);
			}
		}

		private void OnItemStateChanged(object? sender, EventArgs e)
		{
			if (sender is not DockItem item) return;
			Sync(item);
			if (s_prepareAsked.Contains(item)) PrepareSoon(item); // its feature may have just been switched on
		}

		// The item whose frame is being written from its own window (the user moved it), or null.
		private DockItem? _reportingBounds;

		// Another layout was loaded while the item floats in both: its window goes where the new one has it.
		private void OnItemFloatingBoundsChanged(object? sender, EventArgs e)
		{
			if (sender is not DockItem item || ReferenceEquals(item, _reportingBounds)) return;
			if (!_shown.Contains(item) || !_windows.TryGetValue(item, out var window)) return;
			if (OnScreen(item.FloatingBounds) is { } to) window.AppWindow.MoveAndResize(new RectInt32(to.X, to.Y, to.Width, to.Height));
		}

		private void Sync(DockItem item)
		{
			// Unavailable (the app switched its feature off): the window hides but the item stays floating, so it comes back.
			bool want = item.IsFloating && item.IsAvailable && !_ownerClosed;
			bool shown = _shown.Contains(item);
			DockTrace.Write($"sync {item.Id}: state={item.State}, available={item.IsAvailable}, want={want}, shown={shown}, "
				+ $"made={_windows.ContainsKey(item)}, in move loop={_moveLoopItem is not null}");
			if (want && !shown) ShowWindow(item);
			else if (!want && shown) HideWindow(item);
		}

		// -- MADE AHEAD: see the remarks --

		/// <summary>Asks for a docked item's window to be made ahead, hidden, so a drag out has it at once (DockDragHandle
		/// calls this when its row appears). Does nothing if it is already made.</summary>
		internal static void Prepare(DockItem item)
		{
			s_prepareAsked.Add(item);
			if (s_byItem.TryGetValue(item, out var manager)) manager.PrepareSoon(item);
		}

		// In later turns of the dispatcher, so input and drawing get in between the guides' window and the item's.
		private void PrepareSoon(DockItem item)
		{
			// Not for a feature that is off: its window may never be wanted, and costs half a second to build.
			if (_owner is null || !item.IsAvailable || _windows.ContainsKey(item)) return;
			_owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				if (_ownerClosed) return;
				_guides!.Prepare();
				_owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => LoadHidden(item));
			});
		}

		// A window's content loads only once the window shows, so it shows off screen, without taking focus, then hides.
		private void LoadHidden(DockItem item)
		{
			if (_ownerClosed || _windows.ContainsKey(item)) return;
			var window = MakeWindow(item);
			var size = item.FloatingBounds is { Width: > 0, Height: > 0 } last
				? new SizeInt32(last.Width, last.Height)
				: window.AppWindow.Size;
			window.AppWindow.MoveAndResize(new RectInt32(OffScreenSpot, OffScreenSpot, size.Width, size.Height));
			((FrameworkElement)window.Content).Loaded += (_, _) =>
			{
				DockTrace.Write($"prepare {item.Id}: content loaded");
				// Unless a drag or Float took the window in the meantime.
				_owner?.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
				{
					if (!_ownerClosed && IsWindowOf(item, window) && !_shown.Contains(item)) window.AppWindow.Hide();
				});
			};
			window.AppWindow.Show(false);
		}

		private void ShowWindow(DockItem item)
		{
			if (_owner is null) return;
			DockTrace.Write($"show {item.Id}: begins, made ahead={_windows.ContainsKey(item)}");
			if (!_windows.TryGetValue(item, out var window)) window = MakeWindow(item);
			var appWindow = window.AppWindow;

			// Placed BEFORE it shows, so it never flashes at its old or default spot.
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
				PlaceBesideDocked(item, appWindow);
			}

			_guides!.Prepare(); // now, not mid-drag: see DockGuidesWindow
			_shown.Add(item); // only now: the placing above is ours, not the user's, and is not saved
			var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
			NativeMethods.SetCloaked(hwnd, true); // until drawn: a window just shown is blank for a few frames
			appWindow.Show(true);
			window.Activate();
			ShowInUse(); // it may have been in use already, docked
			SetCaptionInset(window);
			RevealWhenDrawn(item, window, hwnd);
			DockTrace.Write($"show {item.Id}: shown");
		}

		// Lifts the cloak once the content's drawing has reached the screen compositor.
		private static async void RevealWhenDrawn(DockItem item, Window window, IntPtr hwnd)
		{
			try
			{
				window.Content.UpdateLayout();
				await ElementCompositionPreview.GetElementVisual(window.Content).Compositor.RequestCommitAsync();
			}
			catch (Exception e)
			{
				DockTrace.Write($"show {item.Id}: waiting for the drawing failed, {e.Message}");
			}
			finally
			{
				NativeMethods.SetCloaked(hwnd, false); // always: a window left cloaked could never be seen
				DockTrace.Write($"show {item.Id}: revealed");
			}
		}

		private static void SetCaptionInset(Window window)
		{
			if (window.Content is DockFloatingFrame { XamlRoot.RasterizationScale: > 0 } frame && window.AppWindow.TitleBar.RightInset > 0)
			{
				frame.SetCaptionInset(window.AppWindow.TitleBar.RightInset / frame.XamlRoot.RasterizationScale);
			}
		}

		// Makes the item's window, not yet shown or placed. It lives until it has been shown and put away, or the owner closes.
		private Window MakeWindow(DockItem item)
		{
			DockTrace.Write($"make {item.Id}: begins");
			// The window shell has to be made in code (a Window cannot be declared inside another window's XAML); what it
			// shows is declared in DockFloatingFrame.xaml and the app's templates.
			var frame = new DockFloatingFrame(item, _host!);
			if (_owner!.Content is FrameworkElement ownerRoot) frame.RequestedTheme = ownerRoot.ActualTheme;

			var window = new Window { Title = $"{item.Group} {item.Title}".Trim(), Content = frame };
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

			// Hears Windows' own title-bar move, for the drag back (OnSubclassMessage).
			_byHwnd[hwnd] = item;
			NativeMethods.SetWindowSubclass(hwnd, _subclassProc, UIntPtr.Zero, UIntPtr.Zero);

			// The user's Close HIDES the item (the app's menu brings it back), which closes the window in turn (HideWindow).
			appWindow.Closing += (_, e) =>
			{
				if (_ownerClosed) return;
				e.Cancel = true;
				item.Hide();
			};
			window.Closed += (_, _) =>
			{
				_leaving.Remove(window);
				if (!IsWindowOf(item, window)) return; // the item has a newer one
				_windows.Remove(item);
				_shown.Remove(item);
			};
			_windows[item] = window;
			window.Activated += (_, e) =>
			{
				// Not while it loads unseen, nor on its way out.
				if (e.WindowActivationState != WindowActivationState.Deactivated && IsWindowOf(item, window) && _shown.Contains(item) && !_ownerClosed) _layout!.Use(item);
			};
			frame.ActualThemeChanged += (_, _) => ShowInUse();

			frame.Unloaded += (_, _) => DockTrace.Write($"frame {item.Id}: unloaded");
			frame.Loaded += (_, _) =>
			{
				DockTrace.Write($"frame {item.Id}: loaded");
				SetCaptionInset(window);
			};
			// The user's moves and sizes are saved; ours, while the window is hidden or being placed, are not.
			appWindow.Changed += (sender, e) =>
			{
				if (!(e.DidPositionChange || e.DidSizeChange) || !IsWindowOf(item, window) || !_shown.Contains(item)) return;
				_reportingBounds = item;
				item.FloatingBounds = new DockItemBounds(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height);
				_reportingBounds = null;
			};
			DockTrace.Write($"make {item.Id}: made, hwnd={hwnd:X}");
			return window;
		}

		private bool IsWindowOf(DockItem item, Window window) => _windows.TryGetValue(item, out var current) && ReferenceEquals(current, window);

		// A saved frame whose title band still touches a connected screen, or null.
		private static DockItemBounds? OnScreen(DockItemBounds? bounds)
		{
			if (bounds is not { Width: > 0, Height: > 0 } b) return null;
			var titleBand = new RectInt32(b.X, b.Y, b.Width, (int)TitleHeight);
			return DisplayArea.GetFromRect(titleBand, DisplayAreaFallback.None) is null ? null : b;
		}

		// The default spot: beside where it was docked, its client area that size plus the title row.
		private void PlaceBesideDocked(DockItem item, AppWindow appWindow)
		{
			if (_owner is null) return;
			var ownerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_owner);
			var origin = new NativeMethods.POINT();
			if (!NativeMethods.ClientToScreen(ownerHwnd, ref origin)) return;

			if (!SizeFromDocked(item, appWindow, out var docked, out var scale))
			{
				appWindow.Move(new PointInt32(origin.X + Px(FallbackInset, scale), origin.Y + Px(FallbackInset, scale)));
				return;
			}

			// The title row sits above where the view's top was, so the part itself lands level with where it came from.
			int top = origin.Y + Px(docked.Top - TitleHeight, scale);
			int beside = origin.X + Px(docked.Right + BesideGap, scale);
			int over = origin.X + Px(docked.Left, scale);
			var work = DisplayArea.GetFromPoint(new PointInt32(over, top), DisplayAreaFallback.Nearest).WorkArea;
			int left = beside + appWindow.Size.Width <= work.X + work.Width ? beside : over;
			top = Math.Clamp(top, work.Y, Math.Max(work.Y, work.Y + work.Height - appWindow.Size.Height));
			appWindow.Move(new PointInt32(left, top));
		}

		// Sizes the window to the docked view's last size plus the title row; false (and the fallback size) with none to go by.
		private bool SizeFromDocked(DockItem item, AppWindow appWindow, out Windows.Foundation.Rect docked, out double scale)
		{
			if (!_host!.TryGetLastBounds(item.Id, out docked, out scale) || docked.Width <= 0)
			{
				appWindow.ResizeClient(new SizeInt32(Px(FallbackWidth, scale), Px(FallbackHeight, scale)));
				return false;
			}
			appWindow.ResizeClient(new SizeInt32(Px(docked.Width, scale), Px(docked.Height + TitleHeight, scale)));
			return true;
		}

		// A drag out: the size it last floated at (else the size it was docked at), the title bar held under the pointer at the spot the
		// row was held, kept clear of the title row's buttons.
		private void PlaceUnderPointer(DockItem item, AppWindow appWindow)
		{
			var scale = (_owner?.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;
			if (_boundsBeforeDragOut is { Width: > 0, Height: > 0 } last)
			{
				appWindow.Resize(new SizeInt32(last.Width, last.Height));
			}
			else
			{
				SizeFromDocked(item, appWindow, out _, out scale);
			}
			var width = appWindow.Size.Width;
			var edge = Px(8, scale);
			var buttons = Px((DockTemplates.ForTitleButtons(item) is null ? 2 : 3) * 46, scale);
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
			item.Float(); // shows the window under the pointer (ShowWindow, PlaceUnderPointer)
			_dragOutOpening = null;
			if (!_shown.Contains(item)) return; // not available now: it stays floating with no window, as Float does
			_dragOut = item;
			CompositionTarget.Rendering += OnDragOutFrame;
		}

		// Every frame of a drag out: Esc puts the item back, the button coming up ends it (docking if on a guide), and
		// otherwise the window follows the cursor.
		private void OnDragOutFrame(object? sender, object e)
		{
			if (_dragOut is not { } item || !_shown.Contains(item) || !_windows.TryGetValue(item, out var window))
			{
				EndDragOut();
				_guides!.Hide();
				return;
			}
			NativeMethods.GetCursorPos(out var p);
			bool cancel = NativeMethods.IsDown(NativeMethods.VK_ESCAPE);
			if (cancel || !NativeMethods.IsPrimaryButtonDown())
			{
				var target = _guides!.Target;
				EndDragOut();
				_guides.Hide();
				if (cancel) item.Dock(); // its place is still its own
				else if (target is not { } to || !_layout!.Dock(item, to)) return;
				item.FloatingBounds = _boundsBeforeDragOut; // this float never happened, as far as the next one is concerned
				return;
			}
			window.AppWindow.Move(new PointInt32(p.X - _grabX, p.Y - _grabY));
			_guides!.Update(item, p);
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
						_guides!.Update(moving, p);
					}
					break;
				case NativeMethods.WM_EXITSIZEMOVE:
					if (_moveLoopItem is { } moved)
					{
						// Esc during Windows' move puts the window back and ends the loop: never a drop.
						var target = _moveLoopMoved && !NativeMethods.IsDown(NativeMethods.VK_ESCAPE) ? _guides!.Target : null;
						_moveLoopItem = null;
						_guides!.Hide();
						// After the move loop has fully unwound: docking hides this very window.
						if (target is { } to) _owner?.DispatcherQueue.TryEnqueue(() => _layout!.Dock(moved, to));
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

		// Hidden at once, then closed for good: see MADE AHEAD, USED ONCE in the remarks.
		private void HideWindow(DockItem item)
		{
			if (!_shown.Remove(item) || !_windows.TryGetValue(item, out var window)) return;
			// Hiding the foreground window hands activation to whatever Windows picks next, which can be another app.
			// Give it back to the owner first, so the app stays in front.
			if (_owner is not null && !_ownerClosed
				&& NativeMethods.GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(window))
			{
				_owner.Activate();
			}
			window.AppWindow.Hide();
			_windows.Remove(item);
			_leaving.Add(window);
			// In a later turn: this can be running inside the window's own click or Close.
			window.DispatcherQueue.TryEnqueue(() =>
			{
				if (_leaving.Remove(window)) window.Close();
			});
			DockTrace.Write($"hide {item.Id}: hidden, closing");
		}
	}
}
