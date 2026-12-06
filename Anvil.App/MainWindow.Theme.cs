using System.ComponentModel;
using Anvil.Controls.Backdrops;
using Anvil.Models;
using Anvil.Services;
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

		// Reports Windows' app mode to the theme service now (before the first render), and again whenever the user
		// changes it. With Theme on System the service flips the drawn theme, and ApplyAppTheme follows. Also puts a
		// new backdrop pick behind the map.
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

		private void OnThemeServiceChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(IThemeService.SelectedBackdrop))
			{
				ApplyBackdrop();
				// The water turns see-through with a backdrop, solid without one (NativeStyleFor).
				if (NativeMapHost.View is { } view) { view.MapStyle = ComposeNativeStyle(); }
			}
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

		// The backdrop behind the map: the window's SystemBackdrop, with RootGrid see-through so it is what lies under
		// the map. It shows through the map's see-through water (NativeStyleFor). The ONE WaterBackdrop and the see-through
		// brush are declared in RootGrid.Resources; it draws light or dark from RootGrid's theme, which is the DRAWN theme
		// (ApplyAppTheme), so a System flip carries it along.
		// Important: the WaterBackdrop is attached ONCE, here at start-up, and stays for the window's life, even with None:
		// a new pick changes its Material in place, and None just covers it with RootGrid's solid ground. Never swap or
		// clear SystemBackdrop at runtime (that left the window solid until a restart; see WaterBackdrop).
		private void ApplyBackdrop()
		{
			_rootGround ??= RootGrid.Background;
			var backdrop = (WaterBackdrop)RootGrid.Resources["WaterBackdrop"];
			WaterBackdropMaterial? material = ViewModel.Theme.SelectedBackdrop.Kind switch
			{
				BackdropKind.Mica => WaterBackdropMaterial.Mica,
				BackdropKind.MicaAlt => WaterBackdropMaterial.MicaAlt,
				BackdropKind.Acrylic => WaterBackdropMaterial.Acrylic,
				_ => null
			};
			if (material is { } m) { backdrop.Material = m; }
			if (!ReferenceEquals(SystemBackdrop, backdrop)) { SystemBackdrop = backdrop; }
			RootGrid.Background = material is null ? _rootGround : (Brush)RootGrid.Resources["RootBackdropBrush"];
		}
	}
}
