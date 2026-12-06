using System.ComponentModel;
using Anvil.Models;
using Anvil.Services;
using Windows.UI.ViewManagement;

namespace Anvil
{
	// THEME (2026-12-04): the System theme's live follow of Windows, and the map's half of a backdrop pick.
	// The palette half of a theme change is ApplyAppTheme in MainWindow.xaml.cs. The backdrop itself is
	// Controls/Backdrops/WaterBackdropHost under the map, bound to the pick in MainWindow.xaml; the window has no
	// SystemBackdrop of its own (the host's header says why).
	public sealed partial class MainWindow
	{
		// Kept as a field: UISettings only raises ColorValuesChanged while the instance is alive.
		private readonly UISettings _uiSettings = new();

		// Reports Windows' app mode to the theme service now (before the first render), and again whenever the user
		// changes it. With Theme on System the service flips the drawn theme, and ApplyAppTheme follows. Also turns the
		// map's water see-through or solid for a new backdrop pick.
		private void StartFollowingWindowsTheme()
		{
			ViewModel.Theme.SystemBase = ReadWindowsThemeBase();
			_uiSettings.ColorValuesChanged += OnWindowsColorValuesChanged;
			ViewModel.Theme.PropertyChanged += OnThemeServiceChanged;
			Closed += (_, _) =>
			{
				_uiSettings.ColorValuesChanged -= OnWindowsColorValuesChanged;
				ViewModel.Theme.PropertyChanged -= OnThemeServiceChanged;
			};
		}

		// A new backdrop pick: WaterBackdropHost follows it by itself (its binding in MainWindow.xaml); the map's water
		// turns see-through with a backdrop and solid without one (NativeStyleFor).
		private void OnThemeServiceChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName != nameof(IThemeService.SelectedBackdrop) || NativeMapHost.View is not { } view) { return; }
			view.MapStyle = ComposeNativeStyle();
			// Important: the map gets a NEW swap chain AFTER the new backdrop is shown, the order start-up has. A backdrop
			// shown under a swap chain already on screen drew solid black (2026-12-06: with the map off, every switch
			// worked; putting the same swap chain back on its panel did not help, a new one did). Two frames later, so the
			// new element is already on screen when the map's swap chain is replaced.
			var framesLeft = 2;
			void OnFrame(object? s, object e)
			{
				if (--framesLeft > 0) { return; }
				Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnFrame;
				if (!_isClosed) { view.RebuildSwapChain(); }
			}
			Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnFrame;
		}

		// Raised on a background thread, and for accent changes too; the service ignores a base that didn't change.
		private void OnWindowsColorValuesChanged(UISettings sender, object args) =>
			DispatcherQueue.TryEnqueue(() =>
			{
				if (_isClosed) { return; }
				ViewModel.Theme.SystemBase = ReadWindowsThemeBase();
			});

		// Windows' app mode: its Background colour is black in dark mode and white in light mode.
		private ThemeBase ReadWindowsThemeBase()
		{
			var bg = _uiSettings.GetColorValue(UIColorType.Background);
			return bg.R + bg.G + bg.B < 384 ? ThemeBase.Dark : ThemeBase.Light;
		}
	}
}
