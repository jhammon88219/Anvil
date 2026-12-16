using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.ViewModels;

namespace Anvil.Controls.GeneralSettingsConsoles
{
	/// <summary>Settings -> General's Window section (see the XAML header): single- or multi-monitor layout, and the reset of
	/// the separate windows' remembered spots.</summary>
	public sealed partial class GeneralSettingsConsoleWindow : UserControl
	{
		public GeneralSettingsConsoleWindow()
		{
			InitializeComponent();
		}

		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(GeneralSettingsConsoleWindow),
				new PropertyMetadata(null));

		private async void OnRestoreDefaults(object sender, RoutedEventArgs e)
		{
			if (ViewModel is { } vm && await Anvil.Dialogs.ConfirmResetDialog.ConfirmAsync(this, "Restore Window defaults?",
				"Monitors and Positions go back to the DEFAULT column."))
			{
				vm.ResetWindow();
			}
		}

		private async void OnResetPositions(object sender, RoutedEventArgs e)
		{
			if (ViewModel is { } vm && await Anvil.Dialogs.ConfirmResetDialog.ConfirmAsync(this, "Reset window positions?",
				"Every separate window goes back to its default spot and size, including any that are open now."))
			{
				vm.ResetWindowPositions();
			}
		}
	}
}
