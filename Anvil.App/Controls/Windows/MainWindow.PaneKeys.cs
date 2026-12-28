// ===== PRODUCT AND TILT KEYS =====
//
// 1 to 7 pick a product and Up / Down step the tilt on the picked pane (RadarPaneKeysViewModel.TargetPane): the one last clicked
// on the map, in the Products and Tilts section, or in the Radar menu, which lists the keys and names the pane.
//
// The rule is Composites/PaneKeyInput. It hangs on the root's BUBBLING KeyDown (and the open Radar menu's own, a separate window whose
// keys never reach the root), like Esc in MainWindow.FullScreen.cs. A click on the map takes the keyboard focus, so the arrows act on
// the radar and not on the slider used last.
using Anvil.Controls.Composites;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using NativeMaps.WinUI;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
		private void InitPaneKeys() => RootGrid.KeyDown += OnKeyDownForPaneKeys;

		private void OnKeyDownForPaneKeys(object sender, KeyRoutedEventArgs e) => PaneKeyInput.Handle(e, ViewModel.PaneKeys);

		// A click on the map: that pane is the picked one, and the map takes the keyboard.
		private void OnMapClickedForPaneKeys(object? sender, MapPointerEventArgs e)
		{
			ViewModel.PaneKeys.Target(e.Pane);
			MapSurface.Focus(FocusState.Programmatic);
		}

		private void OnRadarMenuActed(object? sender, System.EventArgs e) => RadarMenuFlyout.Hide();
	}
}
