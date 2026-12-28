using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The Products and Tilts section's view, docked or floating (see the XAML header).
	/// </summary>
	public sealed partial class ProductsAndTilts : UserControl
	{
		public ProductsAndTilts()
		{
			InitializeComponent();
		}

		/// <summary>The panes and the buttons; the section's template binds it.</summary>
		public ProductsAndTiltsViewModel Section
		{
			get => (ProductsAndTiltsViewModel)GetValue(SectionProperty);
			set => SetValue(SectionProperty, value);
		}

		public static readonly DependencyProperty SectionProperty =
			DependencyProperty.Register(nameof(Section), typeof(ProductsAndTiltsViewModel), typeof(ProductsAndTilts), new PropertyMetadata(null));

		/// <summary>The number and arrow keys, for a floating section: its window's keys never reach the main window's own handler.</summary>
		public RadarPaneKeysViewModel Keys
		{
			get => (RadarPaneKeysViewModel)GetValue(KeysProperty);
			set => SetValue(KeysProperty, value);
		}

		public static readonly DependencyProperty KeysProperty =
			DependencyProperty.Register(nameof(Keys), typeof(RadarPaneKeysViewModel), typeof(ProductsAndTilts), new PropertyMetadata(null));

		private void OnKeyDown(object sender, KeyRoutedEventArgs e)
		{
			if (Keys is { } keys) { PaneKeyInput.Handle(e, keys); }
		}

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility HiddenWhen(bool on) => on ? Visibility.Collapsed : Visibility.Visible;

		// Static: the pane tiles' template calls these.
		public static double LiveOpacity(bool live) => live ? 1.0 : 0.45;

		/// <summary>What a screen reader says for a pane's tile.</summary>
		public static string PaneTip(string name, string what, string detail) => $"{name}, {what} {detail}";
	}
}
