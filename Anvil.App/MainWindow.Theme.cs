using System.ComponentModel;
using System.Linq;
using Anvil.Controls.Backdrops;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using NativeMaps.Core.Styles.StyleLayers;
using Windows.System.Power;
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

		// The ONE backdrop behind the map, declared in RootGrid.Resources.
		private WaterBackdrop RootWaterBackdrop => (WaterBackdrop)RootGrid.Resources["WaterBackdrop"];

		// Reports Windows' app mode to the theme service now (before the first render), and again whenever the user
		// changes it. With Theme on System the service flips the drawn theme, and ApplyAppTheme follows. Also puts a
		// new backdrop pick behind the map.
		private void StartFollowingWindowsTheme()
		{
			ViewModel.Theme.SystemBase = ReadWindowsThemeBase();
			_uiSettings.ColorValuesChanged += OnWindowsColorValuesChanged;
			ViewModel.Theme.PropertyChanged += OnThemeServiceChanged;
			RootWaterBackdrop.Reported += OnBackdropReported;
			Activated += OnActivatedForBackdrop;
			Closed += (_, _) =>
			{
				_uiSettings.ColorValuesChanged -= OnWindowsColorValuesChanged;
				ViewModel.Theme.PropertyChanged -= OnThemeServiceChanged;
				RootWaterBackdrop.Reported -= OnBackdropReported;
				Activated -= OnActivatedForBackdrop;
			};
		}

		private void OnThemeServiceChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(IThemeService.SelectedBackdrop))
			{
				ApplyBackdrop();
				// The water turns see-through with a backdrop, solid without one (NativeStyleFor).
				if (NativeMapHost.View is { } view)
				{
					var style = ComposeNativeStyle();
					view.MapStyle = style;
					// DIAGNOSIS (2026-12-05): the map's half of a switch, to rule it in or out. Remove once switching is fixed.
					_logger.LogInformation("Backdrop: {Backdrop} picked; the map's ocean alpha is {Alpha}",
						ViewModel.Theme.SelectedBackdrop.Id, style.Layers.OfType<BackgroundStyleLayer>().FirstOrDefault()?.Color.A);
				}
			}
		}

		// DIAGNOSIS (2026-12-05, backdrop switching): each WaterBackdrop report goes to the app log with what else might make
		// Windows draw a plain colour instead: the main window not in front, Transparency effects off, Energy saver on.
		// Remove once switching is fixed.
		private void OnBackdropReported(string report) =>
			_logger.LogInformation(
				"Backdrop: {Report} (main window in front {InFront}, transparency effects {Effects}, energy saver {Saver})",
				report, IsMainWindowInFront(), _uiSettings.AdvancedEffectsEnabled, PowerManager.EnergySaverStatus);

		// DIAGNOSIS (2026-12-05): how Windows draws the backdrop each time the main window gains or loses focus, so the
		// log shows whether coming back to the map changes it. Remove once switching is fixed.
		private void OnActivatedForBackdrop(object sender, WindowActivatedEventArgs args)
		{
			if (ViewModel.Theme.SelectedBackdrop.Kind == BackdropKind.None) { return; }
			_logger.LogInformation("Backdrop: main window {Activation}; Windows draws {Material} {State}",
				args.WindowActivationState, RootWaterBackdrop.Material, RootWaterBackdrop.State);
		}

		private bool IsMainWindowInFront() =>
			NativeWindowInterop.GetForegroundWindow() == WinRT.Interop.WindowNative.GetWindowHandle(this);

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
			var backdrop = RootWaterBackdrop;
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
