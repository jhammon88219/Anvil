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
	/// Ctrl+Alt+1 to 9 are the app's, for its named layouts (<see cref="DockFloatingWindows.LayoutKeyPressed"/>).
	/// The others but the first act on the section in use (<see cref="DockLayout.InUse"/>).
	/// </para>
	/// <para>
	/// THE LIST (<see cref="DockList"/>): Ctrl+Tab, or Alt+F7, opens it and picks the one used before this one. With Ctrl (or Alt) still
	/// down the same key goes on down it, with Shift up, and the arrow keys go both ways. Letting go goes to the picked one, so one quick
	/// press swaps between two. A click goes to the one clicked. The list never has the focus: the keys go on coming from wherever it is.
	/// Another window coming to the front closes the list and nothing changes. Esc works through that: with Ctrl or Alt down
	/// it is Windows' own key (the Start menu, the next window) and no app hears it.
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
			content.PreviewKeyUp += OnPreviewKeyUp;
		}

		/// <summary>The window has closed. Its content can stay in memory, and must not keep the main window's sections there.</summary>
		public void StopHearing(UIElement content)
		{
			content.PreviewKeyDown -= OnPreviewKeyDown;
			content.KeyDown -= OnKeyDown;
			content.PreviewKeyUp -= OnPreviewKeyUp;
		}

		private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Handled) return;
			bool ctrl = IsDown(VirtualKey.Control), alt = IsDown(VirtualKey.Menu), shift = IsDown(VirtualKey.Shift);
			if (_list is not null)
			{
				e.Handled = true; // it has all the keys while it is open
				StepList(e.Key, shift);
				return;
			}
			if (NativeMethods.IsPrimaryButtonDown()) return;
			// Held down, the keys that go somewhere keep going. The others would act again on something else.
			var isFirst = !e.KeyStatus.WasKeyDown;
			e.Handled = e.Key switch
			{
				VirtualKey.Tab when ctrl && !alt => OpenList(VirtualKey.Control, shift),
				VirtualKey.F7 when alt && !ctrl => OpenList(VirtualKey.Menu, shift),
				VirtualKey.F6 when alt && !ctrl => GoTo(_layout.Next(shift, _host.AreSectionsShown)),
				VirtualKey.PageDown when ctrl && !shift => GoTo(_layout.NextTab()),
				VirtualKey.PageUp when ctrl && !shift => GoTo(_layout.NextTab(back: true)),
				VirtualKey.Escape when shift && !ctrl && !alt => isFirst && Hide(),
				>= VirtualKey.Number1 and <= VirtualKey.Number9 when ctrl && alt && !shift && !IsDown(VirtualKey.RightMenu) =>
					isFirst && _windows.PressLayoutKey(e.Key - VirtualKey.Number0), // the right Alt is AltGr, which types with them
				_ when ctrl && alt && !shift && !IsDown(VirtualKey.RightMenu) && e.Key != VirtualKey.None && e.Key == _host.BackgroundKey =>
					isFirst && SwitchBackground(),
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

		// -- THE LIST --

		// Open now, and the key that keeps it open.
		private DockList? _list;
		private VirtualKey _heldKey;

		private bool OpenList(VirtualKey heldKey, bool back)
		{
			var rows = _layout.LastUsed(_host.AreSectionsShown).Where(i => i is not null || _host.BackgroundTitle.Length > 0)
				.Select(i => new DockListRow(i, _host.BackgroundTitle, _host.Words.BehindTab)).ToList();
			if (rows.Count == 0) return false;
			// The first is where the user is, unless that is a background with no row.
			var next = ReferenceEquals(rows[0].Item, _layout.InUse) && rows.Count > 1 ? 1 : 0;
			_heldKey = heldKey;
			_list = _host.ShowList(rows, back ? rows.Count - 1 : next);
			_list.Clicked += OnListClicked;
			return true;
		}

		private void StepList(VirtualKey key, bool shift)
		{
			if (!IsDown(_heldKey)) CloseList(); // let go where it was not heard
			else if (key is VirtualKey.Tab or VirtualKey.F7) _list!.Step(shift ? -1 : 1);
			else if (key is VirtualKey.Down or VirtualKey.Up) _list!.Step(key == VirtualKey.Up ? -1 : 1);
		}

		private void OnPreviewKeyUp(object sender, KeyRoutedEventArgs e)
		{
			if (_list is null || e.Key != _heldKey) return;
			e.Handled = true;
			GoToRow(_list.Picked);
		}

		private void OnListClicked(object? sender, DockListRow row) => GoToRow(row);

		private void GoToRow(DockListRow row)
		{
			CloseList(); // first: going there brings another window to the front
			if (row.Item is not { } item) _windows.EnterBackground();
			else if (item is { IsVisible: true, IsAvailable: true }) _windows.GoTo(item);
		}

		/// <summary>Closes the list, if it is open, and goes nowhere.</summary>
		public void CloseList()
		{
			if (_list is null) return;
			_list.Clicked -= OnListClicked;
			_list = null;
			_host.HideList();
		}

		// Away from it first: focus left in a view that goes jumps to whatever comes next.
		private bool Hide()
		{
			if (_layout.InUse is not { } item) return false;
			_windows.GoToBackground();
			item.Hide();
			return true;
		}

		// The app's background: a section, or the background again.
		private bool SwitchBackground()
		{
			if (_layout.BackgroundItem is not { } item) return false;
			item.IsVisible = !item.IsVisible;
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
