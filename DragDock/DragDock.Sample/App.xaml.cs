using Microsoft.UI.Xaml;

namespace DragDock.Sample
{
	/// <summary>The app: opens the one main window.</summary>
	public partial class App : Application
	{
		private Window? _window;

		public App()
		{
			InitializeComponent();
		}

		protected override void OnLaunched(LaunchActivatedEventArgs args)
		{
			_window = new MainWindow();
			_window.Activate();
		}
	}
}
