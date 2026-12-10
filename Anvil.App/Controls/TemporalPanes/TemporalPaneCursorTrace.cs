using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// TEMPORARY (cursor hunt, 2026-12-10): records what the SYSTEM cursor really is on every frame of a pane-edge drag,
	/// next to the drag's own steps and every write of the window's non-client input regions, as "ui cursor.trace" lines
	/// in the diagnostics log. One drag shows what happens just before the arrow comes back. Remove once the cause is found.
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
