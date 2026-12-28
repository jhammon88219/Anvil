using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// The questions a handler of plain keys (the product, tilt and loop keys) asks before it takes one.
	/// </summary>
	internal static class KeyInput
	{
		/// <summary>Ctrl, Alt, Shift or the Windows key is held.</summary>
		public static bool IsModifierDown() =>
			IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu) || IsDown(VirtualKey.Shift)
			|| IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows);

		private static bool IsDown(VirtualKey key) =>
			InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

		/// <summary>The key was pressed in something that uses it itself: text and combo boxes take both, sliders and lists the arrows.</summary>
		public static bool IsFocusUsingKey(object source, bool isArrow)
		{
			for (var node = source as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
			{
				if (node is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ComboBox
					|| (isArrow && node is (RangeBase or Selector)))
				{
					return true;
				}
			}
			return false;
		}

		/// <summary>The key was pressed on something Space presses: a button of any kind, a check box, a list item.</summary>
		public static bool IsInPressable(object source)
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
