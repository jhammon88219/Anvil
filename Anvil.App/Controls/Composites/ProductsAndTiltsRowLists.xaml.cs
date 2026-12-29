using System.ComponentModel;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>A map pane's products and tilts, as lists, for its key in Products and Tilts (see the XAML header).</summary>
	public sealed partial class ProductsAndTiltsRowLists : UserControl
	{
		private RadarPaneViewModel? _followed;

		public ProductsAndTiltsRowLists()
		{
			InitializeComponent();
			// Loaded = the key's flyout opened.
			Loaded += (_, _) => Follow(Label?.Pane);
			Unloaded += (_, _) => Follow(null);
		}

		/// <summary>The pane the lists are for.</summary>
		public RadarPaneLabelViewModel Label
		{
			get => (RadarPaneLabelViewModel)GetValue(LabelProperty);
			set => SetValue(LabelProperty, value);
		}

		public static readonly DependencyProperty LabelProperty =
			DependencyProperty.Register(nameof(Label), typeof(RadarPaneLabelViewModel), typeof(ProductsAndTiltsRowLists), new PropertyMetadata(null));

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		// Important: a click picks, never a selection change. The tilt list is refilled in place when the scan pattern changes, which clears
		// the selection, and that must not reach the pane. So the selection is only ever shown, from here.
		private void OnProductClick(object sender, ItemClickEventArgs e)
		{
			if (e.ClickedItem is RadarProductOption product && Label is { } label)
			{
				label.Pane.ProductIndex = ProductsAndTiltsRowListsProducts.Items.IndexOf(product);
			}
		}

		private void OnTiltClick(object sender, ItemClickEventArgs e)
		{
			if (e.ClickedItem is RadarTiltOption tilt && Label is { } label)
			{
				label.Pane.TiltIndex = ProductsAndTiltsRowListsTilts.Items.IndexOf(tilt);
			}
		}

		private void Follow(RadarPaneViewModel? pane)
		{
			if (_followed is not null) { _followed.PropertyChanged -= OnPanePropertyChanged; }
			_followed = pane;
			if (_followed is null) { return; }
			_followed.PropertyChanged += OnPanePropertyChanged;
			ShowPicked();
		}

		private void OnPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(RadarPaneViewModel.ProductIndex) or nameof(RadarPaneViewModel.TiltIndex) or nameof(RadarPaneViewModel.TiltLabel))
			{
				ShowPicked();
			}
		}

		private void ShowPicked()
		{
			if (_followed is not { } pane) { return; }
			Show(ProductsAndTiltsRowListsProducts, pane.ProductIndex);
			Show(ProductsAndTiltsRowListsTilts, pane.TiltIndex);
		}

		private static void Show(ListView list, int index) => list.SelectedIndex = index < list.Items.Count ? index : -1;
	}
}
