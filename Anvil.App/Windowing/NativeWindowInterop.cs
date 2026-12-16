using System;
using System.Runtime.InteropServices;

namespace Anvil.Windowing
{
	/// <summary>
	/// The Win32 calls <see cref="WindowManager"/> needs and WinUI's AppWindow does not offer: the VISIBLE frame
	/// of a window (Windows 11 pads every resizable window with an invisible resize border, so the outer rect
	/// AppWindow reports is wider than what you see), and Win32 ownership + a forced taskbar button.
	/// Nothing else in the app touches Win32; keep it that way.
	/// </summary>
	internal static class NativeWindowInterop
	{
		[StructLayout(LayoutKind.Sequential)]
		public struct RECT
		{
			public int Left, Top, Right, Bottom;
		}

		[StructLayout(LayoutKind.Sequential)]
		public struct POINT
		{
			public int X, Y;
		}

		public const uint SWP_NOZORDER = 0x0004;
		public const uint SWP_NOACTIVATE = 0x0010;

		private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

		[DllImport("user32.dll")]
		private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

		[DllImport("user32.dll")]
		public static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

		[DllImport("user32.dll")]
		public static extern IntPtr GetForegroundWindow();

		/// <summary>The window is MAXIMIZED. Asked of Win32 because it is already true when a maximize reports its new size;
		/// AppWindow's presenter can still say Restored then.</summary>
		[DllImport("user32.dll")]
		public static extern bool IsZoomed(IntPtr hWnd);

		/// <summary>The window is MINIMIZED.</summary>
		[DllImport("user32.dll")]
		public static extern bool IsIconic(IntPtr hWnd);

		[DllImport("user32.dll")]
		public static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

		[DllImport("user32.dll")]
		private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

		[DllImport("dwmapi.dll")]
		private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out RECT value, int size);

		// x64-only app, so the Ptr variant always exists (it's a macro over SetWindowLong on 32-bit).
		[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
		private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

		private const int GWLP_HWNDPARENT = -8;
		private const int GWL_EXSTYLE = -20;
		private const long WS_EX_APPWINDOW = 0x00040000;

		[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
		private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

		/// <summary>
		/// Give <paramref name="hWnd"/> a taskbar button even while it is OWNED. Windows never puts an owned window
		/// on the taskbar on its own, and a minimized window with no taskbar button collapses into a little title
		/// bar parked at the bottom-left of the screen instead of going to the taskbar. Important: Call BEFORE the window
		/// is first shown - the taskbar decides on a window's button when it appears.
		/// </summary>
		public static void ForceTaskbarButton(IntPtr hWnd)
		{
			long exStyle = GetWindowLongPtr(hWnd, GWL_EXSTYLE).ToInt64();
			SetWindowLongPtr(hWnd, GWL_EXSTYLE, new IntPtr(exStyle | WS_EX_APPWINDOW));
		}

		/// <summary>
		/// Make <paramref name="hWnd"/> an OWNED window of <paramref name="ownerHwnd"/> (or un-own it with
		/// <see cref="IntPtr.Zero"/>). An owned window always stacks above its owner and moves through the
		/// z-order WITH it, so it sits over Anvil without floating over other apps the way topmost does.
		/// </summary>
		public static void SetOwner(IntPtr hWnd, IntPtr ownerHwnd) =>
			SetWindowLongPtr(hWnd, GWLP_HWNDPARENT, ownerHwnd);

		/// <summary>
		/// Move and size <paramref name="hWnd"/> so its VISIBLE frame lands exactly on the given physical-pixel
		/// rect, by measuring the invisible border (outer rect vs DWM's extended frame bounds) and growing the
		/// outer rect by it.
		/// </summary>
		/// <remarks>
		/// Important: SELF-CORRECTING, which is why the manager calls it twice. Before a window is shown DWM may report no
		/// frame bounds, so the border reads as zero and the first call lands a few pixels off; the call after
		/// Activate measures the real border and nudges it home in the same UI tick, before the first frame is
		/// composed. Once placed, calling it again is a no-op.
		/// </remarks>
		public static void PlaceVisibleFrame(IntPtr hWnd, int x, int y, int width, int height)
		{
			if (!GetWindowRect(hWnd, out var outer))
			{
				return;
			}

			if (DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var visible, Marshal.SizeOf<RECT>()) != 0)
			{
				visible = outer;
			}

			int left = visible.Left - outer.Left;
			int top = visible.Top - outer.Top;
			int right = outer.Right - visible.Right;
			int bottom = outer.Bottom - visible.Bottom;

			SetWindowPos(hWnd, IntPtr.Zero,
				x - left, y - top, width + left + right, height + top + bottom,
				SWP_NOZORDER | SWP_NOACTIVATE);
		}

		/// <summary>The rect <see cref="PlaceVisibleFrame"/> would take to put the window exactly where it is now.</summary>
		public static bool TryGetVisibleFrame(IntPtr hWnd, out RECT frame) =>
			DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out frame, Marshal.SizeOf<RECT>()) == 0
			|| GetWindowRect(hWnd, out frame);
	}
}
