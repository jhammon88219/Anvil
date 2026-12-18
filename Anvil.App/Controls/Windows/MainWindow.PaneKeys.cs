// ===== PRODUCT AND TILT KEYS =====
//
// 1 to 7 pick a product and Up / Down step the tilt on the pane last clicked (RadarPaneKeysViewModel.TargetPane): the map in
// that pane, its header, or its line in the Radar menu. The Radar menu lists the keys and names the pane.
//
// The root's BUBBLING KeyDown (and the open Radar menu's own, a separate window whose keys never reach the root), like Esc in MainWindow.FullScreen.cs: a slider, a list, a menu or a scrolling pane that uses
// the key itself has already taken it. Text boxes need the extra check below, as a typed digit still bubbles. A click on
// the map takes the keyboard focus, so the arrows act on the radar and not on the slider used last.
// Important: plain keys only. Ctrl+1 to 3 are View's pane items and Alt+Up / Down moves a layer.
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NativeMaps.WinUI;
using Windows.System;
using Windows.UI.Core;

namespace Anvil.Controls.Windows
{
	public sealed partial class MainWindow
	{
		private void InitPaneKeys()
		{
			RootGrid.KeyDown += OnKeyDownForPaneKeys;
			// handledEventsToo: the header's own pickers take the press, and opening one must pick its pane too.
			var pressed = new PointerEventHandler(OnPaneHeaderPressed);
			foreach (var header in new[] { PaneHeaderPane0, PaneHeaderPane1, PaneHeaderPane2, PaneHeaderPane3 })
			{
				header.AddHandler(UIElement.PointerPressedEvent, pressed, true);
			}
		}

		private void OnKeyDownForPaneKeys(object sender, KeyRoutedEventArgs e)
		{
			if (e.Handled)
			{
				return;
			}
			var product = ProductNumber(e.Key);
			var step = e.Key switch { VirtualKey.Up => 1, VirtualKey.Down => -1, _ => 0 };
			if ((product == 0 && step == 0) || IsModifierDown() || IsFocusUsingKey(e.OriginalSource, step != 0))
			{
				return;
			}
			// Holding the key down does nothing more: every tilt step re-cuts the loop.
			if (e.KeyStatus.WasKeyDown)
			{
				return;
			}
			e.Handled = product > 0 ? ViewModel.PaneKeys.PickProduct(product) : ViewModel.PaneKeys.StepTilt(step);
		}

		// The number row or the number pad, 1 to 7; 0 for any other key.
		private static int ProductNumber(VirtualKey key) => key switch
		{
			>= VirtualKey.Number1 and <= VirtualKey.Number7 => key - VirtualKey.Number0,
			>= VirtualKey.NumberPad1 and <= VirtualKey.NumberPad7 => key - VirtualKey.NumberPad0,
			_ => 0,
		};

		private static bool IsModifierDown() =>
			IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu) || IsDown(VirtualKey.Shift)
			|| IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows);

		private static bool IsDown(VirtualKey key) =>
			InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

		// The key was pressed in something that uses it itself: text and combo boxes take both, sliders and lists the arrows.
		private static bool IsFocusUsingKey(object source, bool isArrow)
		{
			for (var node = source as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
			{
				if (node is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ComboBox
					|| (isArrow && node is (Microsoft.UI.Xaml.Controls.Primitives.RangeBase or Microsoft.UI.Xaml.Controls.Primitives.Selector)))
				{
					return true;
				}
			}
			return false;
		}

		// A click on the map: that pane is the keys' pane, and the map takes the keyboard.
		private void OnMapClickedForPaneKeys(object? sender, MapPointerEventArgs e)
		{
			ViewModel.PaneKeys.Target(e.Pane);
			MapSurface.Focus(FocusState.Programmatic);
		}

		private void OnPaneHeaderPressed(object sender, PointerRoutedEventArgs e)
		{
			if (sender is Controls.Composites.PaneHeader header)
			{
				ViewModel.PaneKeys.Target(header.Pane.Index);
			}
		}

		private void OnRadarMenuActed(object? sender, System.EventArgs e) => RadarMenuFlyout.Hide();
	}
}
