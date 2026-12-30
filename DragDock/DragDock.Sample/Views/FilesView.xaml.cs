using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Views
{
	/// <summary>See the XAML header.</summary>
	public sealed partial class FilesView : UserControl
	{
		public FilesView()
		{
			InitializeComponent();
		}

		public FilesViewModel? ViewModel
		{
			get => (FilesViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(FilesViewModel), typeof(FilesView), new PropertyMetadata(null));

		private void OnFileClick(object sender, RoutedEventArgs e)
		{
			if ((sender as Button)?.Content is string name) ViewModel?.Open(name);
		}
	}
}
