using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using System.Runtime.InteropServices;

namespace DragDock.WinUI
{
	/// <summary>
	/// Shows a floating window for every <see cref="DockFloat"/> of a <see cref="DockLayout"/> with an item that shows: one item,
	/// several as tabs, or several beside each other.
	/// The app makes one, adds every item to its layout, then calls <see cref="Attach"/> once its main window exists.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE WINDOWS: real top-level windows OWNED by the main window, so one can go to another monitor, it always stacks
	/// above the main window, and it minimizes and restores with it. NO taskbar or Alt-Tab entry (Visual Studio's floating
	/// tool windows behave the same): an owned window gets no taskbar button, and IsShownInSwitchers is off. For the same
	/// reason there is no minimize button (nothing to restore it from). Never topmost over other apps.
	/// </para>
	/// <para>
	/// THE LAYOUT DECIDES: the item's state, and which items share a window (<see cref="DockLayout.Floats"/>), are the only truth (with <see cref="DockItem.IsAvailable"/>: an unavailable
	/// item has no window showing, its state untouched). Float shows the window, Dock or Hide takes it away, and the
	/// user's Close on the window HIDES the item in front, or all of them if they sit beside each other (the app's menu shows them again). The window's frame is written to its
	/// items (<see cref="DockItem.FloatingBounds"/>) as the user moves or sizes it, so the layout's save point covers it.
	/// </para>
	/// <para>
	/// MADE AHEAD, USED ONCE: a window and its content take half a second or more to build, and building them
	/// once the pull had begun left the user dragging an empty frame. So a docked item with a drag handle gets its window
	/// made in the background (<see cref="Prepare"/>), content loaded, and hidden; pulling the item out only places and
	/// shows it. Docking or hiding CLOSES it, and a fresh one is made ahead for the next time. Important: never keep a window that has
	/// been used, hidden: WinUI goes on replaying the last pointer position it heard there, and all of an app's windows share one
	/// mouse, so hover comes and goes all over the main window and a drag there jumps. The floating view therefore EXISTS WHILE
	/// THE ITEM IS DOCKED, beside the docked view. An app's view must follow its view model at all times, not read it
	/// once on loading.
	/// </para>
	/// <para>
	/// WHERE IT OPENS: at the saved frame of the item in front if that is still on a screen (a step aside if another floating window is
	/// exactly there, as when a tab floats out of one). Otherwise beside where it was docked, the same
	/// size as it was there plus the title row, so it reads as the part lifting out; over that spot if there is no
	/// room beside it.
	/// </para>
	/// <para>
	/// Important: CLOSED WITH THE OWNER: when the main window closes, every floating window closes too WITHOUT changing its
	/// item, so the saved layout still says floating and the window comes back next session.
	/// </para>
	/// <para>
	/// DRAG OUT (<see cref="DockDragHandle"/>), of a docked group, a docked tab, or a part of a floating window: it floats with its window's title bar under the pointer, and OUR loop
	/// moves the window with the cursor every frame until the button comes up (WinUI cannot hand a press in its content to
	/// Windows' own title-bar move). Esc puts it back where it was.
	/// </para>
	/// <para>
	/// DRAG BACK: a floating window is dragged by its title bar, which is Windows' own move. A subclass on the window hears it
	/// start, move and end. While the pointer is over the <see cref="DockHost"/> the dock guides show (<see cref="DockGuides"/>, above
	/// the window): five round the middle of the section under the pointer and one at each edge, as in Visual Studio. ANOTHER FLOATING
	/// WINDOW under the pointer shows guides too, and takes the section in. On a guide it
	/// lights and the host shows the landing spot. Letting go ON a guide docks all the window holds there; anywhere else the window just moved.
	/// Ctrl held = no guides. They work during a drag out too, so one sweep moves a section to another place.
	/// </para>
	/// <para>
	/// FILLING THE MONITOR: a double-click on the title does it, and another puts the window back. Not Windows' own maximize, which brings
	/// buttons with it that such a window has no use for: the window is given the size of the room above the taskbar, and
	/// <see cref="DockFloatingWindow.FilledFrom"/> keeps the old one. Dragging it by the title gives it its old size again under the pointer.
	/// </para>
	/// <para>
	/// IN USE (<see cref="DockLayout.InUse"/>): a floating window that comes to the front makes its item the one in use, and its edge
	/// turns the accent color, as the outline does around a docked section (<see cref="DockHost"/>).
	/// </para>
	/// </remarks>
	public sealed class DockFloatingWindows
	{
		// Which instance runs each item's windows, for DockDragHandle, which only knows its item. Until its main window closes (LetGo).
		private static readonly Dictionary<DockItem, DockFloatingWindows> s_byItem = new();
		// Items whose drag handle has appeared, kept for a handle that appears before Attach. Weak: an app may never call Attach, and then
		// nothing would take them out.
		private static readonly ConditionalWeakTable<DockItem, object> s_prepareAsked = new();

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

		// Made ahead with the item's view in it, and never shown yet.
		private readonly Dictionary<DockItem, DockFloatingWindow> _ready = new();
		private readonly List<DockFloatingWindow> _showing = new();
		// Used and hidden, about to close (HideWindow).
		private readonly HashSet<DockFloatingWindow> _leaving = new();
		private Window? _owner;
		private DockHost? _host;
		private DockLayout? _layout;
		private bool _ownerClosed;

		// The floating windows' HWNDs, for the subclass, which hears messages by HWND.
		private readonly Dictionary<IntPtr, DockFloatingWindow> _byHwnd = new();
		// One delegate for every subclassed window, kept in a field so the GC never collects what Windows calls.
		private readonly NativeMethods.SubclassProc _subclassProc;

		private DockGuides? _guides;

		private DockKeys? _keys;

		// Tells when the user picks another accent color in Windows.
		private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();

		// A drag out in progress: its window, where the title bar is held (physical px from the window's top-left), and what puts
		// everything back for Esc (or docking again in the same sweep): the frames the items had, and for a part of a floating
		// window, that window and how it was.
		private DockFloatingWindow? _dragOut;
		private bool _dragOutOpening;
		private int _grabX;
		private int _grabY;
		private readonly Dictionary<DockItem, DockItemBounds?> _boundsBeforeDragOut = new();
		private (DockFloat Window, DockNodeState Tree)? _windowBeforeDragOut;
		// What it was pulled out of, when that is a floating window with several places: only its own part of it gives the size.
		private DockHost? _partOf;

		// Windows' own title-bar move of a floating window: which, and whether it has moved yet (a click is not a move).
		private DockFloatingWindow? _moveLoop;
		private bool _moveLoopMoved;
		// Where it began, and whether a window that filled the monitor has its own size again.
		private NativeMethods.POINT _moveLoopFrom;
		private RectInt32 _moveLoopBounds;
		private bool _moveLoopUnfilled;

		/// <summary>Makes the manager; call <see cref="Attach"/> once the main window exists.</summary>
		public DockFloatingWindows()
		{
			_subclassProc = OnSubclassMessage;
		}

		/// <summary>
		/// Starts managing the layout's floating windows, owned by <paramref name="owner"/>. Items already floating (a
		/// restored layout) open as soon as the owner has shown. Call once, on the UI thread. Items added later are followed too.
		/// <paramref name="host"/> is the place in the owner where items dock.
		/// </summary>
		/// <remarks>
		/// When the owner closes, this lets go of the layout and empties <paramref name="host"/>, so the window can leave memory while the
		/// layout lives on, and the layout can be shown in a new window with a new host and a new one of these. An app that refuses to
		/// close from <see cref="Window.Closed"/> (Handled) must add its handler before it calls this.
		/// </remarks>
		public void Attach(Window owner, DockLayout layout, DockHost host)
		{
			if (_owner is not null || _ownerClosed) throw new InvalidOperationException("DockFloatingWindows is already attached.");
			_owner = owner;
			_host = host;
			_layout = layout;
			_guides = new DockGuides(owner);
			_keys = new DockKeys(layout, host, this);
			_keys.Hear(owner.Content);
			owner.Activated += OnActivated;
			foreach (var item in layout.Items) Follow(item);
			layout.ItemAdded += OnItemAdded;
			layout.ItemRemoved += OnItemRemoved;
			layout.InUseChanged += OnInUseChanged;
			layout.Floats.Changed += OnFloatsChanged;
			layout.Arranged += OnFloatsChanged;
			_uiSettings.ColorValuesChanged += OnSystemColorsChanged;
			owner.Closed += OnOwnerClosed;
			SyncSoon();
		}

		private void OnOwnerClosed(object sender, WindowEventArgs e)
		{
			if (e.Handled) return; // the app keeps it open
			_ownerClosed = true;
			_uiSettings.ColorValuesChanged -= OnSystemColorsChanged;
			EndDragOut();
			_guides!.Hide();
			foreach (var window in _byHwnd.Values.ToList()) window.Window.Close();
			// Closed while the owner still exists: an owned window torn down with its owner can take the process down.
			_guides.Close();
			LetGo();
		}

		// The layout can live on, in the app or in another window, and must not keep this one. Nor may this keep the owner: Windows can hold on
		// to a closed window's handlers, and those hold this.
		private void LetGo()
		{
			_layout!.ItemAdded -= OnItemAdded;
			_layout.ItemRemoved -= OnItemRemoved;
			_layout.InUseChanged -= OnInUseChanged;
			_layout.Floats.Changed -= OnFloatsChanged;
			_layout.Arranged -= OnFloatsChanged;
			foreach (var item in _layout.Items) Unfollow(item);
			_host!.LetGo();
			_owner!.Activated -= OnActivated;
			_owner.Closed -= OnOwnerClosed;
			_owner = null;
			_host = null;
			_layout = null;
			_guides = null;
			_keys = null;
			_partOf = null;
			_windowBeforeDragOut = null;
			_boundsBeforeDragOut.Clear();
		}

		private void OnItemAdded(object? sender, DockItem item)
		{
			Follow(item);
			SyncSoon(); // not now: the app sets the item's own properties once it has it from Add
		}

		private void OnInUseChanged(object? sender, EventArgs e) => ShowInUse();

		private void OnFloatsChanged(object? sender, EventArgs e) => Sync();

		private void Follow(DockItem item)
		{
			item.StateChanged += OnItemStateChanged;
			item.AvailabilityChanged += OnItemStateChanged;
			item.FloatingBoundsChanged += OnItemFloatingBoundsChanged;
			item.PropertyChanged += OnItemPropertyChanged;
			s_byItem[item] = this;
		}

		private void Unfollow(DockItem item)
		{
			item.StateChanged -= OnItemStateChanged;
			item.AvailabilityChanged -= OnItemStateChanged;
			item.FloatingBoundsChanged -= OnItemFloatingBoundsChanged;
			item.PropertyChanged -= OnItemPropertyChanged;
			// Not if a newer window shows the same layout: it is that one's now.
			if (s_byItem.GetValueOrDefault(item) == this) s_byItem.Remove(item);
		}

		// Its window goes, or shows the others in it, and the one made ahead for it is not wanted any more.
		private void OnItemRemoved(object? sender, DockItem item)
		{
			Unfollow(item);
			_boundsBeforeDragOut.Remove(item);
			if (_dragInPlace?.Items.Contains(item) == true)
			{
				_dragInPlace = null;
				CompositionTarget.Rendering -= OnDragInPlaceFrame;
				_guides!.Hide();
			}
			if (_ready.Remove(item, out var ahead) && !_ownerClosed)
			{
				ahead.AppWindow.Hide(); // it may be loading still, off screen
				CloseSoon(ahead);
			}
			Sync();
		}

		// Low priority: after the owner's first show, so the windows have a placed, visible owner.
		private void SyncSoon() => _owner!.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, Sync);

		/// <summary>Ctrl+Alt and a number, 1 to 9, was pressed in the main window or a floating one: Visual Studio's keys for the named
		/// layouts. The app picks that one of its <see cref="DockNamedLayouts"/>, asking first if changes would be lost.</summary>
		public event EventHandler<int>? LayoutKeyPressed;

		/// <returns>False if the app has no use for it, so the key goes on.</returns>
		internal bool PressLayoutKey(int number)
		{
			LayoutKeyPressed?.Invoke(this, number);
			return LayoutKeyPressed is not null;
		}

		/// <summary>Gives every open floating window the owner's current light or dark theme. Call when the app's theme
		/// changes: each window is its own XAML tree and does not follow the owner by itself.</summary>
		public void ApplyOwnerTheme()
		{
			if (_owner?.Content is not FrameworkElement ownerRoot) return;
			foreach (var window in _byHwnd.Values) window.Frame.RequestedTheme = ownerRoot.ActualTheme;
			_guides?.ApplyTheme(ownerRoot.ActualTheme);
		}

		// Raised on a thread of Windows' own. Low priority: after XAML has given its accent brushes the new color.
		private void OnSystemColorsChanged(Windows.UI.ViewManagement.UISettings sender, object args) =>
			_owner?.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ShowInUse);

		// The accent edge on the window of the item in use, Windows' own on the rest.
		private void ShowInUse()
		{
			if (_ownerClosed) return;
			foreach (var window in _showing)
			{
				// Several places: the frame of the one in use says it (DockHost).
				var inUse = _layout?.InUse is { } item && window.Holds!.ItemIds.Contains(item.Id) && window.Holds.Tree.Shown.Count == 1;
				NativeMethods.SetEdgeColor(window.Hwnd, inUse ? window.Frame.AccentColor : null);
			}
		}

		private void OnItemStateChanged(object? sender, EventArgs e) => Sync();

		// Its window's title says both.
		private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(DockItem.Title) or nameof(DockItem.Group) && sender is DockItem { IsFloating: true }) Sync();
		}

		// The frame of a window the user moved is being written to its items.
		private bool _reportingBounds;

		// Another layout was loaded while the item floats in both: its window goes where the new one has it.
		private void OnItemFloatingBoundsChanged(object? sender, EventArgs e)
		{
			if (_reportingBounds || sender is not DockItem item || !item.IsFloating) return;
			if (_showing.FirstOrDefault(w => GroupIn(w.Holds!)?.Front == item) is not { } window) return;
			if (OnScreen(item.FloatingBounds) is not { } to || new RectInt32(to.X, to.Y, to.Width, to.Height) is var there && there.Equals(window.FilledFrom ?? window.Bounds)) return;
			Unfill(window);
			window.AppWindow.MoveAndResize(there);
		}

		// What a window shows now; null = nothing. An unavailable item (the app switched its feature off) shows nowhere but stays
		// floating, so it comes back.
		private DockGroup? GroupIn(DockFloat window) => _layout!.AllIn(window);

		// Brings the windows in line with the layout. In the middle of a move of several items, once they are all there.
		private void Sync()
		{
			if (_ownerClosed || _layout is not { IsArranging: false } layout) return;
			foreach (var window in _showing.ToList())
			{
				if (GroupIn(window.Holds!) is { } group && layout.Floats.All.Contains(window.Holds!)) ShowGroup(window, window.Holds!.Tree, group);
				else HideWindow(window);
			}
			foreach (var holds in layout.Floats.All.ToList())
			{
				if (_showing.All(w => w.Holds != holds) && GroupIn(holds) is { } group) ShowWindow(holds, group);
			}
			ShowInUse();
			foreach (var item in layout.Items)
			{
				if (s_prepareAsked.TryGetValue(item, out _)) PrepareSoon(item); // docked again, or its feature was just switched on
			}
		}

		private static void ShowGroup(DockFloatingWindow window, DockTree tree, DockGroup group)
		{
			window.Frame.Show(tree, group);
			window.Window.Title = window.Frame.FullTitle;
		}

		// -- MADE AHEAD: see the remarks --

		/// <summary>Asks for a window to be made ahead for an item that can be pulled out, hidden, so a drag out has it at once
		/// (DockDragHandle calls this when it appears). Does nothing if it is already made.</summary>
		internal static void Prepare(DockItem item)
		{
			if (!ReferenceEquals(item.Layout.Find(item.Id), item)) return; // removed
			s_prepareAsked.TryAdd(item, item.Id);
			if (s_byItem.TryGetValue(item, out var manager)) manager.PrepareSoon(item);
		}

		// Not for a feature that is off: its window may never be wanted, and costs half a second to build. Nor for an item that has a
		// window to itself.
		private bool CanPrepare(DockItem item) =>
			!_ownerClosed && s_byItem.ContainsKey(item) && item.IsAvailable && item.CanFloat && !_ready.ContainsKey(item) &&
			!(item.IsFloating && _layout!.Floats.Of(item.Id) is { } window && GroupIn(window)?.Items.Count == 1);

		// In later turns of the dispatcher, so input and drawing get in between the guides' window and the item's.
		private void PrepareSoon(DockItem item)
		{
			if (_owner is null || (item.CanFloat && !CanPrepare(item))) return;
			_owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
			{
				if (_ownerClosed) return;
				_guides!.Prepare();
				if (item.CanFloat) _owner.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => LoadHidden(item));
			});
		}

		// A window's content loads only once the window shows, so it shows off screen, without taking focus, then hides.
		private void LoadHidden(DockItem item)
		{
			if (!CanPrepare(item)) return;
			var window = MakeWindow(DockTree.OfOne(item.Id), DockGroup.Only(item));
			_ready[item] = window;
			var size = item.FloatingBounds is { Width: > 0, Height: > 0 } last
				? new SizeInt32(last.Width, last.Height)
				: window.AppWindow.Size;
			window.AppWindow.MoveAndResize(new RectInt32(OffScreenSpot, OffScreenSpot, size.Width, size.Height));
			window.Frame.Loaded += (_, _) =>
			{
				// Unless a drag or Float took the window in the meantime.
				_owner?.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
				{
					if (!_ownerClosed && _ready.ContainsValue(window)) window.AppWindow.Hide();
				});
			};
			window.AppWindow.Show(false);
		}

		private void ShowWindow(DockFloat holds, DockGroup group)
		{
			if (_owner is null) return;
			var item = group.Front;
			if (_ready.Remove(item, out var window)) ShowGroup(window, holds.Tree, group);
			else window = MakeWindow(holds.Tree, group);
			var appWindow = window.AppWindow;

			// Placed BEFORE it shows, so it never flashes at its old or default spot.
			if (_dragOutOpening)
			{
				PlaceUnderPointer(item, group, appWindow);
			}
			else if (OnScreen(item.FloatingBounds) is { } saved)
			{
				while (_showing.Any(w => w.AppWindow.Position.X == saved.X && w.AppWindow.Position.Y == saved.Y))
				{
					var step = Px(TitleHeight, OwnerScale);
					saved = saved with { X = saved.X + step, Y = saved.Y + step };
				}
				appWindow.MoveAndResize(new RectInt32(saved.X, saved.Y, saved.Width, saved.Height));
			}
			else
			{
				PlaceBesideDocked(item, group, appWindow);
			}

			_guides!.Prepare(); // now, not mid-drag: see DockGuidesWindow
			window.Holds = holds; // only now: the placing above is ours, not the user's, and is not saved
			_showing.Add(window);
			NativeMethods.SetCloaked(window.Hwnd, true); // until drawn: a window just shown is blank for a few frames
			appWindow.Show(true);
			window.Window.Activate();
			ShowInUse(); // it may have been in use already, docked
			SetCaptionInset(window.Window);
			RevealWhenDrawn(window.Window, window.Hwnd);
		}

		private double OwnerScale => (_owner?.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;

		// Lifts the cloak once the content's drawing has reached the screen compositor.
		private static async void RevealWhenDrawn(Window window, IntPtr hwnd)
		{
			try
			{
				window.Content.UpdateLayout();
				await ElementCompositionPreview.GetElementVisual(window.Content).Compositor.RequestCommitAsync();
			}
			catch (Exception)
			{
				// The drawing could not be waited for: it shows as it is.
			}
			finally
			{
				NativeMethods.SetCloaked(hwnd, false); // always: a window left cloaked could never be seen
			}
		}

		private static void SetCaptionInset(Window window)
		{
			if (window.Content is DockFloatingFrame { XamlRoot.RasterizationScale: > 0 } frame && window.AppWindow.TitleBar.RightInset > 0)
			{
				frame.SetCaptionInset(window.AppWindow.TitleBar.RightInset / frame.XamlRoot.RasterizationScale);
			}
		}

		// Makes a window with these items in it, not yet shown or placed. It lives until it has been shown and put away, or the owner closes.
		private DockFloatingWindow MakeWindow(DockTree tree, DockGroup group)
		{
			// The window shell has to be made in code (a Window cannot be declared inside another window's XAML); what it
			// shows is declared in DockFloatingFrame.xaml and the app's templates.
			var frame = new DockFloatingFrame(_host!);
			if (_owner!.Content is FrameworkElement ownerRoot) frame.RequestedTheme = ownerRoot.ActualTheme;
			_keys!.Hear(frame);
			var shell = new Window { Content = frame };
			shell.ExtendsContentIntoTitleBar = true;
			shell.SetTitleBar(frame.DragArea);
			var window = new DockFloatingWindow(shell, frame);
			ShowGroup(window, tree, group);

			window.AppWindow.IsShownInSwitchers = false;
			if (window.AppWindow.Presenter is OverlappedPresenter presenter)
			{
				presenter.IsMinimizable = false;
				presenter.IsMaximizable = false;
				presenter.IsResizable = true;
				presenter.IsAlwaysOnTop = false;
			}
			NativeMethods.SetOwner(window.Hwnd, WinRT.Interop.WindowNative.GetWindowHandle(_owner));

			// Hears Windows' own title-bar move and clicks (OnSubclassMessage).
			_byHwnd[window.Hwnd] = window;
			NativeMethods.SetWindowSubclass(window.Hwnd, _subclassProc, UIntPtr.Zero, UIntPtr.Zero);

			window.AppWindow.Closing += OnClosing;
			window.AppWindow.Changed += OnChanged;
			shell.Closed += OnClosed;
			shell.Activated += OnActivated;
			shell.Activated += OnShellActivated;
			frame.ActualThemeChanged += (_, _) => ShowInUse();
			frame.Loaded += (_, _) => SetCaptionInset(shell);
			return window;

			// The user's Close HIDES (the app's menu brings it back), and the window goes with the last item (Sync).
			void OnClosing(AppWindow sender, AppWindowClosingEventArgs e)
			{
				if (_ownerClosed) return;
				e.Cancel = true;
				if (window.Holds is { } holds && GroupIn(holds) is { } shown) _layout!.Hide(shown);
			}

			void OnChanged(AppWindow sender, AppWindowChangedEventArgs e)
			{
				if (e.DidPositionChange || e.DidSizeChange) ReportBounds(window);
			}

			void OnClosed(object sender, WindowEventArgs e)
			{
				// Important: WinUI never lets go of the Closed and Activated handlers of a closed Window, and these hold the frame. Without
				// this, every frame would stay in memory until the app ends.
				shell.Closed -= OnClosed;
				shell.Activated -= OnActivated;
				shell.Activated -= OnShellActivated;
				window.AppWindow.Closing -= OnClosing;
				window.AppWindow.Changed -= OnChanged;
				_leaving.Remove(window);
				_showing.Remove(window);
				foreach (var item in _ready.Where(r => r.Value == window).Select(r => r.Key).ToList()) _ready.Remove(item);
				window.Holds = null;
				_keys?.StopHearing(frame);
				frame.Detach();
			}

			void OnShellActivated(object sender, WindowActivatedEventArgs e)
			{
				// Not while it loads unseen, nor on its way out.
				if (e.WindowActivationState != WindowActivationState.Deactivated && !_ownerClosed && window.Holds is { } holds
					&& GroupIn(holds) is { } shown) _layout!.Use(shown.Front);
			}
		}

		// The user's moves and sizes are saved; ours, while the window is hidden or being placed, are not. Nor is filling the monitor.
		private void ReportBounds(DockFloatingWindow window)
		{
			if (window.Holds is not { } holds || window.FilledFrom is not null) return;
			var at = window.Bounds;
			var bounds = new DockItemBounds(at.X, at.Y, at.Width, at.Height);
			_reportingBounds = true;
			foreach (var item in GroupIn(holds)?.Items ?? []) item.FloatingBounds = bounds;
			_reportingBounds = false;
		}

		// A saved frame whose title band still touches a connected screen, or null.
		private static DockItemBounds? OnScreen(DockItemBounds? bounds)
		{
			if (bounds is not { Width: > 0, Height: > 0 } b) return null;
			var titleBand = new RectInt32(b.X, b.Y, b.Width, (int)TitleHeight);
			return DisplayArea.GetFromRect(titleBand, DisplayAreaFallback.None) is null ? null : b;
		}

		// The default spot: beside where it was docked, its client area that size plus the title row.
		private void PlaceBesideDocked(DockItem item, DockGroup group, AppWindow appWindow)
		{
			if (_owner is null) return;
			var ownerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_owner);
			var origin = new NativeMethods.POINT();
			if (!NativeMethods.ClientToScreen(ownerHwnd, ref origin)) return;

			if (!SizeFrom(_host!, item, group, appWindow, out var docked, out var scale))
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

		// Sizes the window to the view's last size in that place plus the title row, and the tabs if it has any; false (and the fallback size) with none to go by.
		private static bool SizeFrom(DockHost host, DockItem item, DockGroup group, AppWindow appWindow, out Windows.Foundation.Rect docked, out double scale)
		{
			if (!host.TryGetLastBounds(item.Id, out docked, out scale) || docked.Width <= 0)
			{
				appWindow.ResizeClient(new SizeInt32(Px(FallbackWidth, scale), Px(FallbackHeight, scale)));
				return false;
			}
			appWindow.ResizeClient(new SizeInt32(Px(docked.Width, scale), Px(docked.Height + TitleHeight + (group.Items.Count > 1 ? DockHost.AloneTabsHeight : 0), scale)));
			return true;
		}

		// A drag out: the size it last floated at (else the size it was docked at), the title bar held under the pointer at the spot the
		// row was held, kept clear of the title row's buttons.
		private void PlaceUnderPointer(DockItem item, DockGroup group, AppWindow appWindow)
		{
			var scale = OwnerScale;
			if (_partOf is { } from)
			{
				SizeFrom(from, item, group, appWindow, out _, out scale);
			}
			else if (_boundsBeforeDragOut.GetValueOrDefault(item) is { Width: > 0, Height: > 0 } last)
			{
				appWindow.Resize(new SizeInt32(last.Width, last.Height));
			}
			else
			{
				SizeFrom(_host!, item, group, appWindow, out _, out scale);
			}
			var width = appWindow.Size.Width;
			var edge = Px(8, scale);
			var buttons = Px((DockTemplates.ForTitleButtons(item) is null ? 2 : 3) * 46 + (item.HasStyles ? DockStyleSwitch.RoomAcross : 0), scale);
			_grabX = Math.Clamp(_grabX, edge, Math.Max(edge, width - buttons - edge));
			_grabY = Px(TitleHeight / 2, scale);
			NativeMethods.GetCursorPos(out var p);
			appWindow.Move(new PointInt32(p.X - _grabX, p.Y - _grabY));
		}

		private static int Px(double logical, double scale) => (int)Math.Round(logical * scale);

		// -- DRAG OUT --

		/// <summary>Starts a drag out of a docked group, or of a tab wherever it is (DockDragHandle calls this once the press has moved
		/// far enough). <paramref name="grabX"/> is where along its row the pointer took hold, physical px.</summary>
		internal static void TryBeginDragOut(DockGroup group, int grabX)
		{
			if (s_byItem.TryGetValue(group.Front, out var manager)) manager.BeginDragOut(group, grabX);
		}

		private void BeginDragOut(DockGroup group, int grabX)
		{
			if (_owner is null || _ownerClosed || _dragOut is not null || _dragInPlace is not null) return;
			if (!DockLayout.CanFloat(group))
			{
				_dragInPlace = group;
				CompositionTarget.Rendering += OnDragInPlaceFrame;
				return;
			}
			_boundsBeforeDragOut.Clear();
			foreach (var item in group.Items) _boundsBeforeDragOut[item] = item.FloatingBounds;
			var id = group.Front.Id;
			_windowBeforeDragOut = group.Front.IsFloating && _layout!.Floats.Of(id) is { } from ? (from, from.Tree.Save()!) : null;
			_partOf = _windowBeforeDragOut is { Window: { } parts } && parts.Tree.Shown.Count > 1
				? _showing.FirstOrDefault(w => w.Holds == parts)?.Frame.Sections : null;
			_grabX = grabX;
			_dragOutOpening = true;
			_layout!.Float(group); // shows the window under the pointer (ShowWindow, PlaceUnderPointer)
			_dragOutOpening = false;
			if (_showing.FirstOrDefault(w => w.Holds!.ItemIds.Contains(id)) is not { } window) return; // not available now
			_dragOut = window;
			CompositionTarget.Rendering += OnDragOutFrame;
		}

		// Every frame of a drag out: Esc puts everything back, the button coming up ends it (docking if on a guide), and
		// otherwise the window follows the cursor.
		private void OnDragOutFrame(object? sender, object e)
		{
			if (_dragOut is not { Holds: { } holds } window || GroupIn(holds) is not { } group)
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
				if (cancel) PutBack(group);
				else if (target is not { Window: null } to || !_layout!.Dock(group, to.Target))
				{
					if (target is { Window: { } into, Target: var place }) _layout!.DockIn(into, group, place);
					return;
				}
				// This float never happened, as far as the next one is concerned.
				foreach (var item in group.Items) item.FloatingBounds = _boundsBeforeDragOut.GetValueOrDefault(item);
				return;
			}
			window.AppWindow.Move(new PointInt32(p.X - _grabX, p.Y - _grabY));
			_guides!.Update(group, p, OverAt(p, window));
		}

		// A drag of a group that cannot float (DockItem.CanFloat): no window follows the pointer, there are only the guides, and only the
		// main window's. Let go off them, or Esc, and nothing changes.
		private DockGroup? _dragInPlace;

		private void OnDragInPlaceFrame(object? sender, object e)
		{
			if (_dragInPlace is not { } group) return;
			bool cancel = _ownerClosed || NativeMethods.IsDown(NativeMethods.VK_ESCAPE);
			if (!cancel && NativeMethods.IsPrimaryButtonDown())
			{
				NativeMethods.GetCursorPos(out var p);
				_guides!.Update(group, p, new DockOver(WinRT.Interop.WindowNative.GetWindowHandle(_owner), _host!, null));
				return;
			}
			_dragInPlace = null;
			CompositionTarget.Rendering -= OnDragInPlaceFrame;
			if (_ownerClosed) return;
			var target = _guides!.Target;
			_guides.Hide();
			if (!cancel && target is { } to) _layout!.Dock(group, to.Target);
		}

		// Which window can take a section in here: the floating one on top, or the main one.
		private DockOver OverAt(NativeMethods.POINT p, DockFloatingWindow dragged)
		{
			var under = _showing.Where(w => w != dragged && w.Bounds is var b
				&& p.X >= b.X && p.X < b.X + b.Width && p.Y >= b.Y && p.Y < b.Y + b.Height).ToList();
			var top = under.Count > 1 ? NativeMethods.TopmostOf(under.Select(w => w.Hwnd).ToList()) : IntPtr.Zero;
			return (under.FirstOrDefault(w => w.Hwnd == top) ?? under.FirstOrDefault()) is { } window
				? new DockOver(window.Hwnd, window.Frame.Sections, window.Holds)
				: new DockOver(WinRT.Interop.WindowNative.GetWindowHandle(_owner), _host!, null);
		}

		private void PutBack(DockGroup group)
		{
			if (_windowBeforeDragOut is { } before) _layout!.FloatAgain(before.Window, before.Tree, group.Front);
			else _layout!.DockBack(group); // their place is still their own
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
			switch (msg)
			{
				case NativeMethods.WM_ENTERSIZEMOVE:
					// Also starts for a resize; only a WM_MOVING makes it a move.
					_moveLoop = _byHwnd.GetValueOrDefault(hWnd);
					_moveLoopMoved = _moveLoopUnfilled = false;
					NativeMethods.GetCursorPos(out _moveLoopFrom);
					if (_moveLoop is { } starting) _moveLoopBounds = starting.Bounds;
					break;
				case NativeMethods.WM_MOVING:
					if (_moveLoop is { Holds: { } moving } && _moveLoop.Hwnd == hWnd && GroupIn(moving) is { } movingGroup)
					{
						_moveLoopMoved = true;
						NativeMethods.GetCursorPos(out var p);
						var filled = _moveLoop.FilledFrom is not null;
						if (!filled || _moveLoopUnfilled || HasMoved(p)) _guides!.Update(movingGroup, p, OverAt(p, _moveLoop));
						if (filled)
						{
							DragFilled(_moveLoop, p, lParam);
							return 1;
						}
					}
					break;
				case NativeMethods.WM_EXITSIZEMOVE:
					if (_moveLoop is { } moved)
					{
						// Esc during Windows' move puts the window back and ends the loop: never a drop.
						var target = _moveLoopMoved && !NativeMethods.IsDown(NativeMethods.VK_ESCAPE) ? _guides!.Target : null;
						_moveLoop = null;
						_guides!.Hide();
						SettleFilled(moved);
						// After the move loop has fully unwound: docking hides this very window.
						if (target is { } to) _owner?.DispatcherQueue.TryEnqueue(() =>
						{
							if (moved.Holds is not { } holds || GroupIn(holds) is not { } group) return;
							if (to.Window is { } into) _layout!.DockIn(into, group, to.Target);
							else _layout!.Dock(group, to.Target);
						});
					}
					break;
				// The title bar is Windows' own, so its clicks come here. In place of the window menu, which has nothing in it for this window.
				case NativeMethods.WM_NCLBUTTONDBLCLK when wParam == NativeMethods.HTCAPTION && NativeMethods.IsDown(NativeMethods.VK_CONTROL):
					OnTitle(hWnd, (_, group) => _layout!.DockBack(group));
					return IntPtr.Zero;
				case NativeMethods.WM_NCLBUTTONDBLCLK when wParam == NativeMethods.HTCAPTION:
					OnTitle(hWnd, (window, _) => ToggleFill(window));
					return IntPtr.Zero;
				case NativeMethods.WM_NCRBUTTONUP when wParam == NativeMethods.HTCAPTION:
					OnTitle(hWnd, (window, _) => ShowMenu(window, lParam));
					return IntPtr.Zero;
				case WM_NCDESTROY:
					NativeMethods.RemoveWindowSubclass(hWnd, _subclassProc, UIntPtr.Zero);
					_byHwnd.Remove(hWnd);
					break;
			}
			return NativeMethods.DefSubclassProc(hWnd, msg, wParam, lParam);
		}

		private const uint WM_NCDESTROY = 0x0082;

		// -- FILLING THE MONITOR: see the remarks --

		private static void ToggleFill(DockFloatingWindow window)
		{
			if (window.FilledFrom is { } before)
			{
				Unfill(window);
				window.AppWindow.MoveAndResize(before);
				return;
			}
			window.FilledFrom = window.Bounds; // before it moves: this keeps the move from being saved
			NativeMethods.SetSquareCorners(window.Hwnd, true);
			window.AppWindow.MoveAndResize(FillOf(window));
		}

		private static void Unfill(DockFloatingWindow window)
		{
			if (window.FilledFrom is null) return;
			window.FilledFrom = null;
			NativeMethods.SetSquareCorners(window.Hwnd, false);
		}

		// All of its monitor but the taskbar, with the frame's unseen part outside it.
		private static RectInt32 FillOf(DockFloatingWindow window)
		{
			var room = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
			var frame = NativeMethods.UnseenFrame(window.Hwnd);
			return new RectInt32(room.X - frame.Left, room.Y - frame.Top, room.Width + frame.Left + frame.Right, room.Height + frame.Top + frame.Bottom);
		}

		private bool HasMoved(NativeMethods.POINT p)
		{
			var (dx, dy) = NativeMethods.DragThreshold();
			return Math.Abs(p.X - _moveLoopFrom.X) >= dx || Math.Abs(p.Y - _moveLoopFrom.Y) >= dy;
		}

		// Windows is moving a window that fills the monitor. It stays until the pointer has really moved, then has its old size again, held
		// at the same part of its title. lParam is where Windows is about to put it, which this overwrites.
		private void DragFilled(DockFloatingWindow window, NativeMethods.POINT p, IntPtr lParam)
		{
			var to = _moveLoopBounds;
			if (_moveLoopUnfilled || HasMoved(p))
			{
				var size = window.FilledFrom!.Value;
				var along = (_moveLoopFrom.X - _moveLoopBounds.X) / (double)Math.Max(1, _moveLoopBounds.Width);
				to = new RectInt32(p.X - (int)Math.Round(along * size.Width), p.Y - (_moveLoopFrom.Y - _moveLoopBounds.Y), size.Width, size.Height);
				if (!_moveLoopUnfilled)
				{
					_moveLoopUnfilled = true;
					NativeMethods.SetSquareCorners(window.Hwnd, false);
					window.AppWindow.MoveAndResize(to); // Windows' move may only take the place from lParam, not the size
				}
			}
			Marshal.StructureToPtr(new NativeMethods.RECT { Left = to.X, Top = to.Y, Right = to.X + to.Width, Bottom = to.Y + to.Height }, lParam, false);
		}

		// Windows' move or resize of a window that filled the monitor is over. Esc = it fills it again.
		private void SettleFilled(DockFloatingWindow window)
		{
			if (window.FilledFrom is null) return;
			if (NativeMethods.IsDown(NativeMethods.VK_ESCAPE))
			{
				NativeMethods.SetSquareCorners(window.Hwnd, true);
				window.AppWindow.MoveAndResize(_moveLoopBounds);
			}
			else if (_moveLoopUnfilled || !window.Bounds.Equals(_moveLoopBounds))
			{
				Unfill(window);
				ReportBounds(window);
			}
		}

		// In a later turn: this is inside a message to that very window.
		private void OnTitle(IntPtr hwnd, Action<DockFloatingWindow, DockGroup> act) => _owner?.DispatcherQueue.TryEnqueue(() =>
		{
			if (!_ownerClosed && _byHwnd.GetValueOrDefault(hwnd) is { Holds: { } holds } window && GroupIn(holds) is { } group) act(window, group);
		});

		// where: the message's screen position, physical px, x in the low half.
		private static void ShowMenu(DockFloatingWindow window, IntPtr where)
		{
			var at = new NativeMethods.POINT { X = (short)((long)where & 0xFFFF), Y = (short)(((long)where >> 16) & 0xFFFF) };
			if (window.Frame.XamlRoot is not { } root || !NativeMethods.ScreenToClient(window.Hwnd, ref at)) return;
			window.Frame.ShowMenu(new Windows.Foundation.Point(at.X / root.RasterizationScale, at.Y / root.RasterizationScale));
		}

		// -- FROM THE KEYBOARD (DockKeys) --

		/// <summary>The app's own host of the item's layout, or null before <see cref="Attach"/>.</summary>
		internal static DockHost? HostOf(DockItem item) => s_byItem.TryGetValue(item, out var manager) ? manager._host : null;

		private DockFloatingWindow? WindowOf(DockItem item) => _showing.FirstOrDefault(w => w.Holds!.ItemIds.Contains(item.Id));

		/// <summary>Goes to a section wherever it is, as a click on it would: in front of its tabs, its window in front, and the keyboard in
		/// its view.</summary>
		public void GoTo(DockItem item)
		{
			if (_layout is null || _ownerClosed || !ReferenceEquals(_layout.Find(item.Id), item)) return;
			_layout.BringToFront(item);
			_layout.Use(item);
			if (WindowOf(item) is { } window)
			{
				window.Window.Activate();
				window.Frame.Focus(item);
			}
			else
			{
				_owner!.Activate();
				_host!.Focus(item);
			}
		}

		/// <summary>Leaves the sections: none is in use, the main window is in front, and the keyboard is in the app's background
		/// (<see cref="DockHost.BackgroundElement"/>). Esc does this by itself, unless the app has handled it first. While the background is
		/// a section, it goes to that one.</summary>
		/// <returns>False if no other section was in use, and nothing changed.</returns>
		public bool GoToBackground()
		{
			if (_ownerClosed || _layout is not { InUse: { IsBackground: false } }) return false;
			EnterBackground();
			return true;
		}

		/// <summary>The same, also when no section was in use, for a pick from the list.</summary>
		internal void EnterBackground()
		{
			if (_layout!.BackgroundItem is { IsVisible: true } section)
			{
				GoTo(section);
				return;
			}
			_owner!.Activate();
			_host!.BackgroundElement?.Focus(FocusState.Programmatic);
			_layout!.Use(null);
		}

		// Another window, or another app, came to the front with the list open.
		private void OnActivated(object sender, WindowActivatedEventArgs e)
		{
			if (e.WindowActivationState == WindowActivationState.Deactivated) _keys?.CloseList();
		}

		/// <summary>Opens the menu of the section's title, which in a window with only that section is the window's.</summary>
		internal void ShowMenuOf(DockItem item)
		{
			if (WindowOf(item) is { } window) window.Frame.ShowMenuOf(item);
			else _host!.ShowMenuOf(item);
		}

		// Hidden at once, then closed for good: see MADE AHEAD, USED ONCE in the remarks.
		private void HideWindow(DockFloatingWindow window)
		{
			if (!_showing.Remove(window)) return;
			window.Holds = null;
			// Hiding the foreground window hands activation to whatever Windows picks next, which can be another app.
			// Give it back to the owner first, so the app stays in front.
			if (_owner is not null && !_ownerClosed && NativeMethods.GetForegroundWindow() == window.Hwnd) _owner.Activate();
			window.AppWindow.Hide();
			CloseSoon(window);
		}

		// In a later turn: this can be running inside the window's own click or Close.
		private void CloseSoon(DockFloatingWindow window)
		{
			_leaving.Add(window);
			window.Window.DispatcherQueue.TryEnqueue(() =>
			{
				if (!_leaving.Remove(window)) return;
				window.Window.Close();
			});
		}
	}
}
