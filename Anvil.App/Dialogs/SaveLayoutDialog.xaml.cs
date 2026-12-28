using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Dialogs
{
	/// <summary>Asks for a new layout's name (see the XAML header). <see cref="AskAsync"/> gives the name, or null for Cancel.</summary>
	public sealed partial class SaveLayoutDialog : ContentDialog
	{
		private readonly Func<string, bool> _isTaken;

		public SaveLayoutDialog(Func<string, bool> isTaken)
		{
			_isTaken = isTaken;
			InitializeComponent();
		}

		/// <summary>Show it over <paramref name="anchor"/>'s window. <paramref name="isTaken"/>: a layout has this name already.</summary>
		public static async Task<string?> AskAsync(UIElement anchor, Func<string, bool> isTaken)
		{
			var dialog = new SaveLayoutDialog(isTaken) { XamlRoot = anchor.XamlRoot };
			return await dialog.ShowAsync() == ContentDialogResult.Primary ? dialog.SaveLayoutDialogName.Text.Trim() : null;
		}

		private void OnNameChanged(object sender, TextChangedEventArgs e)
		{
			var name = SaveLayoutDialogName.Text.Trim();
			var taken = _isTaken(name);
			IsPrimaryButtonEnabled = name.Length > 0;
			PrimaryButtonText = taken ? "Replace" : "Save";
			DefaultButton = taken ? ContentDialogButton.Close : ContentDialogButton.Primary;
			SaveLayoutDialogTaken.Text = $"You already have a layout called \u201C{name}\u201D. Replacing it can\u2019t be undone.";
			SaveLayoutDialogTaken.Visibility = taken ? Visibility.Visible : Visibility.Collapsed;
		}
	}
}
