using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace DragDock.WinUI
{
	/// <summary>One of <see cref="DockFloatingWindows"/>' windows, and what it is for now.</summary>
	internal sealed class DockFloatingWindow(Window window, DockFloatingFrame frame)
	{
		public Window Window { get; } = window;

		public DockFloatingFrame Frame { get; } = frame;

		public AppWindow AppWindow { get; } = window.AppWindow;

		public IntPtr Hwnd { get; } = WinRT.Interop.WindowNative.GetWindowHandle(window);

		/// <summary>Whose items it is showing. Null = made ahead and waiting, or used and about to close.</summary>
		public DockFloat? Holds { get; set; }
	}
}
