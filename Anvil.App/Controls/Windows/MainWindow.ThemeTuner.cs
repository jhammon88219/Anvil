using System;
using System.Linq;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Anvil.Windowing;

namespace Anvil.Controls.Windows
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

		// True while the tuner's Pick is on (always false in Release). UpdateCaptionBand and UpdateNotchInputRegions then
		// write full screen's layout (no caption band, the whole window passthrough), so the empty menu bar reaches the
		// pick layer instead of dragging the window. Cost while picking: the window can't be dragged or resized from the top.
		private bool _isThemeTunerPicking = false;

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
			_themeTuner.PickLayer = ThemeTunerPickLayer;
			_themeTuner.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(Diagnostics.ThemeTuner.IsPicking)) OnThemeTunerPickingChanged(_themeTuner.IsPicking);
			};

			_windows.Register(
				id: ThemeTunerWindowId,
				isOpen: () => ViewModel.IsThemeTunerOpen,
				close: () => ViewModel.IsThemeTunerOpen = false,
				buildContent: () => new Controls.Windows.ThemeTunerWindow { Tuner = _themeTuner },
				title: "Theme Tuner", anchor: WindowAnchor.RightTool,
				customChrome: true);

			// Saved edits come back at launch, and reach what loads later: a panel window opening or a section
			// building its view brings new per-control dictionaries, so those scan again (only when there is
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
			// A mode's sections build together: one scan for them all.
			var isScanQueued = false;
			DockHost.ContentShown += (_, _) =>
			{
				if (isScanQueued) return;
				isScanQueued = DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
				{
					isScanQueued = false;
					RescanThemeTunerIfNeeded();
				});
			};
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

#if DEBUG
		private void OnThemeTunerPickingChanged(bool picking)
		{
			_isThemeTunerPicking = picking;
			ThemeTunerPickLayer.Visibility = picking ? Visibility.Visible : Visibility.Collapsed;
			ThemeTunerPickOutline.Visibility = Visibility.Collapsed;
			// Swap the non-client layout now rather than at the next layout pass. Going back, both compare against what
			// picking wrote, so the caption band and the passthrough holes are written again.
			UpdateCaptionBand();
			UpdateNotchInputRegions();
		}
#endif

		// ----- The pick layer (XAML names these, so they exist in Release too, where the layer is never shown) -----

		private void OnThemeTunerPickLayerPressed(object sender, PointerRoutedEventArgs e)
		{
#if DEBUG
			if (_themeTuner is { } tuner && Content is UIElement root)
			{
				tuner.PickAt(e.GetCurrentPoint(root).Position, root);
				e.Handled = true;
			}
#endif
		}

		private void OnThemeTunerPickLayerMoved(object sender, PointerRoutedEventArgs e)
		{
#if DEBUG
			if (_themeTuner is not { } tuner || Content is not UIElement root) return;
			var point = e.GetCurrentPoint(root).Position;
			// The outline is placed in code because its rect is computed from whatever lies under the pointer; the
			// element itself is declared in MainWindow.xaml.
			if (tuner.HoverBounds(point, root) is not { } bounds)
			{
				ThemeTunerPickOutline.Visibility = Visibility.Collapsed;
				return;
			}
			Canvas.SetLeft(ThemeTunerPickOutline, bounds.X);
			Canvas.SetTop(ThemeTunerPickOutline, bounds.Y);
			ThemeTunerPickOutline.Width = Math.Max(bounds.Width, 2);
			ThemeTunerPickOutline.Height = Math.Max(bounds.Height, 2);
			ThemeTunerPickOutline.Visibility = Visibility.Visible;
#endif
		}

		private void OnThemeTunerPickLayerExited(object sender, PointerRoutedEventArgs e)
		{
			ThemeTunerPickOutline.Visibility = Visibility.Collapsed;
		}

		// Dev menu, Theme Tuner: closes it if open, else opens it.
		private void OnDevThemeTunerClick(object sender, RoutedEventArgs e)
		{
			ViewModel.IsThemeTunerOpen = !ViewModel.IsThemeTunerOpen;
		}
	}
}
