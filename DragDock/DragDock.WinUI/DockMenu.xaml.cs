using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
