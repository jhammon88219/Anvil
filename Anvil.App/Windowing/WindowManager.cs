using System;
using System.Collections.Generic;
using System.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using Anvil.Models;
using Anvil.Services;
using static Anvil.Windowing.NativeWindowInterop;

namespace Anvil.Windowing
{
	// APP-WIDE WINDOWS (removable feature: see Controls/Windows/ + the manager.Register calls in MainWindow).
	//
	// Every app-wide panel (Settings, Radar Atlas, the discussion readers) lives in its OWN
	// top-level OS window, not docked in MainWindow, so a multi-monitor user can park control panels on a
	// second screen. The radar console (per-pane, Row 2) is deliberately NOT one of these; it stays in the
	// main window.
	//
	// Important: THE PANEL COUNT KEEPS FALLING, on purpose. Settings absorbed App Settings + Map Controls + Dev Tools
	// as TABS; Timeframe then absorbed Past Event + Live Radar + SPC Outlooks the same way (so their three
	// mode keys could go back to being plain toggles: see MapViewModel's temporal region). A new GROUP of
	// controls is a tab of an existing panel far more often than it is a new window here.
	//
	// MODEL: a panel IS a window. There is no docked state and no in-window copy: each window carries a
	// single IsOpen bool on the coordinator VM, and this manager watches that state and reconciles IsOpen to
	// a live Window. The flags are INDEPENDENT (no one-at-a-time grouping), so any combination may be open at
	// once. Content is a fresh instance of the section control bound to the shared singleton VM, hosted
	// headerless (the window's own content supplies the title; the native caption supplies the buttons).
	//
	// Note: ORDINARY WINDOWS (2026-11-19, the user's call): a panel is a plain window: MINIMIZE + MAXIMIZE + CLOSE,
	// movable, resizable, a taskbar/Alt-Tab entry. No pinning or locking.
	//
	// Important: ALWAYS OWNED BY THE MAIN WINDOW: "above Anvil", NOT topmost. Every panel is a Win32 OWNED window of the
	// main window (NativeWindowInterop.SetOwner): it always stacks above Anvil and moves through the z-order WITH
	// it, so another app covers both, and minimizing Anvil takes the panels with it. It is not optional because
	// Anvil runs MAXIMIZED: an un-owned panel fell behind the map the
	// moment you clicked it (e.g. to see a setting draw live). IsAlwaysOnTop is never set (it floated panels over
	// every app and the desktop).
	//
	// Important: REMEMBERED (2026-12-16, the user's call): a window reopens at the size and spot the user left it, maximized if
	// it was (AppSettings.WindowPlacements, by window id). Saved as the user moves or sizes it (Remember), not at close, so
	// closing Anvil or a crash loses nothing. Minimized is never saved. A window the user has NOT moved saves nothing, so it
	// keeps opening in its default spot, below. So does one whose saved spot is no longer on any screen.
	// Reset window positions (Settings, General, Window) forgets them all and puts the open ones back at once.
	//
	// Important: PLACEMENT (the default spot): measured off the MAIN WINDOW'S client area (never the monitor), so the spot
	// travels with the main window to whatever screen it is on:
	// - 5 px margins from the main window's edges.
	// - The left and right "strips" are the in-window temporal panes (480 wide), not windows.
	// - Center: ~16:9, sized as if BOTH edge strips were occupied (so it never depends on what else happens to be
	//   open), and stopping 5 px above the bottom chrome (the map tools tier, or the bar if hidden).
	//
	// Important: MEASURED AT OPEN ONLY. After it opens the user owns its size and spot: nothing re-places it when the main
	// window resizes or other panels open. Overlap is allowed.
	// Important: the centre window has a FLOOR (CenterMinWidth x CenterMinHeight): below it, it stops honouring the
	// strips and overlaps them, still centred.
	// Important: margins are to the VISIBLE frame: Windows 11's invisible resize border is measured and added back
	// (NativeWindowInterop.PlaceVisibleFrame), or every 5 px gap would really be ~12.
	//
	// Important: MONITOR MODE: everything above is the SINGLE-monitor design (MapViewModel.MonitorMode; only Single is
	// built). The manager reads the mode at the three points where Multi would differ, each marked
	// "MONITOR MODE (multi: TODO)" and each running Single's rule for Multi today:
	// - Ownership (ApplyOwner): in Single, always owned by the main window.
	// - Placement (TryGetReferenceArea): in Single, measured off the main window's client area.
	// - Chrome (OpenWindow): in Single, minimize, maximize and close, a taskbar button, never topmost.
	// Building Multi = fill in those three branches (and whatever new ones it finds), then enable the mode.
	// (Multi will likely want panels UN-owned, so one can live on a second screen while Anvil is minimized.)

	/// <summary>A panel window's DEFAULT spot, relative to the main window: where it opens until the user moves it. See the
	/// PLACEMENT block above.</summary>
	/// <remarks>The Left / Right edge windows became the in-window temporal panes (TemporalPanes/TemporalPane).
	/// RightTool is the one placement added since, for a narrow dev tool.</remarks>
	public enum WindowAnchor
	{
		/// <summary>Centred, ~16:9, sized between the two temporal-pane strips (Settings, Radar Atlas).</summary>
		Center,

		/// <summary>A narrow, full-height tool window against the main window's RIGHT edge (the Debug-only Theme
		/// Tuner): ToolWidth wide, top margin down to the bottom chrome. It covers the ForeCast pane on purpose, so the
		/// map and the left pane stay in view while tuning.</summary>
		RightTool,
	}

	/// <summary>
	/// Hosts each app-wide panel in its own <see cref="Window"/>, keeping the window's existence in sync with
	/// that panel's IsOpen VM state. Register a panel with <see cref="Register"/>; the window opens when
	/// IsOpen becomes true and closes when it becomes false (and the OS-caption Close flips IsOpen back off).
	/// </summary>
	public sealed class WindowManager
	{
		// ----- Placement geometry, in LOGICAL px (scaled by the owner's DPI at open) -----
		private const double Margin = 5;
		// The temporal panes' width (Styles.xaml TemporalPaneWidth): the centre window is sized as if both strips were
		// occupied. Kept at its old reach so centre windows open exactly where they did.
		private const double EdgeWidth = 480;
		private const double CenterMinWidth = 520;
		private const double CenterMinHeight = 400;
		private const double ToolWidth = 500;

		private sealed class Registration
		{
			public required string Id;
			public required Func<bool> IsOpen;                    // feature showing -> window should exist
			public required Action Close;                        // set IsOpen=false (the OS-caption Close path)
			public required Func<FrameworkElement> BuildContent; // a fresh section instance bound to the shared VM
			public required string Title;
			public WindowAnchor Anchor;
			public bool CustomChrome; // extend content into the title bar so the dark surface replaces the caption
		}

		private readonly Dictionary<string, Registration> _regs = new();
		private readonly Dictionary<string, Window> _windows = new();
		// Ids we are closing ourselves (the flag went false elsewhere), so the Closed handler doesn't mistake
		// it for the user clicking the OS caption's Close and re-fire the Close action.
		private readonly HashSet<string> _closingProgrammatically = new();

		// The frame each open window was last PLACED at by us: a window still there hasn't been moved by the user.
		private readonly Dictionary<string, RECT> _placedFrames = new();
		private bool _isPlacing; // we are moving a window ourselves - not a user move to remember

		private readonly ILogger<WindowManager> _logger;
		private readonly ISettingsService _settings;

		public WindowManager(ILogger<WindowManager> logger, ISettingsService settings)
		{
			_logger = logger;
			_settings = settings;
		}

		/// <summary>A panel window drew its first frame after opening (its id). See OPEN TIMING.</summary>
		public event EventHandler<string>? WindowShown;

		private Window? _owner;
		private bool _ownerClosed; // the app is closing - never hand focus back to the main window then
		private DispatcherQueue? _dispatcher;
		private Func<double> _availableBottom = () => double.PositiveInfinity;
		private Func<MonitorMode> _monitorMode = () => MonitorMode.Single;

		/// <summary>
		/// Wire the manager to the owner window + the coordinator VM whose PropertyChanged drives reconciles.
		/// Call once, on the UI thread, after the owner exists.
		/// </summary>
		/// <param name="availableBottom">The bottom of the space panels may use, in LOGICAL px from the top of
		/// the owner's content - the top edge of whatever bottom chrome is showing. Read at each open.</param>
		/// <param name="monitorMode">The effective monitor mode, read live at each MONITOR MODE decision point.</param>
		public void Initialize(Window owner, INotifyPropertyChanged coordinator, Func<double> availableBottom,
			Func<MonitorMode> monitorMode)
		{
			_owner = owner;
			_dispatcher = owner.DispatcherQueue;
			_availableBottom = availableBottom;
			_monitorMode = monitorMode;
			coordinator.PropertyChanged += (_, _) => RequestReconcile();
			owner.Closed += (_, _) => { _ownerClosed = true; CloseAll(); }; // don't leak panel windows when the app closes
		}

		/// <summary>
		/// Register a panel. <paramref name="isOpen"/> reads the panel's VM state, <paramref name="close"/> turns
		/// the feature off (used when the user closes the window via its caption), and <paramref name="buildContent"/>
		/// makes a fresh section instance (bound to the shared VM, rendered headerless). <paramref name="anchor"/>
		/// decides its DEFAULT spot and size; once the user moves it, it reopens where they left it, saved under
		/// <paramref name="id"/> (so never rename an id).
		/// </summary>
		public void Register(
			string id,
			Func<bool> isOpen,
			Action close,
			Func<FrameworkElement> buildContent,
			string title,
			WindowAnchor anchor,
			bool customChrome = false)
		{
			_regs[id] = new Registration
			{
				Id = id,
				IsOpen = isOpen,
				Close = close,
				BuildContent = buildContent,
				Title = title,
				Anchor = anchor,
				CustomChrome = customChrome,
			};
		}

		/// <summary>
		/// Re-evaluate every panel's IsOpen against its window. Driven by the coordinator's PropertyChanged
		/// - every window's open state is a bool on it, so there is no other source to reconcile from.
		/// </summary>
		private void RequestReconcile()
		{
			if (_dispatcher is null) return;
			if (_dispatcher.HasThreadAccess) ReconcileAllNow();
			else _dispatcher.TryEnqueue(ReconcileAllNow);
		}

		private void ReconcileAllNow()
		{
			foreach (var reg in _regs.Values)
			{
				bool want = reg.IsOpen();
				bool have = _windows.ContainsKey(reg.Id);
				if (want && !have) OpenWindow(reg);
				else if (!want && have) CloseWindow(reg.Id, programmatic: true);
			}
		}

		// Own the panel by the main window (see ALWAYS OWNED in the header). Set once, at open.
		private void ApplyOwner(Window window)
		{
			if (_owner is null) return;
			bool ownByMain = _monitorMode() switch
			{
				// MONITOR MODE (multi: TODO) - Multi borrows Single's rule until a second screen exists to build it.
				MonitorMode.Multi => true,
				// Single: always owned by the main window (above Anvil only).
				_ => true,
			};
			var owner = ownByMain ? WinRT.Interop.WindowNative.GetWindowHandle(_owner) : IntPtr.Zero;
			SetOwner(WinRT.Interop.WindowNative.GetWindowHandle(window), owner);
		}

		/// <summary>
		/// Re-applies the owner's light/dark palette to every panel window that is currently open. Called
		/// by <c>MainWindow</c> when the app's theme changes.
		/// </summary>
		/// <remarks>
		/// Important: Needed because a panel takes its palette ONCE, in <see cref="OpenWindow"/> - each is its own
		/// top-level Window with its own XAML tree, so it does not inherit the main window's theme and
		/// nothing propagates a later change to it. Without this, panels left open across a theme switch
		/// keep the previous palette until they are closed and reopened.
		/// </remarks>
		public void ApplyOwnerTheme()
		{
			if (_owner?.Content is not FrameworkElement ownerRoot) return;

			foreach (var window in _windows.Values)
			{
				if (window.Content is FrameworkElement content)
				{
					content.RequestedTheme = ownerRoot.ActualTheme;
				}
			}
		}

		/// <summary>Every panel window open right now (the Theme Tuner walks their trees).</summary>
		public IEnumerable<Window> OpenWindows => _windows.Values;

		/// <summary>Brings an OPEN panel window to the front (restoring it if minimized). Does nothing when it is
		/// closed: opening is always the IsOpen flag's job.</summary>
		public void BringToFront(string id)
		{
			if (!_windows.TryGetValue(id, out var window)) return;
			if (window.AppWindow?.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
			{
				presenter.Restore();
			}
			window.Activate();
		}

		private void OpenWindow(Registration reg)
		{
			if (_owner is null) return;

			// OPEN TIMING (2026-10-10): building the launch's Now + Fore windows was 804 ms of the map-ready chain, and the
			// UI thread froze 0.9-2.6 s right after. Every open logs its phases, all from the start of this method: build
			// (the section's XAML), create (Window + chrome + placement + Activate), loaded / first layout / first
			// rendered frame (the content's own, on later UI ticks) - and whether a debugger is attached, whose XAML
			// tooling hooks every element (compare an F5 launch with a Start-menu one).
			var clock = System.Diagnostics.Stopwatch.StartNew();

			// The section content IS the window content: its dark surface fills the whole window (no panel
			// frame, no backdrop), so growing the window just reveals more of that surface.
			var content = reg.BuildContent();
			var buildMs = clock.ElapsedMilliseconds;

			// Take the DPI scale from the OWNER window (already loaded, so its XamlRoot is available) rather
			// than the new window's - the new window has no XamlRoot until its content loads, which is AFTER
			// Activate. Using it here lets us size + place the window BEFORE showing it, so it appears at the
			// right size/spot instead of flashing at WinUI's default size and then snapping.
			double scale = OwnerScale();
			if (_owner.Content is FrameworkElement ownerRoot)
			{
				content.RequestedTheme = ownerRoot.ActualTheme; // match the main window's light/dark theme
			}

			var window = new Window { Title = reg.Title, Content = content };

			// Extend the dark content into the title-bar area so the native (light) caption bar is replaced by
			// the panel's own dark surface. The default title-bar drag region keeps the window movable - no
			// custom drag element / SetTitleBar needed.
			if (reg.CustomChrome)
			{
				window.ExtendsContentIntoTitleBar = true;
			}

			var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);

			switch (_monitorMode())
			{
				// MONITOR MODE (multi: TODO) - Multi borrows Single's chrome until a second screen exists to build it.
				case MonitorMode.Multi:
				default:
					ApplySingleMonitorChrome(window, hwnd);
					break;
			}

			ApplyOwner(window);

			// Place BEFORE Activate so it opens already-fitted (no default-size flash), then once more after -
			// see PlaceVisibleFrame for why the second call is what makes the 5 px margins exact.
			var saved = SavedPlacement(reg.Id);
			var target = saved is null ? ComputePlacement(reg.Anchor, scale) : (saved.X, saved.Y, saved.Width, saved.Height);
			if (target is { } before) PlaceVisibleFrame(hwnd, before.X, before.Y, before.W, before.H);

			window.Closed += (_, _) => OnWindowClosed(reg);
			_windows[reg.Id] = window;
			window.Activate();

			if (target is { } after) PlaceVisibleFrame(hwnd, after.X, after.Y, after.W, after.H);
			if (TryGetVisibleFrame(hwnd, out var placed)) _placedFrames[reg.Id] = placed;
			// Maximized LAST, on top of its normal frame, so Restore goes back to that frame.
			if (saved is { IsMaximized: true }) (window.AppWindow.Presenter as OverlappedPresenter)?.Maximize();
			// Only now: everything up to here was our own placing.
			window.AppWindow.Changed += (_, e) =>
			{
				if (e.DidPositionChange || e.DidSizeChange || e.DidPresenterChange) Remember(reg.Id, hwnd);
			};
			TraceOpen(reg.Id, content, clock, buildMs, createMs: clock.ElapsedMilliseconds - buildMs);
		}

		// ----- REMEMBERED placement (see the header) -----

		// The window moved, changed size or was maximized / restored: save where it is now. Settings write themselves to disk
		// once changes stop (SettingsService), so a drag is one write.
		private void Remember(string id, IntPtr hwnd)
		{
			if (_isPlacing || !_windows.ContainsKey(id) || IsIconic(hwnd)) return;

			var all = _settings.Settings.WindowPlacements;
			all.TryGetValue(id, out var saved);
			SavedWindowPlacement now;
			if (IsZoomed(hwnd))
			{
				// Maximized: keep the frame it had before, for its Restore button.
				if (saved is not null) now = saved with { IsMaximized = true };
				else if (_placedFrames.TryGetValue(id, out var placed)) now = ToPlacement(placed, isMaximized: true);
				else return;
			}
			else
			{
				if (!TryGetVisibleFrame(hwnd, out var frame)) return;
				// Still where we put it: not the user's doing, so it keeps following its default spot.
				if (saved is null && _placedFrames.TryGetValue(id, out var placed) && placed.Equals(frame)) return;
				now = ToPlacement(frame, isMaximized: false);
			}

			if (now == saved) return;
			// A NEW dictionary - auto-save only sees a replaced value (see AppSettings.WindowPlacements).
			_settings.Settings.WindowPlacements = new Dictionary<string, SavedWindowPlacement>(all) { [id] = now };
		}

		private static SavedWindowPlacement ToPlacement(RECT frame, bool isMaximized) =>
			new(frame.Left, frame.Top, frame.Right - frame.Left, frame.Bottom - frame.Top, isMaximized);

		// The saved placement, or null when there is none or it could not be reached on any screen connected now.
		private SavedWindowPlacement? SavedPlacement(string id)
		{
			if (!_settings.Settings.WindowPlacements.TryGetValue(id, out var saved) || saved is null) return null;

			var titleBand = new RectInt32(saved.X, saved.Y, Math.Max(1, saved.Width), SavedWindowPlacement.TitleBandHeight);
			if (DisplayArea.GetFromRect(titleBand, DisplayAreaFallback.None) is { } screen)
			{
				var area = screen.WorkArea;
				if (saved.IsReachableOn(area.X, area.Y, area.X + area.Width, area.Y + area.Height)) return saved;
			}
			_logger.LogInformation("Window {Id}: its saved spot is off every screen, so it opens in its default spot", id);
			return null;
		}

		/// <summary>Puts every open panel window back in its default spot and size, restoring a maximized or minimized one.
		/// The caller has already forgotten the saved ones (MapViewModel.ResetWindowPositions).</summary>
		public void PlaceAllAtDefault()
		{
			_isPlacing = true;
			try
			{
				foreach (var (id, window) in _windows)
				{
					if (ComputePlacement(_regs[id].Anchor, OwnerScale()) is not { } home) continue;
					var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
					if (IsZoomed(hwnd) || IsIconic(hwnd)) (window.AppWindow.Presenter as OverlappedPresenter)?.Restore();
					// A window minimized while maximized comes back maximized first.
					if (IsZoomed(hwnd)) (window.AppWindow.Presenter as OverlappedPresenter)?.Restore();
					PlaceVisibleFrame(hwnd, home.X, home.Y, home.W, home.H);
					if (TryGetVisibleFrame(hwnd, out var placed)) _placedFrames[id] = placed;
				}
			}
			finally { _isPlacing = false; }
		}

		private double OwnerScale() => (_owner?.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1.0;

		// The rest of OPEN TIMING (see OpenWindow): waits for the content's Loaded, then its first LayoutUpdated, then the
		// next rendered frame, and logs one line. Handlers unhook themselves; nothing here changes the window.
		private void TraceOpen(string id, FrameworkElement content, System.Diagnostics.Stopwatch clock, long buildMs, long createMs)
		{
			long loadedMs = -1, layoutMs = -1;
			void OnLoaded(object s, RoutedEventArgs e)
			{
				content.Loaded -= OnLoaded;
				loadedMs = clock.ElapsedMilliseconds;
				content.LayoutUpdated += OnLayout;
			}
			void OnLayout(object? s, object e)
			{
				content.LayoutUpdated -= OnLayout;
				layoutMs = clock.ElapsedMilliseconds;
				Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnFrame;
			}
			void OnFrame(object? s, object e)
			{
				Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnFrame;
				WindowShown?.Invoke(this, id); // MainWindow logs it ("Launch:" timing)
				_logger.LogInformation(
					"Window {Id} opened in {Total} ms: build {Build} · create+activate {Create} · loaded at {Loaded} · " +
					"first layout at {Layout} · first frame at {Frame} (debugger {Debugger})",
					id, clock.ElapsedMilliseconds, buildMs, createMs, loadedMs, layoutMs, clock.ElapsedMilliseconds,
					System.Diagnostics.Debugger.IsAttached ? "attached" : "not attached");
			}
			content.Loaded += OnLoaded;
		}

		// The single-monitor CHROME POLICY (see the header): taskbar button, minimize + maximize + close, never topmost.
		private static void ApplySingleMonitorChrome(Window window, IntPtr hwnd)
		{
			if (window.AppWindow is AppWindow appWindow)
			{
				// Important: A TASKBAR + ALT-TAB ENTRY, and it is what makes minimize (below) safe: a minimized panel is
				// found again from its taskbar button.
				// Important: IsShownInSwitchers ALONE IS NOT ENOUGH for an OWNED window (every panel is one): an owned window
				// never gets a taskbar button, and minimizing a window with no button collapses it into a small title
				// bar parked at the bottom-left of the screen (over the radar controls) instead of going to the
				// taskbar. WS_EX_APPWINDOW forces the button; it has to land before the first show (Activate).
				appWindow.IsShownInSwitchers = true;
				ForceTaskbarButton(hwnd);

				if (appWindow.Presenter is OverlappedPresenter presenter)
				{
					// Never topmost - "above Anvil" is ownership, applied in ApplyOwner (see the header).
					presenter.IsAlwaysOnTop = false;

					// MINIMIZE + MAXIMIZE + CLOSE - an ordinary window's caption (maximize back on 2026-11-19, with the
					// lock gone). Important: Accepted trade: a minimized panel leaves its menu item ticked with nothing on
					// screen - the taskbar button is the way back. The caption is THREE buttons, ~140 px: every
					// window's title band keeps its right 140 px clear for them.
					presenter.IsMinimizable = true;
					presenter.IsMaximizable = true;
					presenter.IsResizable = true;
				}
			}
		}

		// The panel's designated rect in SCREEN physical px, from the owner's client area and the anchor
		// rules in the PLACEMENT block. Null if the owner can't be measured (the window then opens wherever
		// WinUI puts it, which beats a zero-size window).
		private (int X, int Y, int W, int H)? ComputePlacement(WindowAnchor anchor, double scale)
		{
			if (_owner is null || scale <= 0) return null;

			if (!TryGetReferenceArea(out var origin, out var client)) return null;

			double ownerWidth = (client.Right - client.Left) / scale;
			double ownerHeight = (client.Bottom - client.Top) / scale;
			if (ownerWidth <= 2 * Margin || ownerHeight <= 2 * Margin) return null;

			// The usable band: the owner's top down to the top of the bottom chrome.
			double bottom = Math.Clamp(_availableBottom(), 2 * Margin + 1, ownerHeight);
			double bandHeight = bottom - 2 * Margin;

			double x, y, w, h;
			switch (anchor)
			{
				case WindowAnchor.RightTool:
					w = Math.Min(ToolWidth, ownerWidth - 2 * Margin);
					h = bandHeight;
					x = ownerWidth - Margin - w;
					y = Margin;
					break;
				default:
					// Important: Sized as if BOTH strips were occupied, whether or not they are - see PLACEMENT.
					double reserved = 2 * (Margin + EdgeWidth + Margin);
					w = Math.Min(Math.Max(ownerWidth - reserved, CenterMinWidth), ownerWidth - 2 * Margin);
					h = Math.Min(Math.Max(w * 9 / 16, CenterMinHeight), bandHeight);
					x = (ownerWidth - w) / 2;
					y = Margin + (bandHeight - h) / 2;
					break;
			}

			return (
				origin.X + (int)Math.Round(x * scale),
				origin.Y + (int)Math.Round(y * scale),
				(int)Math.Round(w * scale),
				(int)Math.Round(h * scale));
		}

		// The area panel placement is measured off: its screen-space origin + its size (physical px).
		private bool TryGetReferenceArea(out POINT origin, out RECT client)
		{
			origin = default;
			client = default;
			if (_owner is null) return false;

			switch (_monitorMode())
			{
				// MONITOR MODE (multi: TODO) - Multi will likely measure off a chosen monitor's work area rather
				// than the main window; until it is built it borrows Single's rule.
				case MonitorMode.Multi:
				default:
					// Single: the main window's client area, so the spots travel with it.
					var ownerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(_owner);
					if (!GetClientRect(ownerHwnd, out client)) return false;
					return ClientToScreen(ownerHwnd, ref origin);
			}
		}

		private void OnWindowClosed(Registration reg)
		{
			_windows.Remove(reg.Id);
			_placedFrames.Remove(reg.Id);
			if (_closingProgrammatically.Remove(reg.Id))
			{
				// We closed it (the flag was turned off elsewhere) - the VM is already correct.
				return;
			}
			// The user clicked the window's caption Close: turn the feature off so its top-bar toggle unlatches.
			reg.Close();
		}

		private void CloseWindow(string id, bool programmatic)
		{
			if (!_windows.TryGetValue(id, out var window)) return;
			if (programmatic) _closingProgrammatically.Add(id);
			// Important: Closing the FOREGROUND panel hands activation to whatever Windows picks next - which can be ANOTHER
			// APP (the loading screen closing the PastCast window you just pressed Load in sent Anvil behind Visual
			// Studio, 2026-10-04). Give the focus back to the main window first, so it stays in front.
			if (_owner is not null && !_ownerClosed
				&& NativeWindowInterop.GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(window))
			{
				_owner.Activate();
			}
			window.Close(); // fires Closed -> OnWindowClosed does the cleanup
		}

		private void CloseAll()
		{
			foreach (var id in new List<string>(_windows.Keys))
			{
				CloseWindow(id, programmatic: true);
			}
		}
	}
}
