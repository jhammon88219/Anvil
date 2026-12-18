using System.ComponentModel;
using Anvil.Models;
using Anvil.Services;
using Windows.UI.ViewManagement;

namespace Anvil.Controls.Windows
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
			ViewModel.Theme.TransparencyEffectsOn = _uiSettings.AdvancedEffectsEnabled;
			_uiSettings.ColorValuesChanged += OnWindowsColorValuesChanged;
			_uiSettings.AdvancedEffectsEnabledChanged += OnAdvancedEffectsEnabledChanged;
			ViewModel.Theme.PropertyChanged += OnThemeServiceChanged;
			Closed += (_, _) =>
			{
				_uiSettings.ColorValuesChanged -= OnWindowsColorValuesChanged;
				_uiSettings.AdvancedEffectsEnabledChanged -= OnAdvancedEffectsEnabledChanged;
				ViewModel.Theme.PropertyChanged -= OnThemeServiceChanged;
			};
		}

		// A new backdrop pick, Water tint or Windows transparency setting:WaterBackdropHost follows the pick by itself (its binding in MainWindow.xaml);
		// the map's water turns see-through with a backdrop, at the tint, and solid without one (MapBasemap.Theme). Nothing
		// else is needed: NativeMaps draws into a compositor surface, which a backdrop shows through at any time (its
		// MapSurface says why).
		private void OnThemeServiceChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is not (nameof(IThemeService.ShowsBackdrop) or nameof(IThemeService.WaterTint))) { return; }
			// With no backdrop showing the water is solid whatever the tint, so a tint change has nothing to redraw.
			if (e.PropertyName == nameof(IThemeService.WaterTint) && !ViewModel.Theme.ShowsBackdrop) { return; }
			RefreshNativeStyle();
		}

		// Windows' "Transparency effects" (Settings, Personalization, Colors): off, the map's water turns solid
		// (ShowsBackdrop), and the Backdrop for Water row's hint says so (IThemeService.BackdropHint).
		private void OnAdvancedEffectsEnabledChanged(UISettings sender, object args) =>
			DispatcherQueue.TryEnqueue(() =>
			{
				if (_isClosed) { return; }
				ViewModel.Theme.TransparencyEffectsOn = _uiSettings.AdvancedEffectsEnabled;
			});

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
