using System.Runtime.InteropServices;

namespace DragDock.WinUI
{
	/// <summary>
	/// The Win32 calls the floating windows need that WinUI's AppWindow does not offer: ownership, and where a window's
	/// client area sits on the screen.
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

		/// <summary>
		/// Makes <paramref name="ownerHwnd"/> the owner of <paramref name="hWnd"/>: the owned window always stacks above
		/// its owner, minimizes and restores with it, and gets no taskbar button of its own. GWLP_HWNDPARENT sets the
		/// OWNER for a top-level window, despite its name.
		/// </summary>
		internal static void SetOwner(IntPtr hWnd, IntPtr ownerHwnd) => SetWindowLongPtr(hWnd, GWLP_HWNDPARENT, ownerHwnd);
	}
}
