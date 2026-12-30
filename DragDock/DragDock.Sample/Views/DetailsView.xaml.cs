using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Views
{
	/// <summary>See the XAML header.</summary>
	public sealed partial class DetailsView : UserControl
	{
		public DetailsView()
		{
			InitializeComponent();
		}

		public DetailsViewModel? ViewModel
		{
			get => (DetailsViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(DetailsViewModel), typeof(DetailsView), new PropertyMetadata(null));
	}
}
