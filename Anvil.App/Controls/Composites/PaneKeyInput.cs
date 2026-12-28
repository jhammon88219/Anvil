using Anvil.Controls.Primitives;
using Anvil.ViewModels;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// THE PRODUCT AND TILT KEYS: 1 to 7 pick a product and Up / Down step the tilt on the picked pane (RadarPaneKeysViewModel). One rule
	/// for the main window (MainWindow.PaneKeys.cs) and the Products and Tilts section (<see cref="ProductsAndTilts"/>), which can float.
	/// </summary>
	/// <remarks>
	/// For a BUBBLING KeyDown: a slider, a list, a menu or a scrolling pane that uses the key itself has already taken it. Text boxes need
	/// the check here, as a typed digit still bubbles. Plain keys only: Alt+Up / Down moves a layer.
	/// </remarks>
	internal static class PaneKeyInput
	{
		public static void Handle(KeyRoutedEventArgs e, RadarPaneKeysViewModel keys)
		{
			if (e.Handled)
			{
				return;
			}
			var product = ProductNumber(e.Key);
			var step = e.Key switch { VirtualKey.Up => 1, VirtualKey.Down => -1, _ => 0 };
			if ((product == 0 && step == 0) || KeyInput.IsModifierDown() || KeyInput.IsFocusUsingKey(e.OriginalSource, step != 0))
			{
				return;
			}
			// Holding the key down does nothing more: every tilt step re-cuts the loop.
			if (e.KeyStatus.WasKeyDown)
			{
				return;
			}
			e.Handled = product > 0 ? keys.PickProduct(product) : keys.StepTilt(step);
		}

		// The number row or the number pad, 1 to 7; 0 for any other key.
		private static int ProductNumber(VirtualKey key) => key switch
		{
			>= VirtualKey.Number1 and <= VirtualKey.Number7 => key - VirtualKey.Number0,
			>= VirtualKey.NumberPad1 and <= VirtualKey.NumberPad7 => key - VirtualKey.NumberPad0,
			_ => 0,
		};
	}
}
