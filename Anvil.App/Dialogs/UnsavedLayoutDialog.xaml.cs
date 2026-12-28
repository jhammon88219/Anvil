using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Dialogs
{
	/// <summary>Asks what to do with a layout's unsaved changes (see the XAML header).</summary>
	public sealed partial class UnsavedLayoutDialog : ContentDialog
	{
		public UnsavedLayoutDialog(string name)
		{
			InitializeComponent();
			Title = $"Save \u201C{name}\u201D?";
		}

		/// <summary>Show it over <paramref name="anchor"/>'s window. True = save them, false = drop them, null = stay.</summary>
		public static async Task<bool?> AskAsync(UIElement anchor, string name)
		{
			var dialog = new UnsavedLayoutDialog(name) { XamlRoot = anchor.XamlRoot };
			return await dialog.ShowAsync() switch
			{
				ContentDialogResult.Primary => true,
				ContentDialogResult.Secondary => false,
				_ => null,
			};
		}
	}
}
