using System.Diagnostics;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>
	/// DOCK TRACE (bolt-on, 2026-12-21): step-by-step lines for the crash inside Window.Close when docking. The library
	/// only raises the lines; the app decides where they go. To unhook: delete this file, every DockTrace line the build
	/// then names, and the app's sink.
	/// </summary>
	public static class DockTrace
	{
		/// <summary>Where the lines go. Null = off. Must write at once: the app can end on the next statement.</summary>
		public static Action<string>? Sink { get; set; }

		internal static void Write(string line) => Sink?.Invoke(line);

		/// <summary>What a used window still holds in the turn it closes: the keyboard, open popups (tooltips and menus too), the pointer,
		/// and whether Visual Studio's XAML tools are in the process. For telling the close that crashes from the ones that do not.</summary>
		internal static void WriteClosing(DockFloatingWindow window)
		{
			if (Sink is null) return;
			try
			{
				var root = window.Frame.XamlRoot;
				var focus = root is null ? "no root" : FocusManager.GetFocusedElement(root)?.GetType().Name ?? "nothing";
				var popups = root is null ? [] : VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Select(PopupName).ToList();
				NativeMethods.GetCursorPos(out var p);
				var at = window.Bounds;
				var isOver = p.X >= at.X && p.X < at.X + at.Width && p.Y >= at.Y && p.Y < at.Y + at.Height;
				using var process = Process.GetCurrentProcess();
				var tools = process.Modules.Cast<ProcessModule>().Select(m => m.ModuleName)
					.Where(n => n.Contains("DesignTools", StringComparison.OrdinalIgnoreCase) || n.Contains("Tap.", StringComparison.OrdinalIgnoreCase)
						|| n.Contains("XamlDiagnostics", StringComparison.OrdinalIgnoreCase));
				Write($"closing {window.Hwnd:X}: focus on {focus}, popups [{string.Join(", ", popups)}], pointer over it={isOver}, "
					+ $"button down={NativeMethods.IsPrimaryButtonDown()}, in front={NativeMethods.GetForegroundWindow():X}, "
					+ $"frame loaded={window.Frame.IsLoaded}, XAML tools [{string.Join(", ", tools)}]");
			}
			catch (Exception e)
			{
				Write($"closing {window.Hwnd:X}: could not be read, {e.Message}"); // never the reason a window fails to close
			}
		}

		private static string PopupName(Popup popup) => popup.Child?.GetType().Name ?? "empty";
	}
}
