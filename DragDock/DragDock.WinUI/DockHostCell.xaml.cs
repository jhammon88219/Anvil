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

		/// <summary>What moves it and has the menu: its title row, or its grip.</summary>
		public DockDragHandle Title => Cell is { HasGrip: true } ? DockHostCellGrip : DockHostCellTitle;

		// -- x:Bind helpers --

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility HiddenWhen(bool on) => ShownWhen(!on);

		// The grip: as high as a strip, as wide as a column, and GripLength the other way.
		private const double GripLength = 20;

		public double GripWidth(DockShape shape) => shape == DockShape.Column ? double.NaN : GripLength;

		public double GripHeight(DockShape shape) => shape == DockShape.Column ? GripLength : double.NaN;

		public HorizontalAlignment GripAcross(DockShape shape) => shape == DockShape.Column ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;

		public VerticalAlignment GripDown(DockShape shape) => shape == DockShape.Column ? VerticalAlignment.Top : VerticalAlignment.Stretch;

		public double GripAngle(DockShape shape) => shape == DockShape.Column ? 90 : 0;

		public string GripHint(string? title) => $"{title}: drag to move, right-click for more";

		public DataTemplate? ButtonsTemplate(DockItem? item) => item is null ? null : DockTemplates.ForDockedButtons(item);

		// Nothing at all without a template: a ContentControl would write the view model's type name.
		public object? ButtonsContent(DockItem? item) => ButtonsTemplate(item) is null ? null : item!.ViewModel;

		// What the title stands for: everything tabbed here.
		private void OnFloatClick(object sender, RoutedEventArgs e)
		{
			if (Cell?.Item is { } item) item.Layout.Float(item.Layout.GroupOf(item));
		}

		private void OnDockClick(object sender, RoutedEventArgs e)
		{
			if (Cell?.Item is { } item) item.Layout.DockBack(item.Layout.GroupOf(item));
		}

		private void OnHideClick(object sender, RoutedEventArgs e) => Cell?.Item?.Hide();
	}
}
