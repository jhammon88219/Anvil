using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Dialogs
{
	/// <summary>Asks for a new layout's name (see the XAML header).</summary>
	public sealed partial class SaveLayoutDialog : ContentDialog
	{
		private readonly Func<string, bool> _isTaken;

		private SaveLayoutDialog(Func<string, bool> isTaken)
		{
			_isTaken = isTaken;
			InitializeComponent();
		}

		/// <summary>Asks over the window <paramref name="over"/> is in. <paramref name="isTaken"/>: a layout has this name already.</summary>
		/// <returns>The name, or null for Cancel.</returns>
		public static async Task<string?> AskAsync(FrameworkElement over, Func<string, bool> isTaken)
		{
			var dialog = new SaveLayoutDialog(isTaken) { XamlRoot = over.XamlRoot, RequestedTheme = over.ActualTheme };
			return await dialog.ShowAsync() == ContentDialogResult.Primary ? dialog.SaveLayoutDialogName.Text.Trim() : null;
		}

		private void OnNameChanged(object sender, TextChangedEventArgs e)
		{
			var name = SaveLayoutDialogName.Text.Trim();
			var isTaken = _isTaken(name);
			IsPrimaryButtonEnabled = name.Length > 0;
			PrimaryButtonText = isTaken ? "Replace" : "Save";
			SaveLayoutDialogTaken.Visibility = isTaken ? Visibility.Visible : Visibility.Collapsed;
		}
	}
}
