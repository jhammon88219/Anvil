using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Anvil.Windowing;

namespace Anvil
{
	// THEME TUNER (Debug builds only; removable, see Diagnostics/ThemeTuner's header for the full list).
	// The menu bar's Dev menu opens it in its own window (RightTool anchor). Everything here is compiled in Release too,
	// because MainWindow.xaml names the click handler, but the engine is only ever constructed under DEBUG: in Release
	// the Dev menu is collapsed, the window is never registered, and _themeTuner stays null.
	public sealed partial class MainWindow
	{
		private const string ThemeTunerWindowId = "themeTuner";

#if DEBUG
		private Diagnostics.ThemeTuner? _themeTuner;
#endif

		// Called from the constructor, after RegisterPanelWindows.
		private void InitThemeTuner()
		{
#if DEBUG
			_themeTuner = new Diagnostics.ThemeTuner(
				mainRoot: () => Content as FrameworkElement,
				panelRoots: () => _windows.OpenWindows.Select(w => w.Content).OfType<FrameworkElement>().ToList(),
				themeName: () => ViewModel.SelectedTheme.DisplayName,
				dispatcher: DispatcherQueue,
				logger: _logger);
			_themeTuner.Picked += (_, _) => _windows.BringToFront(ThemeTunerWindowId);

			_windows.Register(
				id: ThemeTunerWindowId,
				isOpen: () => ViewModel.IsThemeTunerOpen,
				close: () => ViewModel.IsThemeTunerOpen = false,
				buildContent: () => new Controls.Windows.ThemeTunerWindow { Tuner = _themeTuner },
				title: "Theme Tuner", anchor: WindowAnchor.RightTool,
				customChrome: true);

			// Saved edits come back at launch, and reach what loads later: a panel window opening or a temporal pane
			// building its body brings new per-control dictionaries, so those scan again (only when there is
			// something to apply, or the tuner is open to show the new counts).
			if (Content is FrameworkElement root)
			{
				void OnRootLoaded(object s, RoutedEventArgs e)
				{
					root.Loaded -= OnRootLoaded;
					RescanThemeTunerIfNeeded();
				}
				root.Loaded += OnRootLoaded;
			}
			_windows.WindowShown += (_, id) => { if (id != ThemeTunerWindowId) RescanThemeTunerIfNeeded(); };
			TemporalPanePastCast.Shown += (_, _) => RescanThemeTunerIfNeeded();
			TemporalPaneNowCast.Shown += (_, _) => RescanThemeTunerIfNeeded();
			TemporalPaneForeCast.Shown += (_, _) => RescanThemeTunerIfNeeded();
#endif
		}

		// A theme change swaps which dictionary every brush comes from: the other theme's saved edits go on, and an
		// open tuner re-lists. Queued so the new ActualTheme has settled first. Called from ApplyAppTheme.
		private void OnThemeTunerThemeChanged()
		{
#if DEBUG
			DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, RescanThemeTunerIfNeeded);
#endif
		}

#if DEBUG
		private void RescanThemeTunerIfNeeded()
		{
			if (_themeTuner is { } tuner && (tuner.HasSavedEdits || ViewModel.IsThemeTunerOpen)) tuner.Rescan();
		}
#endif

		// Dev menu, Theme Tuner: closes it if open, else opens it.
		private void OnDevThemeTunerClick(object sender, RoutedEventArgs e)
		{
			ViewModel.IsThemeTunerOpen = !ViewModel.IsThemeTunerOpen;
		}
	}
}
