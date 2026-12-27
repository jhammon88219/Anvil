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
			// A tab of a floating window can still float by itself.
			DockMenuFloat.IsEnabled = Group is { } group && (!group.Front.IsFloating || group.Items.Count < group.Front.Layout.GroupOf(group.Front).Items.Count);
			DockMenuDock.IsEnabled = Group is { Front.IsFloating: true };
			DockMenuHide.IsEnabled = Group is not null;
		}

		private void OnFloatClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.Layout.Float(group);
		}

		private void OnDockClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.Layout.DockBack(group);
		}

		private void OnHideClick(object sender, RoutedEventArgs e) => Group?.Front.Hide();
	}
}
