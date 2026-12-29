using Anvil.Models;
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

		/// <summary>Until the section has a size: the smallest form.</summary>
		internal static readonly ProductsAndTiltsLayout NoArrangement = new(ProductsAndTiltsForm.Line, 1);

		/// <summary>Which form it takes, and what fits in it. Never null: x:Bind does not call a function given null (docs/bugs.md S50).</summary>
		public ProductsAndTiltsLayout Arrangement
		{
			get => (ProductsAndTiltsLayout)GetValue(ArrangementProperty);
			set => SetValue(ArrangementProperty, value);
		}

		public static readonly DependencyProperty ArrangementProperty =
			DependencyProperty.Register(nameof(Arrangement), typeof(ProductsAndTiltsLayout), typeof(ProductsAndTiltsRow), new PropertyMetadata(NoArrangement));

		public bool IsCard(ProductsAndTiltsLayout arrangement) => arrangement.Form == ProductsAndTiltsForm.Card;

		public bool IsLine(ProductsAndTiltsLayout arrangement) => arrangement.Form == ProductsAndTiltsForm.Line;

		public bool IsKey(ProductsAndTiltsLayout arrangement) => arrangement.Form == ProductsAndTiltsForm.Key;

		public Visibility ShownWhenNamed(ProductsAndTiltsLayout arrangement) => ShownWhen(arrangement.IsNamed);

		public Visibility ShownWhenScaled(ProductsAndTiltsLayout arrangement) => ShownWhen(arrangement.HasScale);

		// A model's product is a long name, and its key is not for picking: the model's name is enough.
		public Visibility ShownWhenTilted(ProductsAndTiltsLayout arrangement, bool isModel) => ShownWhen(arrangement.HasTilt && !isModel);

		public bool IsOff(bool on) => !on;

		// A line has no room for the card's notice, so it is what pointing at the row says. Null = no tooltip.
		public object? NoticeTip(string notice) => string.IsNullOrEmpty(notice) ? null : notice;

		// The key has no room for the pane's name either.
		public object KeyTip(string pane, string notice) => string.IsNullOrEmpty(notice) ? $"{pane}'s product and tilt" : $"{pane}. {notice}";

		/// <summary>What a screen reader says for the key: whose it is, then what it shows.</summary>
		public string KeyName(string pane, string what, string detail) => $"{pane}, {what} {detail}";

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public Visibility HiddenWhen(bool on) => on ? Visibility.Collapsed : Visibility.Visible;

		public Visibility ShownWhenAny(string text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		public global::Windows.UI.Text.FontWeight NameWeight(bool picked) => picked ? FontWeights.SemiBold : FontWeights.Normal;

		/// <summary>What a screen reader says for a picker: whose it is, then what.</summary>
		public string PickerName(string pane, string what) => $"{pane} {what}";

		private void OnRowPressed(object sender, PointerRoutedEventArgs e) => Label?.Pick();
	}
}
