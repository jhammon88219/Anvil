using Anvil.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>A radar site key's returns mark, drawn again over what covers the map's own (see the XAML header).</summary>
	public sealed partial class MapSiteKeyReturnsBadge : UserControl
	{
		public MapSiteKeyReturnsBadge()
		{
			InitializeComponent();
		}

		/// <summary>The key whose mark it shows, live.</summary>
		public RadarSiteKey? Key
		{
			get => (RadarSiteKey?)GetValue(KeyProperty);
			set => SetValue(KeyProperty, value);
		}

		public static readonly DependencyProperty KeyProperty =
			DependencyProperty.Register(nameof(Key), typeof(RadarSiteKey), typeof(MapSiteKeyReturnsBadge), new PropertyMetadata(null));
	}
}
