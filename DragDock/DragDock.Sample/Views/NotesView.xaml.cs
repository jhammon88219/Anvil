using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Views
{
	/// <summary>See the XAML header.</summary>
	public sealed partial class NotesView : UserControl
	{
		public NotesView()
		{
			InitializeComponent();
		}

		public NotesViewModel? ViewModel
		{
			get => (NotesViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(NotesViewModel), typeof(NotesView), new PropertyMetadata(null));
	}
}
