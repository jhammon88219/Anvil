using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.TemporalPanes.TemporalPaneLayers
{
	/// <summary>A map layer's mark (see the XAML header).</summary>
	public sealed partial class TemporalPaneLayerMark : UserControl
	{
		public TemporalPaneLayerMark() => InitializeComponent();

		/// <summary>One of Models/Map/LayerOrder's ids.</summary>
		public string LayerId
		{
			get => (string)GetValue(LayerIdProperty);
			set => SetValue(LayerIdProperty, value);
		}

		public static readonly DependencyProperty LayerIdProperty =
			DependencyProperty.Register(nameof(LayerId), typeof(string), typeof(TemporalPaneLayerMark), new PropertyMetadata(string.Empty));

		public bool Is(string layerId, string which) => layerId == which;
	}
}
