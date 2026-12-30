using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Dialogs
{
	/// <summary>A question before something is lost (see the XAML header).</summary>
	public sealed partial class AskDialog : ContentDialog
	{
		private AskDialog()
		{
			InitializeComponent();
		}

		/// <summary>Asks over the window <paramref name="over"/> is in. <paramref name="no"/>: a second button, or empty for none.</summary>
		/// <returns>Primary for yes, Secondary for no, None for Cancel.</returns>
		public static async Task<ContentDialogResult> AskAsync(FrameworkElement over, string title, string text, string yes, string no = "")
		{
			var dialog = new AskDialog
			{
				XamlRoot = over.XamlRoot,
				RequestedTheme = over.ActualTheme,
				Title = title,
				PrimaryButtonText = yes,
				SecondaryButtonText = no,
			};
			dialog.AskDialogText.Text = text;
			return await dialog.ShowAsync();
		}
	}
}
