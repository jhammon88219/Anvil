using System;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The body of the top bar's Layouts menu: the named layouts and what can be done with them. See the XAML header.
	/// </summary>
	public sealed partial class LayoutsMenu : UserControl
	{
		public LayoutsMenu()
		{
			InitializeComponent();
		}

		/// <summary>The named layouts; bound from the host.</summary>
		public NamedLayoutsViewModel ViewModel
		{
			get => (NamedLayoutsViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(NamedLayoutsViewModel), typeof(LayoutsMenu), new PropertyMetadata(null));

		/// <summary>A mode runs, so there is an arrangement to reset.</summary>
		public bool CanReset
		{
			get => (bool)GetValue(CanResetProperty);
			set => SetValue(CanResetProperty, value);
		}

		public static readonly DependencyProperty CanResetProperty =
			DependencyProperty.Register(nameof(CanReset), typeof(bool), typeof(LayoutsMenu), new PropertyMetadata(false));

		/// <summary>Raised on every click, before anything else: the host closes the flyout (a menu's behaviour).</summary>
		public event EventHandler? Acted;

		/// <summary>A layout was clicked. The host asks first if changes would be lost.</summary>
		public event EventHandler<NamedLayoutRow>? PickRequested;

		public event EventHandler? SaveAsRequested;
		public event EventHandler? ManageRequested;
		public event EventHandler? ResetRequested;

		// The tick keeps its column when off, so the names line up.
		public static double TickOpacity(bool on) => on ? 1.0 : 0.0;

		private void OnLayoutClick(object sender, RoutedEventArgs e)
		{
			if ((sender as FrameworkElement)?.DataContext is not NamedLayoutRow row) return;
			Acted?.Invoke(this, EventArgs.Empty);
			PickRequested?.Invoke(this, row);
		}

		private void OnSaveClick(object sender, RoutedEventArgs e) => Act(() => ViewModel.Save());
		private void OnGoBackClick(object sender, RoutedEventArgs e) => Act(() => ViewModel.GoBack());
		private void OnAutoSaveClick(object sender, RoutedEventArgs e) => Act(() => ViewModel.IsAutoSaved = !ViewModel.IsAutoSaved);
		private void OnSaveAsClick(object sender, RoutedEventArgs e) => Act(() => SaveAsRequested?.Invoke(this, EventArgs.Empty));
		private void OnManageClick(object sender, RoutedEventArgs e) => Act(() => ManageRequested?.Invoke(this, EventArgs.Empty));
		private void OnResetClick(object sender, RoutedEventArgs e) => Act(() => ResetRequested?.Invoke(this, EventArgs.Empty));

		private void Act(Action action)
		{
			Acted?.Invoke(this, EventArgs.Empty);
			action();
		}
	}
}
