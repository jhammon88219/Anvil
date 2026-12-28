using Anvil.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// One map pane's row in the Products and Tilts section: name, product, tilt, color scale (see the XAML header).
	/// </summary>
	public sealed partial class ProductsAndTiltsRow : UserControl
	{
		public ProductsAndTiltsRow()
		{
			InitializeComponent();
			// handledEventsToo: the pickers take the press, and opening one must pick this pane too.
			AddHandler(PointerPressedEvent, new PointerEventHandler(OnRowPressed), true);
		}

		/// <summary>The pane this row belongs to.</summary>
		public RadarPaneLabelViewModel Label
		{
			get => (RadarPaneLabelViewModel)GetValue(LabelProperty);
			set => SetValue(LabelProperty, value);
		}

		public static readonly DependencyProperty LabelProperty =
			DependencyProperty.Register(nameof(Label), typeof(RadarPaneLabelViewModel), typeof(ProductsAndTiltsRow), new PropertyMetadata(null));

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility HiddenWhen(bool on) => on ? Visibility.Collapsed : Visibility.Visible;

		public Visibility ShownWhenAny(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		public global::Windows.UI.Text.FontWeight NameWeight(bool picked) => picked ? FontWeights.SemiBold : FontWeights.Normal;

		/// <summary>What a screen reader says for a picker: whose it is, then what.</summary>
		public string PickerName(string pane, string what) => $"{pane} {what}";

		private void OnRowPressed(object sender, PointerRoutedEventArgs e) => Label?.Pick();
	}
}
