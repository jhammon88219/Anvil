using DragDock.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Views
{
	/// <summary>See the XAML header.</summary>
	public sealed partial class ToolsView : UserControl
	{
		// Tells when the section's shape or size changes. XAML's own size trigger looks at the whole window.
		private readonly DockSlotWatcher _watcher;

		public ToolsView()
		{
			InitializeComponent();
			_watcher = new DockSlotWatcher(this, ShowShape);
		}

		public ToolsViewModel? ViewModel
		{
			get => (ToolsViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(ToolsViewModel), typeof(ToolsView), new PropertyMetadata(null));

		private void ShowShape() => VisualStateManager.GoToState(this, _watcher.Shape.ToString(), useTransitions: false);

		private void OnModeClick(object sender, RoutedEventArgs e) => ViewModel?.SwitchMode();

		private void OnPageClick(object sender, RoutedEventArgs e) => ViewModel?.SwitchPage();

		private void OnFloatClick(object sender, RoutedEventArgs e) => ViewModel?.FloatOrDock();
	}
}
