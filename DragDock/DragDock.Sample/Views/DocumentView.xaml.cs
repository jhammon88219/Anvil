using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Views
{
	/// <summary>See the XAML header.</summary>
	public sealed partial class DocumentView : UserControl
	{
		public DocumentView()
		{
			InitializeComponent();
		}

		public DocumentViewModel? ViewModel
		{
			get => (DocumentViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(DocumentViewModel), typeof(DocumentView), new PropertyMetadata(null));
	}
}
