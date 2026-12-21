using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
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
	/// </remarks>
	public sealed class DockFloatingWindows
	{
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
			}
			owner.Closed += (_, _) =>
			{
				_ownerClosed = true;
				foreach (var item in new List<DockItem>(_windows.Keys)) CloseWindow(item);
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
			if (want && !have) OpenWindow(item);
			else if (!want && have) CloseWindow(item);
		}

		private void OpenWindow(DockItem item)
		{
			if (_owner is null) return;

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
			if (OnScreen(item.FloatingBounds) is { } saved)
			{
				appWindow.MoveAndResize(new RectInt32(saved.X, saved.Y, saved.Width, saved.Height));
			}
			else
			{
				PlaceBesideSlot(item, appWindow);
			}

			window.Closed += (_, _) => OnWindowClosed(item);
			_windows[item] = window;
			window.Activate();

			frame.Loaded += (_, _) =>
			{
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

			if (!DockSlot.TryGetLastBounds(item.Id, out var slot, out var scale) || slot.Width <= 0)
			{
				scale = (_owner.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;
				appWindow.ResizeClient(new SizeInt32(Px(FallbackWidth, scale), Px(FallbackHeight, scale)));
				appWindow.Move(new PointInt32(origin.X + Px(FallbackInset, scale), origin.Y + Px(FallbackInset, scale)));
				return;
			}

			var clientWidth = Px(slot.Width, scale);
			var clientHeight = Px(slot.Height + TitleHeight, scale);
			appWindow.ResizeClient(new SizeInt32(clientWidth, clientHeight));

			// The title row sits where the slot's top was, so the part itself lands level with where it came from.
			int top = origin.Y + Px(slot.Top - TitleHeight, scale);
			int beside = origin.X + Px(slot.Right + BesideGap, scale);
			int over = origin.X + Px(slot.Left, scale);
			var work = DisplayArea.GetFromPoint(new PointInt32(over, top), DisplayAreaFallback.Nearest).WorkArea;
			int left = beside + appWindow.Size.Width <= work.X + work.Width ? beside : over;
			top = Math.Clamp(top, work.Y, Math.Max(work.Y, work.Y + work.Height - appWindow.Size.Height));
			appWindow.Move(new PointInt32(left, top));
		}

		private static int Px(double logical, double scale) => (int)Math.Round(logical * scale);

		private void OnWindowClosed(DockItem item)
		{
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
				_owner.Activate();
			}
			window.Close();
		}
	}
}
