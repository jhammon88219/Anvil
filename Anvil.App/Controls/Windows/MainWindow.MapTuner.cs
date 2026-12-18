using System;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using NativeMaps.WinUI;
using Anvil.Windowing;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Controls.Windows
{
	// MAP TUNER (Debug builds only; removable, see Diagnostics/MapTuner's header for the full list).
	// The menu bar's Dev menu opens it in its own window (RightTool anchor, like the Theme Tuner). The click handler is
	// compiled in Release too, because MainWindow.xaml names it, but the tuner is only constructed under DEBUG: in Release
	// the Dev menu is collapsed, the window is never registered, and _mapTuner doesn't exist.
	//
	// Hooks: MapBasemap.PaletteTuning (palette edits into the theme), ComposeNativeStyle (layer edits onto the composed
	// style), OnNativeCameraChanged (faded rows follow the zoom), and while picking, the view's MapClicked here with
	// MapOverlayStack.ClicksPaused so no overlay card opens.
	public sealed partial class MainWindow
	{
		private const string MapTunerWindowId = "mapTuner";

#if DEBUG
		private Diagnostics.MapTuner? _mapTuner;

		// The view whose clicks go to the tuner while picking (null when not picking).
		private NativeMapView? _mapTunerPickView;
#endif

		// Called from the constructor, after InitNativeMap and RegisterPanelWindows.
		private void InitMapTuner()
		{
#if DEBUG
			var tuner = new Diagnostics.MapTuner(() => NativeMapHost.View?.Zoom ?? 0, DispatcherQueue, _logger);
			_mapTuner = tuner;
			_basemap.PaletteTuning = tuner.TunePalette;
			tuner.StyleChanged += (_, _) => RefreshNativeStyle();
			tuner.Picked += (_, _) => _windows.BringToFront(MapTunerWindowId);
			tuner.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(Diagnostics.MapTuner.IsPicking)) OnMapTunerPickingChanged(tuner.IsPicking);
			};

			_windows.Register(
				id: MapTunerWindowId,
				isOpen: () => ViewModel.IsMapTunerOpen,
				close: () => ViewModel.IsMapTunerOpen = false,
				buildContent: () => new Controls.Windows.MapTunerWindow { Tuner = tuner },
				title: "Map Tuner", anchor: WindowAnchor.RightTool,
				customChrome: true);
#endif
		}

#if DEBUG
		private void OnMapTunerPickingChanged(bool picking)
		{
			_overlays.ClicksPaused = picking;
			if (_mapTunerPickView is { } old)
			{
				old.MapClicked -= OnMapTunerMapClicked;
				_mapTunerPickView = null;
			}
			if (picking && NativeMapHost.View is { } view)
			{
				view.MapClicked += OnMapTunerMapClicked;
				_mapTunerPickView = view;
			}
		}

		private async void OnMapTunerMapClicked(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view || _mapTuner is not { } tuner) return;
			try
			{
				var hits = await view.QueryFeaturesAsync(e.Position);
				tuner.PickAt(hits, e.Location.Longitude, e.Location.Latitude);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Map Tuner pick failed");
			}
		}
#endif

		// Dev menu, Map Tuner: closes it if open, else opens it.
		private void OnDevMapTunerClick(object sender, RoutedEventArgs e)
		{
			ViewModel.IsMapTunerOpen = !ViewModel.IsMapTunerOpen;
		}
	}
}
