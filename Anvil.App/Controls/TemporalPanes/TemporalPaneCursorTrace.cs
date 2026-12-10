using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// CURSOR TRACE (kept for history; hooked only while a hunt runs - grep "cursor hunt (temporary)" for the call sites).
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
	/// </list>
	/// <para>WHY (2026-12-10): the pane-edge resize cursor fell back to the arrow while the edge was held. Guessed fixes
	/// (a full-window drag cover, no tooltip mid-drag, the cursor on the pane too) changed nothing. The layer rows' drag
	/// mostly keeps its cursor but sometimes glitches too, so it is traced the same way for comparison.</para>
	/// <para>FOUND so far: the arrow shows ~5 ms after the press, before any region write; the two-way cursor comes back
	/// only for a moment right after each region write. No Win32 window holds capture during the drag (XAML capture
	/// only), the window under the pointer is always Anvil's own content bridge, and the bridge and main window got ONLY
	/// hit tests (all HTCLIENT) - no WM_SETCURSOR, no mouse or pointer messages - while their thread's own cursor stayed
	/// one value (0x10007) as the screen cursor flipped. So the cursor is set somewhere other than those two windows.
	/// The thread hooks and window list were added to find where.</para>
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

		public static void Start(string what)
		{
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
			CheckCursor("press");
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
			}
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
				if (changed || MessageName(ret.Message) is not null)
				{
					string extra = ret.Message switch
					{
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
