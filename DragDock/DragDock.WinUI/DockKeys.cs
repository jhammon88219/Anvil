using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;

namespace DragDock.WinUI
{
	/// <summary>
	/// The keyboard for sections, docked and floating, with Visual Studio's own keys. <see cref="DockFloatingWindows"/> has one, and has it
	/// listen to the main window and to every floating one.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE KEYS: Alt+F6 / Shift+Alt+F6 go to the next / previous section. Ctrl+PgDn / Ctrl+PgUp (or with Alt too) go to the next / previous
	/// tab. Alt+Minus opens the menu of the title. Shift+Esc hides the section. Esc goes back to the app's background.
	/// All but the first act on the section in use (<see cref="DockLayout.InUse"/>).
	/// </para>
	/// <para>
	/// HOW THEY ARE HEARD: the ones with Ctrl, Alt or Shift before any control has them, as in Visual Studio, and only if there is something
	/// to do. Esc alone comes last, so a text box, a list or a drag in the app that uses it keeps it. An open menu or dialog has its
	/// own keys: nothing is heard here meanwhile. Nothing is heard with a mouse button down either: that Esc ends a drag.
	/// </para>
	/// </remarks>
	internal sealed class DockKeys
	{
		private readonly DockLayout _layout;
		private readonly DockHost _host;
		private readonly DockFloatingWindows _windows;

		public DockKeys(DockLayout layout, DockHost host, DockFloatingWindows windows)
		{
			_layout = layout;
			_host = host;
			_windows = windows;
		}

		/// <summary>Hears the keys pressed in a window, from its whole content.</summary>
		public void Hear(UIElement content)
		{
			content.PreviewKeyDown += OnPreviewKeyDown;
			content.KeyDown += OnKeyDown;
		}

		private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Handled || NativeMethods.IsPrimaryButtonDown()) return;
			bool ctrl = IsDown(VirtualKey.Control), alt = IsDown(VirtualKey.Menu), shift = IsDown(VirtualKey.Shift);
			// Held down, the keys that go somewhere keep going. The others would act again on something else.
			var isFirst = !e.KeyStatus.WasKeyDown;
			e.Handled = e.Key switch
			{
				VirtualKey.F6 when alt && !ctrl => GoTo(_layout.Next(shift, _host.AreSectionsShown)),
				VirtualKey.PageDown when ctrl && !shift => GoTo(_layout.NextTab()),
				VirtualKey.PageUp when ctrl && !shift => GoTo(_layout.NextTab(back: true)),
				VirtualKey.Escape when shift && !ctrl && !alt => isFirst && Hide(),
				MinusKey or VirtualKey.Subtract when alt && !ctrl && !shift => isFirst && ShowMenu(),
				_ => false,
			};
		}

		private void OnKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Handled || e.Key != VirtualKey.Escape || NativeMethods.IsPrimaryButtonDown()) return;
			if (IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu) || IsDown(VirtualKey.Shift)) return;
			// Not from the app's own controls outside the sections, such as a menu bar: there it is the app's.
			if (IsOutside(e.OriginalSource as DependencyObject, sender)) return;
			e.Handled = _windows.GoToBackground();
		}

		// In neither the sections, nor the background, nor a floating window; the window's content itself is where keys go with no focus.
		private bool IsOutside(DependencyObject? source, object content)
		{
			for (var d = source; d is not null && !ReferenceEquals(d, content); d = VisualTreeHelper.GetParent(d))
			{
				if (ReferenceEquals(d, _host) || ReferenceEquals(d, _host.BackgroundElement)) return false;
			}
			return content is not DockFloatingFrame && !ReferenceEquals(source, content);
		}

		private bool GoTo(DockItem? item)
		{
			if (item is null) return false;
			_windows.GoTo(item);
			return true;
		}

		// Away from it first: focus left in a view that goes jumps to whatever comes next.
		private bool Hide()
		{
			if (_layout.InUse is not { } item) return false;
			_windows.GoToBackground();
			item.Hide();
			return true;
		}

		private bool ShowMenu()
		{
			if (_layout.InUse is not { } item) return false;
			_windows.ShowMenuOf(item);
			return true;
		}

		// The minus of the number row; the system has no name for it.
		private const VirtualKey MinusKey = (VirtualKey)0xBD;

		private static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
	}
}
