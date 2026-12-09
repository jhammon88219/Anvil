using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.Composites
{
	/// <summary>Settings -> Appearance (see the XAML header): the Theme and Edges sections.</summary>
	public sealed partial class AppearanceSettingsTab : UserControl, Primitives.ISettingsPage
	{
		public AppearanceSettingsTab()
		{
			InitializeComponent();
		}

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(AppearanceSettingsTab), new PropertyMetadata(null));

		public string ResetAllToolTip => "Theme and Edges back to their DEFAULT columns (asks first)";

		public async void ResetAll()
		{
			if (ViewModel is { } vm && await Anvil.Dialogs.ConfirmResetDialog.ConfirmAsync(this, "Reset all Appearance settings?",
				"Theme and Edges go back to their defaults — the DEFAULT column on this page. This can't be undone."))
			{
				vm.ResetAppearance();
			}
		}
	}
}
