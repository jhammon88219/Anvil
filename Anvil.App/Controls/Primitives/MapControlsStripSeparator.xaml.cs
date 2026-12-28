using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Primitives
{
	/// <summary>The thin line between two groups of Map Tools (see MapControlsStripSeparator.xaml).</summary>
	public sealed partial class MapControlsStripSeparator : UserControl
	{
		public MapControlsStripSeparator() => InitializeComponent();

		/// <summary>The groups are one under the other, so the line goes across.</summary>
		public bool IsAcross
		{
			get => (bool)GetValue(IsAcrossProperty);
			set => SetValue(IsAcrossProperty, value);
		}

		public static readonly DependencyProperty IsAcrossProperty =
			DependencyProperty.Register(nameof(IsAcross), typeof(bool), typeof(MapControlsStripSeparator), new PropertyMetadata(false));

		// NaN = as wide as the host makes it.
		public double LineWidth(bool isAcross) => isAcross ? double.NaN : 1;

		public double LineHeight(bool isAcross) => isAcross ? 1 : 18;

		public Thickness LineMargin(bool isAcross) => isAcross ? new Thickness(6, 0, 6, 0) : default;
	}
}
