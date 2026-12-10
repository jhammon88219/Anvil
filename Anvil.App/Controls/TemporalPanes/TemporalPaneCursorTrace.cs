using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// CURSOR TRACE (kept for history; hooked only while a hunt runs - grep "cursor hunt (temporary)" for the call sites).
	/// Records, as "ui cursor.trace" lines in the diagnostics log, from a pane-edge press until 1 s after release:
	/// <list type="bullet">
	/// <item>FRAMES: the cursor Windows really shows on every frame, whether the pointer moved, and which window holds
	/// the pointer and which is under it.</item>
	/// <item>DRAG: each drag step, a lost capture, every write of the window's caption / passthrough input regions.</item>
	/// <item>MESSAGES: every window from the one under the pointer up to the top-level window is subclassed for the
	/// trace, and each cursor-relevant message (WM_SETCURSOR, hit tests, mouse and pointer messages, capture changes)
	/// is logged with the thread's cursor BEFORE and AFTER that window handled it - so a switch to the arrow names
	/// the window and the message that did it. A switch seen on a frame with NO message around it was set outside
	/// the message path.</item>
	/// </list>
	/// <para>WHY (2026-12-10): the pane-edge resize cursor fell back to the arrow while the edge was held. Guessed fixes
	/// (a full-window drag cover, no tooltip mid-drag, the cursor on the pane too) changed nothing.</para>
	/// <para>FOUND so far: the arrow shows ~5 ms after the press, before any region write; the two-way cursor comes back
	/// only for a moment right after each region write (Windows re-asks for the cursor). No Win32 window holds capture
	/// during the drag (XAML capture only), and the window under the pointer is always Anvil's own content bridge - so
	/// the arrow comes from inside Anvil's window. Open: which message / part answers with the arrow (the MESSAGES
	/// part was added to answer that).</para>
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

		private delegate IntPtr SubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

		[DllImport("user32.dll")]
		private static extern bool GetCursorInfo(ref CursorInfo info);

		[DllImport("user32.dll")]
		private static extern IntPtr GetCursor();

		[DllImport("user32.dll")]
		private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

		[DllImport("user32.dll")]
		private static extern IntPtr GetCapture();

		[DllImport("user32.dll")]
		private static extern IntPtr WindowFromPoint(Point point);

		[DllImport("user32.dll")]
		private static extern IntPtr GetParent(IntPtr window);

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);

		[DllImport("comctl32.dll")]
		private static extern bool SetWindowSubclass(IntPtr window, SubclassProc proc, UIntPtr id, UIntPtr data);

		[DllImport("comctl32.dll")]
		private static extern bool RemoveWindowSubclass(IntPtr window, SubclassProc proc, UIntPtr id);

		[DllImport("comctl32.dll")]
		private static extern IntPtr DefSubclassProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

		private static readonly IntPtr Arrow = LoadCursor(IntPtr.Zero, (IntPtr)32512);
		private static readonly IntPtr SizeWestEast = LoadCursor(IntPtr.Zero, (IntPtr)32644);

		// Held in a field: the native side keeps only a pointer to it, so it must not be collected while hooked.
		private static readonly SubclassProc Proc = OnWindowMessage;
		private static readonly UIntPtr SubclassId = (UIntPtr)0x43555253; // "CURS"
		private static readonly List<IntPtr> Hooked = new();

		private static long _start;
		private static bool _on;
		private static IntPtr _last;
		private static int _lastX, _lastY;
		private static long _tailUntil;
		private static string _lastWindows = "";

		public static bool IsOn => _on;

		private static double Ms => Stopwatch.GetElapsedTime(_start).TotalMilliseconds;

		public static void Start(string pane)
		{
			if (!_on) { CompositionTarget.Rendering += OnFrame; }
			_on = true;
			_start = Stopwatch.GetTimestamp();
			_tailUntil = 0;
			_last = IntPtr.Zero;
			_lastWindows = "";
			Note("press", pane);
			HookWindows();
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
			Anvil.Services.RadarDiagnostics.Log("ui", "cursor.trace", ("ms", Math.Round(Ms, 1)), ("event", what),
				("detail", detail));
		}

		private static string CursorName(IntPtr cursor) =>
			cursor == Arrow ? "ARROW" : cursor == SizeWestEast ? "SIZE_WE" : cursor == IntPtr.Zero ? "none" : $"other 0x{cursor.ToInt64():X}";

		private static string Describe(IntPtr window)
		{
			if (window == IntPtr.Zero) { return "none"; }
			var name = new System.Text.StringBuilder(128);
			GetClassName(window, name, name.Capacity);
			return $"{name} 0x{window.ToInt64():X}";
		}

		// ----- FRAMES -----

		private static void OnFrame(object? sender, object e)
		{
			var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
			if (GetCursorInfo(ref info))
			{
				bool moved = info.X != _lastX || info.Y != _lastY;
				if (info.Cursor != _last)
				{
					Note("cursor", $"{CursorName(info.Cursor)} at {info.X},{info.Y} (pointer {(moved ? "moving" : "still")})");
					_last = info.Cursor;
				}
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
				UnhookWindows();
				_on = false;
				CompositionTarget.Rendering -= OnFrame;
			}
		}

		// ----- MESSAGES -----

		// The window under the pointer at the press, and each parent up to the top-level window. Done on the UI thread
		// (the press), which owns them all - a subclass only works on the owning thread.
		private static void HookWindows()
		{
			if (Hooked.Count > 0) { return; }
			var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
			if (!GetCursorInfo(ref info)) { return; }
			for (var window = WindowFromPoint(new Point { X = info.X, Y = info.Y }); window != IntPtr.Zero; window = GetParent(window))
			{
				bool ok = SetWindowSubclass(window, Proc, SubclassId, UIntPtr.Zero);
				Note("hook", $"{Describe(window)} {(ok ? "ok" : "FAILED")}");
				if (ok) { Hooked.Add(window); }
			}
		}

		private static void UnhookWindows()
		{
			foreach (var window in Hooked)
			{
				RemoveWindowSubclass(window, Proc, SubclassId);
			}
			Hooked.Clear();
		}

		private static string? MessageName(uint message) => message switch
		{
			0x0020 => "WM_SETCURSOR",
			0x0084 => "WM_NCHITTEST",
			0x00A0 => "WM_NCMOUSEMOVE",
			0x0200 => "WM_MOUSEMOVE",
			0x0201 => "WM_LBUTTONDOWN",
			0x0202 => "WM_LBUTTONUP",
			0x02A3 => "WM_MOUSELEAVE",
			0x0215 => "WM_CAPTURECHANGED",
			0x0241 => "WM_NCPOINTERUPDATE",
			0x0245 => "WM_POINTERUPDATE",
			0x0246 => "WM_POINTERDOWN",
			0x0247 => "WM_POINTERUP",
			0x0249 => "WM_POINTERENTER",
			0x024A => "WM_POINTERLEAVE",
			0x024C => "WM_POINTERCAPTURECHANGED",
			_ => null,
		};

		private static string HitName(int hit) => hit switch
		{
			-2 => "HTERROR",
			-1 => "HTTRANSPARENT",
			0 => "HTNOWHERE",
			1 => "HTCLIENT",
			2 => "HTCAPTION",
			_ => $"HT{hit}",
		};

		private static IntPtr OnWindowMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
		{
			var name = _on ? MessageName(message) : null;
			if (name is null)
			{
				return DefSubclassProc(window, message, wParam, lParam);
			}

			var before = GetCursor();
			var result = DefSubclassProc(window, message, wParam, lParam);
			var after = GetCursor();

			string detail = message switch
			{
				// lParam: low word = the hit-test code, high word = the mouse message that triggered it; wParam = the
				// window the cursor is over (a child asks its parent first).
				0x0020 => $"over {Describe(wParam)}, hit {HitName((short)(lParam.ToInt64() & 0xFFFF))}, " +
					$"from {MessageName((uint)((lParam.ToInt64() >> 16) & 0xFFFF)) ?? $"0x{(lParam.ToInt64() >> 16) & 0xFFFF:X}"}, " +
					$"returned {result.ToInt64()}",
				0x0084 => $"hit {HitName((int)result.ToInt64())}",
				0x0215 => $"new capture {Describe(lParam)}",
				_ => "",
			};
			var cursor = before == after ? CursorName(after) : $"{CursorName(before)} -> {CursorName(after)} CHANGED";
			Note("msg", $"{Describe(window)} {name} {detail} | cursor {cursor}");
			return result;
		}
	}
}
