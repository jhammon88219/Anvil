using System.Runtime.InteropServices;

namespace DragDock.WinUI
{
	/// <summary>
	/// The Win32 calls the floating windows need that WinUI's AppWindow does not offer: ownership, where a window's client
	/// area sits on the screen, and the cursor, keys and move-loop messages the drags read.
	/// </summary>
	internal static class NativeMethods
	{
		private const int GWLP_HWNDPARENT = -8;

		[StructLayout(LayoutKind.Sequential)]
		internal struct POINT
		{
			public int X;
			public int Y;
		}

		[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
		private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

		[DllImport("user32.dll")]
		internal static extern IntPtr GetForegroundWindow();

		[DllImport("user32.dll")]
		private static extern IntPtr GetTopWindow(IntPtr parent);

		[DllImport("user32.dll")]
		private static extern IntPtr GetWindow(IntPtr hWnd, uint which);

		private const uint GW_HWNDNEXT = 2;

		/// <summary>The one of these windows that lies above the others.</summary>
		internal static IntPtr TopmostOf(IReadOnlyCollection<IntPtr> windows)
		{
			for (var w = GetTopWindow(IntPtr.Zero); w != IntPtr.Zero; w = GetWindow(w, GW_HWNDNEXT))
			{
				if (windows.Contains(w)) return w;
			}
			return IntPtr.Zero;
		}

		[StructLayout(LayoutKind.Sequential)]
		internal struct RECT
		{
			public int Left;
			public int Top;
			public int Right;
			public int Bottom;
		}

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

		[DllImport("dwmapi.dll")]
		private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out RECT value, int size);

		private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

		/// <summary>The part of a window's frame that is not drawn (where it is grabbed to resize it): how wide it is on each side, physical px.</summary>
		internal static RECT UnseenFrame(IntPtr hWnd)
		{
			if (!GetWindowRect(hWnd, out var all) || DwmGetWindowAttribute(hWnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var seen, Marshal.SizeOf<RECT>()) != 0) return default;
			return new RECT { Left = seen.Left - all.Left, Top = seen.Top - all.Top, Right = all.Right - seen.Right, Bottom = all.Bottom - seen.Bottom };
		}

		private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

		/// <summary>Square corners, or Windows' own round ones again. Windows 11; Windows 10 has only square ones.</summary>
		internal static void SetSquareCorners(IntPtr hWnd, bool square)
		{
			int value = square ? 1 : 0; // DWMWCP_DONOTROUND, DWMWCP_DEFAULT
			DwmSetWindowAttribute(hWnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int));
		}

		// -- DRAGGING: the cursor, the keys, and the end of Windows' own title-bar move --

		internal const int VK_LBUTTON = 0x01;
		internal const int VK_RBUTTON = 0x02;
		internal const int VK_CONTROL = 0x11;
		internal const int VK_ESCAPE = 0x1B;
		private const int SM_CXDRAG = 68;
		private const int SM_CYDRAG = 69;
		private const int SM_SWAPBUTTON = 23;

		internal const uint WM_CONTEXTMENU = 0x007B;
		internal const uint WM_NCLBUTTONDBLCLK = 0x00A3;
		internal const uint WM_NCRBUTTONUP = 0x00A5;
		internal const int HTCAPTION = 2;
		internal const uint WM_MOVING = 0x0216;
		internal const uint WM_ENTERSIZEMOVE = 0x0231;
		internal const uint WM_EXITSIZEMOVE = 0x0232;

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool GetCursorPos(out POINT point);

		[DllImport("user32.dll")]
		private static extern short GetAsyncKeyState(int vKey);

		[DllImport("user32.dll")]
		private static extern int GetSystemMetrics(int index);

		/// <summary>True while the key or mouse button is down right now, whichever window has the input.</summary>
		internal static bool IsDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

		/// <summary>True while the primary mouse button is down (the right one when the user swapped them).</summary>
		internal static bool IsPrimaryButtonDown() => IsDown(GetSystemMetrics(SM_SWAPBUTTON) != 0 ? VK_RBUTTON : VK_LBUTTON);

		/// <summary>How far the pointer must move, in physical px, before a press becomes a drag (the system setting).</summary>
		internal static (int X, int Y) DragThreshold() => (Math.Max(1, GetSystemMetrics(SM_CXDRAG)), Math.Max(1, GetSystemMetrics(SM_CYDRAG)));

		private const int SM_CXDOUBLECLK = 36;
		private const int SM_CYDOUBLECLK = 37;

		[DllImport("user32.dll")]
		private static extern uint GetDoubleClickTime();

		/// <summary>True if a press here makes a double-click with the one before it (the system's settings).</summary>
		internal static bool IsDoubleClick(POINT before, long beforeMs, POINT now, long nowMs) =>
			nowMs - beforeMs <= GetDoubleClickTime()
			&& Math.Abs(now.X - before.X) <= GetSystemMetrics(SM_CXDOUBLECLK) / 2 && Math.Abs(now.Y - before.Y) <= GetSystemMetrics(SM_CYDOUBLECLK) / 2;

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool ScreenToClient(IntPtr hWnd, ref POINT point);

		internal delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, UIntPtr idSubclass, UIntPtr refData);

		[DllImport("comctl32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr idSubclass, UIntPtr refData);

		[DllImport("comctl32.dll", SetLastError = true)]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc proc, UIntPtr idSubclass);

		[DllImport("comctl32.dll")]
		internal static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

		// -- THE GUIDE'S WINDOW: on top of its siblings without taking focus, cut to the guides' shape --

		private static readonly IntPtr HWND_TOP = IntPtr.Zero;
		private const uint SWP_NOSIZE = 0x0001;
		private const uint SWP_NOMOVE = 0x0002;
		private const uint SWP_NOACTIVATE = 0x0010;

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

		[DllImport("dwmapi.dll")]
		private static extern int DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

		/// <summary>Raises the window above the other windows of its owner, without activating it.</summary>
		internal static void BringToTopNoActivate(IntPtr hWnd) => SetWindowPos(hWnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

		private const int GWL_STYLE = -16;
		private const long WS_POPUP = 0x80000000;
		private const long WS_CAPTION = 0x00C00000; // the border and the dialog frame
		private const long WS_SYSMENU = 0x00080000;
		private const long WS_THICKFRAME = 0x00040000;
		private const uint SWP_NOZORDER = 0x0004;
		private const uint SWP_FRAMECHANGED = 0x0020;

		[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
		private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

		/// <summary>
		/// Takes away all that is left of a window's frame, so it can be as small as asked. WinUI's SetBorderAndTitleBar(false, false)
		/// hides the frame but leaves the frame styles on, and Windows then keeps the window at least as wide as a title bar needs
		/// (136 px), whatever size it is given.
		/// </summary>
		internal static void RemoveFrame(IntPtr hWnd)
		{
			var style = (long)GetWindowLongPtr(hWnd, GWL_STYLE);
			style = (style & ~(WS_CAPTION | WS_SYSMENU | WS_THICKFRAME)) | WS_POPUP;
			SetWindowLongPtr(hWnd, GWL_STYLE, unchecked((IntPtr)style));
			SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
		}

		[DllImport("gdi32.dll")]
		private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

		[DllImport("gdi32.dll")]
		private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int cornerWidth, int cornerHeight);

		[DllImport("gdi32.dll")]
		private static extern int CombineRgn(IntPtr to, IntPtr first, IntPtr second, int mode);

		[DllImport("gdi32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		private static extern bool DeleteObject(IntPtr handle);

		[DllImport("user32.dll")]
		private static extern int SetWindowRgn(IntPtr hWnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

		private const int RGN_OR = 2;

		/// <summary>Cuts a window down to these round-cornered squares (physical px from its top-left). The rest of it is neither drawn
		/// nor clickable.</summary>
		internal static void CutToSquares(IntPtr hWnd, IEnumerable<Windows.Graphics.RectInt32> squares, int radius)
		{
			var all = CreateRectRgn(0, 0, 0, 0);
			foreach (var square in squares)
			{
				// One px more at the right and bottom: a round region leaves out its last row and column.
				var one = CreateRoundRectRgn(square.X, square.Y, square.X + square.Width + 1, square.Y + square.Height + 1, 2 * radius, 2 * radius);
				CombineRgn(all, all, one, RGN_OR);
				DeleteObject(one);
			}
			if (SetWindowRgn(hWnd, all, true) == 0) DeleteObject(all); // taken over by Windows when it works
		}

		private const int DWMWA_CLOAK = 13;

		/// <summary>Cloaks a window (it shows and draws, but is not put on the screen) or lifts the cloak.</summary>
		internal static void SetCloaked(IntPtr hWnd, bool cloaked)
		{
			int value = cloaked ? 1 : 0;
			DwmSetWindowAttribute(hWnd, DWMWA_CLOAK, ref value, sizeof(int));
		}

		private const int DWMWA_BORDER_COLOR = 34;
		private const int DWMWA_COLOR_DEFAULT = unchecked((int)0xFFFFFFFF);

		/// <summary>Gives the thin edge Windows draws around a window this color, or its usual one for null. Windows 11; Windows 10
		/// refuses it and nothing changes.</summary>
		internal static void SetEdgeColor(IntPtr hWnd, Windows.UI.Color? color)
		{
			int value = color is { } c ? c.R | (c.G << 8) | (c.B << 16) : DWMWA_COLOR_DEFAULT; // a COLORREF: blue highest, no alpha
			DwmSetWindowAttribute(hWnd, DWMWA_BORDER_COLOR, ref value, sizeof(int));
		}

		/// <summary>
		/// Makes <paramref name="ownerHwnd"/> the owner of <paramref name="hWnd"/>: the owned window always stacks above
		/// its owner, minimizes and restores with it, and gets no taskbar button of its own. GWLP_HWNDPARENT sets the
		/// OWNER for a top-level window, despite its name.
		/// </summary>
		internal static void SetOwner(IntPtr hWnd, IntPtr ownerHwnd) => SetWindowLongPtr(hWnd, GWLP_HWNDPARENT, ownerHwnd);
	}
}
