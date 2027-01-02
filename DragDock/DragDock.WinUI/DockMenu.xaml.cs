using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>The menu of a title or a tab (see the XAML header).</summary>
	internal sealed partial class DockMenu : MenuFlyout
	{
		public DockMenu()
		{
			InitializeComponent();
		}

		/// <summary>What it is about. A <see cref="DockDragHandle"/> it opens on says so by itself.</summary>
		public DockGroup? Group { get; set; }

		private void OnOpening(object? sender, object e)
		{
			if (Target is DockDragHandle handle) Group = handle.Group;
			ShowWords((HostAround(Target) ?? (Group is { } about ? DockFloatingWindows.HostOf(about.Front) : null))?.Words ?? new DockWords());
			ShowFreeze();
			// What is not all of a floating window can still float by itself.
			DockMenuFloat.IsEnabled = Group is { Front: { } front } group && (!front.IsFloating
				|| front.Layout.Floats.Of(front.Id) is { } window && group.Items.Count < front.Layout.AllIn(window)?.Items.Count);
			DockMenuDock.IsEnabled = Group is { Front.IsFloating: true };
			DockMenuHide.IsEnabled = Group is not null;

			var isBackground = Group is { Front.IsBackground: true };
			DockMenuCenter.Visibility = DockMenuBackground.Visibility = isBackground ? Visibility.Visible : Visibility.Collapsed;
			DockMenuFloat.Visibility = DockMenuDock.Visibility = DockMenuHide.Visibility = DockMenuRule.Visibility = isBackground ? Visibility.Collapsed : Visibility.Visible;
			if (!isBackground) return;
			DockMenuCenter.IsEnabled = !Group!.Front.Layout.Tree.IsInCenter(Group.Front.Id);
			DockMenuBackground.KeyboardAcceleratorTextOverride = DockFloatingWindows.HostOf(Group.Front)?.BackgroundKeyText ?? "";
		}

		// Not for several places at once, as each has a style of its own.
		private void ShowFreeze()
		{
			var has = Group is { Arrangement: null, Front.HasStyles: true };
			if (has) DockMenuFreeze.IsChecked = Group!.Front.IsStyleFrozen;
			if (has == Items.Contains(DockMenuFreeze)) return;
			if (has)
			{
				Items.Insert(0, DockMenuFreeze);
				Items.Insert(1, DockMenuFreezeRule);
			}
			else
			{
				Items.Remove(DockMenuFreeze);
				Items.Remove(DockMenuFreezeRule);
			}
		}

		private void OnFreezeClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.IsStyleFrozen = !group.Front.IsStyleFrozen;
		}

		private void ShowWords(DockWords words)
		{
			DockMenuFreeze.Text = words.FreezeStyle;
			DockMenuCenter.Text = words.PutInCenter;
			DockMenuFloat.Text = words.Float;
			DockMenuDock.Text = words.Dock;
			DockMenuFloat.KeyboardAcceleratorTextOverride = DockMenuDock.KeyboardAcceleratorTextOverride = words.FloatKeys;
			DockMenuHide.Text = words.Hide;
			DockMenuHide.KeyboardAcceleratorTextOverride = words.HideKeys;
			DockMenuBackground.Text = words.MakeBackground;
		}

		// The host it opens in. A floating window's own title bar is in none: the app's host has the words then.
		private static DockHost? HostAround(DependencyObject? at)
		{
			while (at is not null and not DockHost) at = VisualTreeHelper.GetParent(at);
			return at as DockHost;
		}

		private void OnCenterClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.Layout.PutInCenter(group.Front);
		}

		private void OnFloatClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.Layout.Float(group);
		}

		private void OnDockClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.Layout.DockBack(group);
		}

		private void OnHideClick(object sender, RoutedEventArgs e) => Group?.Front.Layout.Hide(Group);
	}
}
