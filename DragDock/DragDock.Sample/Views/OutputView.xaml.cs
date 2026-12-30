using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample.Views
{
	/// <summary>See the XAML header.</summary>
	public sealed partial class OutputView : UserControl
	{
		public OutputView()
		{
			InitializeComponent();
		}

		public OutputViewModel? ViewModel
		{
			get => (OutputViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(OutputViewModel), typeof(OutputView), new PropertyMetadata(null));
	}
}
