using DragDock.WinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Views
{
	/// <summary>How the files look. DragDock saves the name of the one the user freezes.</summary>
	public enum FilesStyle
	{
		List,
		Tiles,
	}

	/// <summary>See the XAML header.</summary>
	public sealed partial class FilesView : UserControl
	{
		private const double TilesFromWidth = 300;

		private readonly DockSlotWatcher _watcher;

		public FilesView()
		{
			InitializeComponent();
			_watcher = new DockSlotWatcher(this, ShowStyle);
		}

		public FilesViewModel? ViewModel
		{
			get => (FilesViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(FilesViewModel), typeof(FilesView), new PropertyMetadata(null));

		// The style its size asks for, unless the user has frozen one. Asking is what gives the section its switch.
		private void ShowStyle()
		{
			var style = _watcher.StyleFor(_watcher.Size.SectionWidth >= TilesFromWidth ? FilesStyle.Tiles : FilesStyle.List);
			VisualStateManager.GoToState(this, style.ToString(), useTransitions: false);
		}

		private void OnFileClick(object sender, RoutedEventArgs e)
		{
			if ((sender as Button)?.Tag is string name) ViewModel?.Open(name);
		}
	}
}
