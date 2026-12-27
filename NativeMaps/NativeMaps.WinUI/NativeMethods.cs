using System.Runtime.InteropServices;

namespace NativeMaps.WinUI
{
	/// <summary>The one Win32 call the map's drags need: where the mouse really is (<see cref="MapView"/>, DragPosition).</summary>
	internal static class NativeMethods
	{
		[StructLayout(LayoutKind.Sequential)]
		internal struct POINT
		{
			public int X;
			public int Y;
		}

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		internal static extern bool GetCursorPos(out POINT point);
	}
}
