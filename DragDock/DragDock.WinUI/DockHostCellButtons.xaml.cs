using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DragDock.WinUI
{
	/// <summary>The buttons of one docked section (see the XAML header).</summary>
	internal sealed partial class DockHostCellButtons : UserControl
	{
		public DockHostCellButtons()
		{
			InitializeComponent();
		}

		/// <summary>The section they are for.</summary>
		public DockCellPlace? Cell
		{
			get => (DockCellPlace?)GetValue(CellProperty);
			set => SetValue(CellProperty, value);
		}

		public static readonly DependencyProperty CellProperty =
			DependencyProperty.Register(nameof(Cell), typeof(DockCellPlace), typeof(DockHostCellButtons), new PropertyMetadata(null));

		/// <summary>The row they are in shows. A section has two such rows and shows one, so only that one builds the item's own buttons.</summary>
		public bool IsOn
		{
			get => (bool)GetValue(IsOnProperty);
			set => SetValue(IsOnProperty, value);
		}

		public static readonly DependencyProperty IsOnProperty =
			DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(DockHostCellButtons), new PropertyMetadata(false));

		// -- x:Bind helpers --

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility FloatWhen(bool isInWindow, DockItem? item) => ShownWhen(!isInWindow && item is { CanFloat: true });

		public Visibility HideWhen(DockItem? item) => ShownWhen(item is { IsBackground: false });

		public Visibility BackgroundWhen(DockItem? item) => ShownWhen(item is { IsBackground: true });

		// With its keys, if it has any. They are given only so that x:Bind asks again when their words change.
		public string BackgroundHint(string words, string keys) => Cell?.Host.BackgroundKeyText is { Length: > 0 } text ? $"{words} ({text})" : words;

		public DataTemplate? ButtonsTemplate(DockItem? item, bool isOn) => item is null || !isOn ? null : DockTemplates.ForDockedButtons(item);

		// Nothing at all without a template: a ContentControl would write the view model's type name.
		public object? ButtonsContent(DockItem? item, bool isOn) => ButtonsTemplate(item, isOn) is null ? null : item!.ViewModel;

		// What the row stands for: everything tabbed here, or with the tabs in it the one in front.
		private DockGroup? Group => Cell is { Item: { } item } cell ? cell.HasTopTabs ? DockGroup.Only(item) : item.Layout.GroupOf(item) : null;

		private void OnFloatClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.Layout.Float(group);
		}

		private void OnDockClick(object sender, RoutedEventArgs e)
		{
			if (Group is { } group) group.Front.Layout.DockBack(group);
		}

		private void OnHideClick(object sender, RoutedEventArgs e) => Cell?.Item?.Hide();
	}
}
