using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>The frame of one docked section (see the XAML header).</summary>
	internal sealed partial class DockHostCell : UserControl
	{
		public DockHostCell()
		{
			InitializeComponent();
		}

		/// <summary>What it shows. The host changes what is in it as sections move, and reuses the frame.</summary>
		public DockCellPlace? Cell
		{
			get => (DockCellPlace?)GetValue(CellProperty);
			set => SetValue(CellProperty, value);
		}

		public static readonly DependencyProperty CellProperty =
			DependencyProperty.Register(nameof(Cell), typeof(DockCellPlace), typeof(DockHostCell), new PropertyMetadata(null));

		// -- x:Bind helpers --

		public Thickness TitleMargin(double top) => new(10, top, 16, 0);

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public DataTemplate? ButtonsTemplate(DockItem? item) => item is null ? null : DockTemplates.ForDockedButtons(item);

		// Nothing at all without a template: a ContentControl would write the view model's type name.
		public object? ButtonsContent(DockItem? item) => ButtonsTemplate(item) is null ? null : item!.ViewModel;

		private void OnFloatClick(object sender, RoutedEventArgs e) => Cell?.Item?.Float();

		private void OnHideClick(object sender, RoutedEventArgs e) => Cell?.Item?.Hide();

		private void OnTabClick(object? sender, EventArgs e)
		{
			if (sender is DockDragHandle { Item: { } item }) BringToFront(item);
		}

		private void OnMoreTabsOpening(object? sender, object e) =>
			DockHostCellMoreTabs.ItemsSource = Cell?.Tabs.Where(t => !t.HasPlace).ToList();

		private void OnMoreTabClick(object sender, ItemClickEventArgs e)
		{
			DockHostCellMoreTabsFlyout.Hide();
			if (e.ClickedItem is DockTabPlace { Item: { } item }) BringToFront(item);
		}

		private void BringToFront(DockItem item)
		{
			if (Cell?.Host.Layout is not { } layout) return;
			layout.Tree.Activate(item.Id);
			layout.Use(item);
		}
	}
}
