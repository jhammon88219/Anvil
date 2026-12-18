// ===== LOOP KEYS =====
//
// Space plays or stops the loop, Left / Right step one frame: the transport buttons of the console that is showing
// (RadarLoopKeysViewModel picks radar's or the ForeCast model's). The buttons' tooltips name the keys.
//
// Wired like the product and tilt keys (MainWindow.PaneKeys.cs): the root's BUBBLING KeyDown, so a control that uses
// the key itself has already taken it, plain keys only, and none while a text box, combo box, slider or list has the
// focus. Space also leaves a focused button, check box or list item alone: there Space presses that control.
// Holding Left or Right keeps stepping; holding Space does nothing more.
// Important: not on the open Radar menu, a separate window: there Space and the arrows belong to its own pickers.
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
		private void InitLoopKeys()
		{
			RootGrid.KeyDown += OnKeyDownForLoopKeys;
		}

		private void OnKeyDownForLoopKeys(object sender, KeyRoutedEventArgs e)
		{
			if (e.Handled)
			{
				return;
			}
			var step = e.Key switch { VirtualKey.Left => -1, VirtualKey.Right => 1, _ => 0 };
			var isSpace = e.Key == VirtualKey.Space;
			if ((step == 0 && !isSpace) || IsModifierDown() || IsFocusUsingKey(e.OriginalSource, true))
			{
				return;
			}
			if (isSpace)
			{
				if (e.KeyStatus.WasKeyDown || IsInPressable(e.OriginalSource))
				{
					return;
				}
				e.Handled = ViewModel.LoopKeys.PlayStop();
				return;
			}
			e.Handled = ViewModel.LoopKeys.Step(step);
		}

		// The key was pressed on something Space presses: a button of any kind, a check box, a list item.
		private static bool IsInPressable(object source)
		{
			for (var node = source as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
			{
				if (node is ButtonBase or SelectorItem)
				{
					return true;
				}
			}
			return false;
		}
	}
}
