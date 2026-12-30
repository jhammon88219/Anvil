using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.Sample
{
	/// <summary>The body of the Layouts menu (see the XAML header).</summary>
	public sealed partial class LayoutsMenu : UserControl
	{
		public LayoutsMenu()
		{
			InitializeComponent();
		}

		public LayoutsViewModel ViewModel
		{
			get => (LayoutsViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(LayoutsViewModel), typeof(LayoutsMenu), new PropertyMetadata(null));

		/// <summary>Something was clicked, and the menu is to close. Comes before the others.</summary>
		public event EventHandler? Acted;

		public event EventHandler<LayoutRow>? PickRequested;

		public event EventHandler? SaveAsRequested;

		public event EventHandler? ResetRequested;

		public event EventHandler? DeleteRequested;

		private void OnLayoutClick(object sender, RoutedEventArgs e)
		{
			if ((sender as FrameworkElement)?.DataContext is not LayoutRow row) return;
			Act(() => PickRequested?.Invoke(this, row));
		}

		private void OnSaveClick(object sender, RoutedEventArgs e) => Act(ViewModel.Save);

		private void OnGoBackClick(object sender, RoutedEventArgs e) => Act(ViewModel.GoBack);

		private void OnSaveAsClick(object sender, RoutedEventArgs e) => Act(() => SaveAsRequested?.Invoke(this, EventArgs.Empty));

		private void OnResetClick(object sender, RoutedEventArgs e) => Act(() => ResetRequested?.Invoke(this, EventArgs.Empty));

		private void OnDeleteClick(object sender, RoutedEventArgs e) => Act(() => DeleteRequested?.Invoke(this, EventArgs.Empty));

		// The menu stays open: it shows what changed.
		private void OnAutoSaveClick(object sender, RoutedEventArgs e) => ViewModel.IsAutoSaved = ((CheckBox)sender).IsChecked == true;

		private void Act(Action action)
		{
			Acted?.Invoke(this, EventArgs.Empty);
			action();
		}
	}
}
