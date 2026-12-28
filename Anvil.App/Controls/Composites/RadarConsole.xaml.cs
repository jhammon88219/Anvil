using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The Radar Console section's view, docked or floating (see the XAML header).
	/// </summary>
	public sealed partial class RadarConsole : UserControl
	{
		public RadarConsole()
		{
			InitializeComponent();
		}

		/// <summary>The app's view model; the section's template binds it.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(RadarConsole), new PropertyMetadata(null));

		// Floating, it is in a window whose keys never reach the main window's own handler (MainWindow.LoopKeys.cs).
		private void OnKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (ViewModel is { } vm) { LoopKeyInput.Handle(e, vm.LoopKeys); }
		}

		public Visibility HiddenWhen(bool on) => on ? Visibility.Collapsed : Visibility.Visible;
	}
}
