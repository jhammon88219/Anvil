using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// CURSOR TRACE - UNHOOKED 2026-12-11, kept for history and for the next recheck (docs/bugs.md U15). To hook it again:
	/// TemporalPaneCursorTrace.Start(label, this) right after a drag captures the pointer, Stop("released") first thing in
	/// its EndDrag, and Note(...) anywhere else worth a line (mark each call "// cursor hunt (temporary)").
	/// Runs from a press on a pane edge OR a layer-row grip until 1 s after release, and writes "ui cursor.trace" lines
	/// to the diagnostics log:
	/// <list type="bullet">
	/// <item>CURSOR: each change of the cursor Windows really shows (named from the standard cursor set), with the
	/// pointer position, whether it moved, and WHERE the change was first seen (a frame, or a message on the UI
	/// thread) - plus the UI thread's own cursor, which is a separate value.</item>
	/// <item>DRAG: each drag step, a lost capture, every write of the window's caption / passthrough input regions,
	/// and which window holds the pointer and which is under it.</item>
	/// <item>MESSAGES: thread hooks on the UI thread see EVERY message for every window on it. Mouse, pointer, hit-test,
	/// cursor and capture messages are logged; any SENT message (named or not) during which the screen cursor changed
	/// is logged as CHANGED with its window - so the message that sets the arrow is named. A change with no message
	/// around it was made off the UI thread.</item>
	/// <item>WINDOWS (once per run): every child window of Anvil's main window and every top-level window of the
	/// process, with class, thread and visibility - to find a hidden input window the hooks would otherwise miss.</item>
	/// <item>UNDER THE POINTER: on the frame after each cursor change (and at the press), the XAML elements under the
	/// pointer, top first, with each one's own cursor if it set one - to see whether the arrow lines up with an element
	/// that has no cursor of its own. Also, once per run, the DLL that owns the DcppUserAdapterWindowClass window.</item>
	/// <item>CURSOR SETS: every cursor our own code sets (pane, layer row - one-line notes at each set), plus the cursor
	/// of the dragged control and every ancestor (the map view among them), read on each frame and after each message,
	/// logged when it changes - so a set from code that cannot call this trace (NativeMaps' MapView) still shows.</item>
	/// <item>POINTER EVENTS: every XAML pointer event that reaches the window's root during the run (entered, exited,
	/// moved, pressed, released, capture lost, canceled), handled ones included, with the element it started on.</item>
	/// </list>
	/// <para>WHY (2026-12-10): the pane-edge resize cursor fell back to the arrow while the edge was held. Guessed fixes
	/// (a full-window drag cover, no tooltip mid-drag, the cursor on the pane too) changed nothing. The layer rows' drag
	/// mostly keeps its cursor but sometimes glitches too, so it is traced the same way for comparison.</para>
	/// <para>FOUND so far: the arrow shows ~5 ms after the press, before any region write; the two-way cursor comes back
	/// only for a moment right after each region write. No Win32 window holds capture during the drag (XAML capture
	/// only), the window under the pointer is always Anvil's own content bridge, and the bridge and main window got ONLY
	/// hit tests (all HTCLIENT) - no WM_SETCURSOR, no mouse or pointer messages - while their thread's own cursor stayed
	/// one value (0x10007) as the screen cursor flipped. So the cursor is set somewhere other than those two windows.
	/// The thread hooks and window list were added to find where. They showed EVERY flip (both ways) happens inside
	/// message 0x0060 sent to a hidden DcppUserAdapterWindowClass window on the UI thread (WinUI's input layer); the
	/// thread cursor 0x10007 is WAIT and never changes. The layer rows flip too, just less (0-3 per drag); the pane
	/// edge flipped 82 times in one 10 s drag but only 1-2 times in two other 4 s drags. The UNDER THE POINTER part was
	/// added to learn why WinUI answers ARROW. It showed the arrow over the SAME elements as the two-way cursor (grip,
	/// shield and pane all carrying SizeWestEast) - so the elements are right and WinUI still picks the arrow; the Dcpp
	/// window is CoreMessagingXP.dll (WinUI's dispatcher, Windows App Runtime 2.7). CURSOR SETS and POINTER EVENTS were
	/// added to match each flip to what happened just before it. They showed no code of ours sets a cursor mid-drag
	/// and every pointer event lands on the grip - same events before flips both ways.</para>
	/// <para>ISOLATION TESTS: holding the caption / passthrough region writes during a drag cut the flips from ~80 in a
	/// 10 s drag to a handful (kept: MainWindow.Caption holds them while a pane edge is held). Switching pointer capture
	/// off froze the drag - the drag cover had no handlers of its own, so the release was never handled.</para>
	/// <para>OUTCOME (2026-12-11): a deep-research pass matched all of this to a known, open WinUI bug: Windows App SDK
	/// 2.x re-picks the cursor on layout passes and often lands on the arrow (microsoft-ui-xaml #11543, bisected to 2.0,
	/// stable on 1.8; tooltips opening (PR #12479) do it too). Kept: capture on the edge, the region hold, the tooltip
	/// closed at the press. Removed: the drag cover and the cursor on the pane (they did nothing). Accepted: live resize
	/// with rare short flips until WinUI fixes it. Story in docs/bugs.md U15.</para>
	/// </summary>
	internal static class TemporalPaneCursorTrace
	{
		[StructLayout(LayoutKind.Sequential)]
		private struct CursorInfo
		{
			public int Size;
			public int Flags;
			public IntPtr Cursor;
			public int X, Y;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct Point { public int X, Y; }

		[StructLayout(LayoutKind.Sequential)]
		private struct Msg
		{
			public IntPtr Window;
			public uint Message;
			public IntPtr WParam, LParam;
			public uint Time;
			public Point Pt;
		}

		[StructLayout(LayoutKind.Sequential)]
		private struct CallWndProcRetInfo { public IntPtr Result, LParam, WParam; public uint Message; public IntPtr Window; }

		[StructLayout(LayoutKind.Sequential)]
		private struct Rect { public int Left, Top, Right, Bottom; }

		private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
		private delegate bool EnumProc(IntPtr window, IntPtr data);

		[DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
		[DllImport("user32.dll")] private static extern IntPtr GetCursor();
		[DllImport("user32.dll")] private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
		[DllImport("user32.dll")] private static extern IntPtr GetCapture();
		[DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
		[DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
		[DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
		[DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
		[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
		[DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr data);
		[DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr data);
		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);
		[DllImport("user32.dll")] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint thread);
		[DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
		[DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
		[DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
		[DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
		[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
		[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetModuleFileName(IntPtr module, System.Text.StringBuilder name, int max);

		// UIElement.ProtectedCursor is protected; read by reflection so the trace can show each element's own cursor.
		private static readonly PropertyInfo? ProtectedCursorProperty =
			typeof(UIElement).GetProperty("ProtectedCursor", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

		private static UIElement? _root;
		private static double _scale = 1;
		private static (int X, int Y, string Cursor, string Where)? _pendingHitTest;
		private static bool _loggedDcppOwner;

		// The dragged control and its ancestors, with the cursor each had when last read.
		private static readonly List<(UIElement Element, string Cursor)> Watched = new();
		private static UIElement? _eventsRoot;

		private const int WhGetMessage = 3, WhCallWndProc = 4, WhCallWndProcRet = 12;

		// The standard Windows cursors, so a handle in the log reads as a name.
		private static readonly Dictionary<IntPtr, string> CursorNames = BuildCursorNames();

		private static Dictionary<IntPtr, string> BuildCursorNames()
		{
			var names = new Dictionary<IntPtr, string>();
			void Add(int id, string name)
			{
				var handle = LoadCursor(IntPtr.Zero, (IntPtr)id);
				if (handle != IntPtr.Zero) { names.TryAdd(handle, name); }
			}
			Add(32512, "ARROW"); Add(32513, "IBEAM"); Add(32514, "WAIT"); Add(32515, "CROSS"); Add(32516, "UPARROW");
			Add(32642, "SIZE_NWSE"); Add(32643, "SIZE_NESW"); Add(32644, "SIZE_WE"); Add(32645, "SIZE_NS");
			Add(32646, "SIZE_ALL"); Add(32648, "NO"); Add(32649, "HAND"); Add(32650, "APPSTARTING"); Add(32651, "HELP");
			Add(32671, "PIN"); Add(32672, "PERSON");
			return names;
		}

		// Held in fields: the native side keeps only pointers to them, so they must not be collected while hooked.
		private static readonly HookProc GetMessageProc = OnGetMessage;
		private static readonly HookProc CallWndProcProc = OnCallWndProc;
		private static readonly HookProc CallWndProcRetProc = OnCallWndProcRet;
		private static readonly List<IntPtr> Hooks = new();
		private static readonly Stack<IntPtr> CursorBeforeSent = new();

		private static long _start;
		private static bool _on;
		private static IntPtr _last;
		private static IntPtr _lastThreadCursor;
		private static int _lastX, _lastY;
		private static long _tailUntil;
		private static string _lastWindows = "";
		private static bool _listedWindows;

		public static bool IsOn => _on;

		private static double Ms => Stopwatch.GetElapsedTime(_start).TotalMilliseconds;

		public static void Start(string what, UIElement? from = null)
		{
			if (from?.XamlRoot is { } xamlRoot)
			{
				_root = xamlRoot.Content;
				_scale = xamlRoot.RasterizationScale;
			}
			if (!_on) { CompositionTarget.Rendering += OnFrame; }
			_on = true;
			_start = Stopwatch.GetTimestamp();
			_tailUntil = 0;
			_last = IntPtr.Zero;
			_lastThreadCursor = IntPtr.Zero;
			_lastWindows = "";
			Note("press", $"{what}, ui thread {GetCurrentThreadId()}");
			ListWindows();
			HookThread();
			WatchAncestors(from);
			HookPointerEvents();
			CheckCursor("press");
		}

		// ----- CURSOR SETS -----

		private static string OwnCursor(UIElement element)
		{
			try
			{
				var own = ProtectedCursorProperty?.GetValue(element);
				return own is InputSystemCursor system ? system.CursorShape.ToString() : own is null ? "none" : own.GetType().Name;
			}
			catch (Exception ex)
			{
				return $"? {ex.GetType().Name}";
			}
		}

		private static string ElementName(UIElement element)
		{
			var name = (element as FrameworkElement)?.Name;
			return element.GetType().Name + (string.IsNullOrEmpty(name) ? "" : $"#{name}");
		}

		private static void WatchAncestors(UIElement? from)
		{
			Watched.Clear();
			for (var node = from as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
			{
				if (node is UIElement element) { Watched.Add((element, OwnCursor(element))); }
			}
			Note("watching", string.Join(" < ", Watched.Select(w => $"{ElementName(w.Element)} [{w.Cursor}]")));
		}

		private static void CheckWatched(string where)
		{
			for (int i = 0; i < Watched.Count; i++)
			{
				var (element, was) = Watched[i];
				var now = OwnCursor(element);
				if (now != was)
				{
					Note("cursor set seen", $"{ElementName(element)} {was} -> {now}, seen at {where}");
					Watched[i] = (element, now);
				}
			}
		}

		// ----- POINTER EVENTS -----

		private static void HookPointerEvents()
		{
			if (_root is not { } root || root == _eventsRoot) { return; }
			_eventsRoot = root;
			void Add(RoutedEvent routed, string name) =>
				root.AddHandler(routed, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) => OnPointerEvent(name, e)), true);
			Add(UIElement.PointerEnteredEvent, "entered");
			Add(UIElement.PointerExitedEvent, "exited");
			Add(UIElement.PointerMovedEvent, "moved");
			Add(UIElement.PointerPressedEvent, "pressed");
			Add(UIElement.PointerReleasedEvent, "released");
			Add(UIElement.PointerCaptureLostEvent, "capture lost");
			Add(UIElement.PointerCanceledEvent, "canceled");
		}

		private static void OnPointerEvent(string name, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
		{
			if (!_on) { return; }
			var source = e.OriginalSource is UIElement element ? ElementName(element) : e.OriginalSource?.GetType().Name ?? "none";
			Note("pointer", $"{name} on {source}{(e.Handled ? " (handled)" : "")}");
		}

		/// <summary>The drag ended; keep watching the cursor a short while after.</summary>
		public static void Stop(string why)
		{
			if (!_on) { return; }
			Note("end", why);
			_tailUntil = Stopwatch.GetTimestamp() + Stopwatch.Frequency; // one more second
		}

		public static void Note(string what, object? detail = null)
		{
			if (!_on) { return; }
			Anvil.Services.RadarDiagnostics.Log("ui", "cursor.trace", ("ms", Math.Round(Ms, 2)), ("event", what),
				("detail", detail));
		}

		private static string CursorName(IntPtr cursor) =>
			cursor == IntPtr.Zero ? "none" : CursorNames.TryGetValue(cursor, out var name) ? name : $"other 0x{cursor.ToInt64():X}";

		private static string Describe(IntPtr window)
		{
			if (window == IntPtr.Zero) { return "none"; }
			var name = new System.Text.StringBuilder(128);
			GetClassName(window, name, name.Capacity);
			return $"{name} 0x{window.ToInt64():X}";
		}

		// Logs the screen cursor and the UI thread's own cursor when either changed since last seen; "where" says what
		// was happening when the change was first noticed.
		private static void CheckCursor(string where)
		{
			var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
			if (!GetCursorInfo(ref info)) { return; }
			bool moved = info.X != _lastX || info.Y != _lastY;
			if (info.Cursor != _last)
			{
				Note("cursor", $"{CursorName(info.Cursor)} at {info.X},{info.Y} (pointer {(moved ? "moving" : "still")}), seen at {where}");
				_last = info.Cursor;
				// The XAML hit test runs on the next frame, not here: here may be inside WinUI's own input handling.
				_pendingHitTest = (info.X, info.Y, CursorName(info.Cursor), where);
			}
			CheckWatched(where);
			var thread = GetCursor();
			if (thread != _lastThreadCursor)
			{
				Note("thread cursor", $"{CursorName(thread)}, seen at {where}");
				_lastThreadCursor = thread;
			}
		}

		// ----- FRAMES -----

		private static void OnFrame(object? sender, object e)
		{
			CheckCursor("frame");
			if (_pendingHitTest is { } pending)
			{
				_pendingHitTest = null;
				LogUnderPointer(pending.X, pending.Y, pending.Cursor, pending.Where);
			}
			var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
			if (GetCursorInfo(ref info))
			{
				_lastX = info.X;
				_lastY = info.Y;

				// Which window holds the pointer, and which is under it: Windows asks THAT window for the cursor.
				var windows = $"capture {Describe(GetCapture())}, under {Describe(WindowFromPoint(new Point { X = info.X, Y = info.Y }))}";
				if (windows != _lastWindows)
				{
					Note("windows", windows);
					_lastWindows = windows;
				}
			}
			if (_tailUntil != 0 && Stopwatch.GetTimestamp() > _tailUntil)
			{
				Note("trace off");
				UnhookThread();
				_on = false;
				CompositionTarget.Rendering -= OnFrame;
			}
		}

		// ----- UNDER THE POINTER -----

		private static void LogUnderPointer(int x, int y, string cursor, string where)
		{
			try
			{
				var window = WindowFromPoint(new Point { X = x, Y = y });
				if (_root is null || !Describe(window).StartsWith("Microsoft.UI.Content.DesktopChildSiteBridge"))
				{
					Note("under pointer", $"for {cursor} ({where}): not the main content ({Describe(window)})");
					return;
				}
				var client = new Point { X = x, Y = y };
				ScreenToClient(window, ref client);
				var dip = new global::Windows.Foundation.Point(client.X / _scale, client.Y / _scale);
				var elements = VisualTreeHelper.FindElementsInHostCoordinates(dip, _root, false).Take(10)
					.Select(DescribeElement);
				Note("under pointer", $"for {cursor} ({where}) at {dip.X:0},{dip.Y:0}: {string.Join(" > ", elements)}");
			}
			catch (Exception ex)
			{
				Note("under pointer", $"failed: {ex.GetType().Name} {ex.Message}");
			}
		}

		private static string DescribeElement(UIElement element)
		{
			var name = (element as FrameworkElement)?.Name;
			string text = element.GetType().Name + (string.IsNullOrEmpty(name) ? "" : $"#{name}");
			try
			{
				var own = ProtectedCursorProperty?.GetValue(element);
				if (own is InputSystemCursor system) { text += $" [cursor {system.CursorShape}]"; }
				else if (own is not null) { text += $" [cursor {own.GetType().Name}]"; }
			}
			catch (Exception ex)
			{
				text += $" [cursor ? {ex.GetType().Name}]";
			}
			return text;
		}

		private static void LogDcppOwner(IntPtr window)
		{
			if (_loggedDcppOwner) { return; }
			_loggedDcppOwner = true;
			var module = GetWindowLongPtr(window, -6); // GWLP_HINSTANCE
			var path = new System.Text.StringBuilder(260);
			GetModuleFileName(module, path, path.Capacity);
			Note("dcpp owner", $"{Describe(window)} module {path}");
		}

		// ----- WINDOWS -----

		private static void ListWindows()
		{
			if (_listedWindows) { return; }
			_listedWindows = true;
			var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
			if (!GetCursorInfo(ref info)) { return; }
			var root = GetAncestor(WindowFromPoint(new Point { X = info.X, Y = info.Y }), 2); // GA_ROOT
			uint ourProcess = (uint)Environment.ProcessId;

			string Line(IntPtr window)
			{
				uint thread = GetWindowThreadProcessId(window, out uint process);
				GetWindowRect(window, out var r);
				return $"{Describe(window)} thread {thread} process {process}{(process == ourProcess ? "" : " (OTHER)")} " +
					$"{(IsWindowVisible(window) ? "visible" : "hidden")} {r.Left},{r.Top} {r.Right - r.Left}x{r.Bottom - r.Top}";
			}

			Note("window root", Line(root));
			EnumChildWindows(root, (window, _) => { Note("window child", Line(window)); return true; }, IntPtr.Zero);
			EnumWindows((window, _) =>
			{
				GetWindowThreadProcessId(window, out uint process);
				if (process == ourProcess && window != root) { Note("window top-level", Line(window)); }
				return true;
			}, IntPtr.Zero);
		}

		// ----- MESSAGES -----

		private static void HookThread()
		{
			if (Hooks.Count > 0) { return; }
			uint thread = GetCurrentThreadId();
			foreach (var (kind, proc, name) in new[]
			{
				(WhGetMessage, GetMessageProc, "posted"),
				(WhCallWndProc, CallWndProcProc, "sent"),
				(WhCallWndProcRet, CallWndProcRetProc, "sent-return"),
			})
			{
				var hook = SetWindowsHookEx(kind, proc, IntPtr.Zero, thread);
				Note("hook", $"{name} {(hook == IntPtr.Zero ? "FAILED" : "ok")}");
				if (hook != IntPtr.Zero) { Hooks.Add(hook); }
			}
		}

		private static void UnhookThread()
		{
			foreach (var hook in Hooks) { UnhookWindowsHookEx(hook); }
			Hooks.Clear();
			CursorBeforeSent.Clear();
		}

		private static string? MessageName(uint message) => message switch
		{
			0x0020 => "WM_SETCURSOR",
			0x0084 => "WM_NCHITTEST",
			0x00A0 => "WM_NCMOUSEMOVE",
			0x00A1 => "WM_NCLBUTTONDOWN",
			0x0200 => "WM_MOUSEMOVE",
			0x0201 => "WM_LBUTTONDOWN",
			0x0202 => "WM_LBUTTONUP",
			0x02A1 => "WM_MOUSEHOVER",
			0x02A2 => "WM_NCMOUSELEAVE",
			0x02A3 => "WM_MOUSELEAVE",
			0x0215 => "WM_CAPTURECHANGED",
			0x0241 => "WM_NCPOINTERUPDATE",
			0x0245 => "WM_POINTERUPDATE",
			0x0246 => "WM_POINTERDOWN",
			0x0247 => "WM_POINTERUP",
			0x0249 => "WM_POINTERENTER",
			0x024A => "WM_POINTERLEAVE",
			0x024C => "WM_POINTERCAPTURECHANGED",
			0x0251 => "WM_POINTERROUTEDTO",
			0x0252 => "WM_POINTERROUTEDAWAY",
			0x0253 => "WM_POINTERROUTEDRELEASED",
			_ => null,
		};

		private static string Name(uint message) => MessageName(message) ?? $"msg 0x{message:X4}";

		// Posted messages (mouse and pointer input arrive this way), logged as they are taken off the queue.
		private static IntPtr OnGetMessage(int code, IntPtr wParam, IntPtr lParam)
		{
			if (_on && code >= 0 && wParam == (IntPtr)1) // PM_REMOVE: taken, not just peeked
			{
				var msg = Marshal.PtrToStructure<Msg>(lParam);
				if (MessageName(msg.Message) is { } name)
				{
					Note("posted", $"{Describe(msg.Window)} {name}");
					CheckCursor($"posted {name}");
				}
			}
			return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
		}

		// Sent messages (WM_SETCURSOR, hit tests): the screen cursor is read before and after each one is handled.
		private static IntPtr OnCallWndProc(int code, IntPtr wParam, IntPtr lParam)
		{
			if (_on && code >= 0)
			{
				var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
				CursorBeforeSent.Push(GetCursorInfo(ref info) ? info.Cursor : IntPtr.Zero);
			}
			return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
		}

		private static IntPtr OnCallWndProcRet(int code, IntPtr wParam, IntPtr lParam)
		{
			if (_on && code >= 0 && CursorBeforeSent.Count > 0)
			{
				var ret = Marshal.PtrToStructure<CallWndProcRetInfo>(lParam);
				var before = CursorBeforeSent.Pop();
				var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
				var after = GetCursorInfo(ref info) ? info.Cursor : IntPtr.Zero;
				bool changed = before != after;
				if (ret.Message == 0x0060 && !_loggedDcppOwner) { LogDcppOwner(ret.Window); }
				if (changed || MessageName(ret.Message) is not null)
				{
					string extra = ret.Message switch
					{
						0x0060 => $" wParam 0x{ret.WParam.ToInt64():X} lParam 0x{ret.LParam.ToInt64():X}",
						0x0020 => $" over {Describe(ret.WParam)}, returned {ret.Result.ToInt64()}",
						0x0084 => $" hit {ret.Result.ToInt64()}",
						_ => "",
					};
					Note("sent", $"{Describe(ret.Window)} {Name(ret.Message)}{extra} | screen cursor " +
						(changed ? $"{CursorName(before)} -> {CursorName(after)} CHANGED" : CursorName(after)));
				}
				CheckCursor($"sent {Name(ret.Message)}");
			}
			return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
		}
	}
}
