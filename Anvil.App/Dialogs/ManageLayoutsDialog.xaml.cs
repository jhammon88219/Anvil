using System;
using System.Threading.Tasks;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Anvil.Dialogs
{
	/// <summary>Moves, renames and deletes the named layouts (see the XAML header).</summary>
	public sealed partial class ManageLayoutsDialog : ContentDialog
	{
		public ManageLayoutsDialog(NamedLayoutsViewModel layouts)
		{
			Layouts = layouts;
			InitializeComponent();
		}

		public NamedLayoutsViewModel Layouts { get; }

		/// <summary>Show it over <paramref name="anchor"/>'s window.</summary>
		public static async Task ShowAsync(UIElement anchor, NamedLayoutsViewModel layouts)
		{
			await new ManageLayoutsDialog(layouts) { XamlRoot = anchor.XamlRoot }.ShowAsync();
			foreach (var row in layouts.Rows) { row.IsRenaming = row.IsDeleting = false; } // the next time starts at rest
		}

		private static NamedLayoutRow RowOf(object sender) => (NamedLayoutRow)((FrameworkElement)sender).DataContext;

		private void OnMoveUpClick(object sender, RoutedEventArgs e) => Move(RowOf(sender), Layouts.MoveUp);
		private void OnMoveDownClick(object sender, RoutedEventArgs e) => Move(RowOf(sender), Layouts.MoveDown);

		// The list makes the moved row anew, which loses the focus: back to it.
		private void Move(NamedLayoutRow row, Action<NamedLayoutRow> move)
		{
			move(row);
			ManageLayoutsDialogRows.UpdateLayout();
			if (ManageLayoutsDialogRows.ContainerFromItem(row) is { } container
				&& FocusManager.FindFirstFocusableElement(container) is Control first)
			{
				first.Focus(FocusState.Programmatic);
			}
		}

		private void OnRenameClick(object sender, RoutedEventArgs e) => RowOf(sender).IsRenaming = true;
		private void OnDeleteClick(object sender, RoutedEventArgs e) => RowOf(sender).IsDeleting = true;
		private void OnRenameConfirmed(object sender, RoutedEventArgs e) => Layouts.Rename(RowOf(sender));
		private void OnDeleteConfirmed(object sender, RoutedEventArgs e) => Layouts.Delete(RowOf(sender));

		private void OnRowCancelClick(object sender, RoutedEventArgs e)
		{
			var row = RowOf(sender);
			row.IsRenaming = row.IsDeleting = false;
		}

		private void OnNewNameLoaded(object sender, RoutedEventArgs e)
		{
			var box = (TextBox)sender;
			box.Focus(FocusState.Programmatic);
			box.SelectAll();
		}

		private void OnKeepLoaded(object sender, RoutedEventArgs e) => ((Button)sender).Focus(FocusState.Programmatic);

		// Taken here, so that they do not close the dialog.
		private void OnNewNameKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (e.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
			e.Handled = true;
			var row = RowOf(sender);
			if (e.Key == VirtualKey.Enter) Layouts.Rename(row);
			else row.IsRenaming = false;
		}
	}
}
