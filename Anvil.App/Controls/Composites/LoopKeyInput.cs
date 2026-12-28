using Anvil.Controls.Primitives;
using Anvil.ViewModels;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// THE LOOP KEYS: Space plays or stops, Left / Right step one frame, like the buttons of the console that is showing
	/// (RadarLoopKeysViewModel picks radar's or the ForeCast model's). The buttons' tooltips name the keys. One rule for the main
	/// window (MainWindow.LoopKeys.cs) and a floating Radar Console (<see cref="RadarConsole"/>).
	/// </summary>
	/// <remarks>
	/// For a BUBBLING KeyDown, so a control that uses the key itself has already taken it. Plain keys only, and none while a text box,
	/// combo box, slider or list has the focus. Space also leaves a focused button, check box or list item alone: there Space presses
	/// that control. Holding Left or Right keeps stepping; holding Space does nothing more.
	/// </remarks>
	internal static class LoopKeyInput
	{
		public static void Handle(KeyRoutedEventArgs e, RadarLoopKeysViewModel keys)
		{
			if (e.Handled)
			{
				return;
			}
			var step = e.Key switch { VirtualKey.Left => -1, VirtualKey.Right => 1, _ => 0 };
			var isSpace = e.Key == VirtualKey.Space;
			if ((step == 0 && !isSpace) || KeyInput.IsModifierDown() || KeyInput.IsFocusUsingKey(e.OriginalSource, true))
			{
				return;
			}
			if (isSpace)
			{
				if (e.KeyStatus.WasKeyDown || KeyInput.IsInPressable(e.OriginalSource))
				{
					return;
				}
				e.Handled = keys.PlayStop();
				return;
			}
			e.Handled = keys.Step(step);
		}
	}
}
