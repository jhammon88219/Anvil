using Microsoft.UI.Xaml;
using Anvil.Windowing;

namespace Anvil.Controls.Windows
{
	// DEV TOOLS (Debug builds only): the site sweep, load-time seeding and the other dev tools, in their own window
	// (Controls/Windows/DevToolsWindow) opened from the menu bar's Dev menu. They were Settings' Dev page until
	// 2026-12-14 (the user's call: the Dev menu is the only way to the dev tools).
	// Compiled in Release too, because MainWindow.xaml names the click handler; the window is only registered under
	// DEBUG, so in Release the Dev menu is collapsed and the flag has no window.
	public sealed partial class MainWindow
	{
		private const string DevToolsWindowId = "devTools";

		// Called from the constructor, after RegisterPanelWindows.
		private void InitDevTools()
		{
#if DEBUG
			_windows.Register(
				id: DevToolsWindowId,
				isOpen: () => ViewModel.IsDevToolsOpen,
				close: () => ViewModel.IsDevToolsOpen = false,
				buildContent: () =>
				{
					var tools = new Controls.Windows.DevToolsWindow { ViewModel = ViewModel, SweepVm = SweepVm, SeedVm = SeedVm };
					// Wired per instance (the content is rebuilt each time the window opens), so a finished sweep still
					// pops its results dialog.
					tools.SweepReportRequested += OnSweepReportRequested;
					return tools;
				},
				title: "Dev Tools", anchor: WindowAnchor.Center,
				customChrome: true);
#endif
		}

		// Dev menu, Dev Tools: closes it if open, else opens it.
		private void OnDevToolsClick(object sender, RoutedEventArgs e)
		{
			ViewModel.IsDevToolsOpen = !ViewModel.IsDevToolsOpen;
		}
	}
}
