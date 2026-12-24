using DragDock;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>The title row of a pane's Layers section (see the XAML header).</summary>
	public sealed partial class TemporalPaneLayersHeading : UserControl
	{
		public TemporalPaneLayersHeading() => InitializeComponent();

		/// <summary>This pane's Layers dock item.</summary>
		public DockItem? Item
		{
			get => (DockItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(DockItem), typeof(TemporalPaneLayersHeading), new PropertyMetadata(null));

		/// <summary>What the row takes from the pane: its height and the gap under it.</summary>
		internal double TakenHeight => Height + Margin.Bottom;

		private void OnFloatClick(object sender, RoutedEventArgs e) => Item?.Float();

		private void OnHideClick(object sender, RoutedEventArgs e) => Item?.Hide();
	}
}
