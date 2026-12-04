using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Anvil
{
	// THEME (2026-12-04): the System theme's live follow of Windows, and the backdrop behind the map.
	// The palette half of a theme change is ApplyAppTheme in MainWindow.xaml.cs.
	public sealed partial class MainWindow
	{
		// Kept as a field: UISettings only raises ColorValuesChanged while the instance is alive.
		private readonly UISettings _uiSettings = new();

		// RootGrid's own ground brush (declared in MainWindow.xaml), put back when the backdrop is None.
		private Brush? _rootGround;

		// Reports Windows' app mode to the view model now (before the first render), and again whenever the user
		// changes it. With Theme on System the view model flips the drawn theme, and ApplyAppTheme follows.
		private void StartFollowingWindowsTheme()
		{
			ViewModel.SystemThemeBase = ReadWindowsThemeBase();
			_uiSettings.ColorValuesChanged += OnWindowsColorValuesChanged;
			Closed += (_, _) => _uiSettings.ColorValuesChanged -= OnWindowsColorValuesChanged;
		}

		// Raised on a background thread, and for accent changes too; the view model ignores a base that didn't change.
		private void OnWindowsColorValuesChanged(UISettings sender, object args) =>
			DispatcherQueue.TryEnqueue(() =>
			{
				if (_isClosed) { return; }
				ViewModel.SystemThemeBase = ReadWindowsThemeBase();
			});

		// Windows' app mode: its Background colour is black in dark mode and white in light mode.
		private ThemeBase ReadWindowsThemeBase()
		{
			var bg = _uiSettings.GetColorValue(UIColorType.Background);
			return bg.R + bg.G + bg.B < 384 ? ThemeBase.Dark : ThemeBase.Light;
		}

		// The backdrop behind the map: the window's SystemBackdrop, with RootGrid see-through so it is what lies under
		// the map. The map still covers all of it (see BackdropChoice). The backdrops and the see-through brush are
		// declared in RootGrid.Resources; Windows draws the backdrop light or dark from RootGrid's theme, which is the
		// DRAWN theme (ApplyAppTheme), so a System flip carries it along.
		private void ApplyBackdrop()
		{
			_rootGround ??= RootGrid.Background;
			var key = ViewModel.SelectedBackdrop.Kind switch
			{
				BackdropKind.Mica => "MicaBackdrop",
				BackdropKind.MicaAlt => "MicaAltBackdrop",
				BackdropKind.Acrylic => "AcrylicBackdrop",
				_ => null
			};
			SystemBackdrop = key is null ? null : (Microsoft.UI.Xaml.Media.SystemBackdrop)RootGrid.Resources[key];
			RootGrid.Background = key is null ? _rootGround : (Brush)RootGrid.Resources["RootBackdropBrush"];
		}
	}
}
