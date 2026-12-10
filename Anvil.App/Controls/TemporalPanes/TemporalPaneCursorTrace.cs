using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// CURSOR TRACE (kept for history; hooked only while a hunt runs - grep "cursor hunt (temporary)" for the call sites).
	/// Records, as "ui cursor.trace" lines in the diagnostics log: the cursor Windows really shows on every frame of a
	/// pane-edge drag (and 1 s after), whether the pointer moved, each drag step, a lost capture, every write of the
	/// window's caption / passthrough input regions, and which window holds the pointer and which is under it.
	/// <para>WHY (2026-12-10): the pane-edge resize cursor fell back to the arrow while the edge was held. Guessed fixes
	/// (a full-window drag cover, no tooltip mid-drag, the cursor on the pane too) changed nothing.</para>
	/// <para>FOUND so far: the arrow shows ~5 ms after the press, before any region write; the two-way cursor comes back
	/// only for a moment right after each region write (Windows re-asks for the cursor). No Win32 window holds capture
	/// during the drag (XAML capture only), and the window under the pointer is always Anvil's own content bridge - so
	/// the arrow comes from inside Anvil's window. Open: which message / part answers with the arrow.</para>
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

		[DllImport("user32.dll")]
		private static extern bool GetCursorInfo(ref CursorInfo info);

		[DllImport("user32.dll")]
		private static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);

		[DllImport("user32.dll")]
		private static extern IntPtr GetCapture();

		[DllImport("user32.dll")]
		private static extern IntPtr WindowFromPoint(Point point);

		[DllImport("user32.dll", CharSet = CharSet.Unicode)]
		private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int max);

		[StructLayout(LayoutKind.Sequential)]
		private struct Point { public int X, Y; }

		private static string Describe(IntPtr window)
		{
			if (window == IntPtr.Zero) { return "none"; }
			var name = new System.Text.StringBuilder(128);
			GetClassName(window, name, name.Capacity);
			return $"{name} 0x{window.ToInt64():X}";
		}

		private static string _lastWindows = "";

		private static readonly IntPtr Arrow = LoadCursor(IntPtr.Zero, (IntPtr)32512);
		private static readonly IntPtr SizeWestEast = LoadCursor(IntPtr.Zero, (IntPtr)32644);

		private static long _start;
		private static bool _on;
		private static IntPtr _last;
		private static int _lastX, _lastY;
		private static long _tailUntil;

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

		private static void OnFrame(object? sender, object e)
		{
			var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
			if (GetCursorInfo(ref info))
			{
				bool moved = info.X != _lastX || info.Y != _lastY;
				if (info.Cursor != _last)
				{
					var name = info.Cursor == Arrow ? "ARROW" : info.Cursor == SizeWestEast ? "SIZE_WE" : $"other 0x{info.Cursor.ToInt64():X}";
					Note("cursor", $"{name} at {info.X},{info.Y} (pointer {(moved ? "moving" : "still")})");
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
				_on = false;
				CompositionTarget.Rendering -= OnFrame;
			}
		}
	}
}
