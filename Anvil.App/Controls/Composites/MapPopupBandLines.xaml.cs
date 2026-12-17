using System.Collections.Generic;
using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>The lines under a warning's title, on its hazard band (see the XAML header).</summary>
	public sealed partial class MapPopupBandLines : UserControl
	{
		public MapPopupBandLines()
		{
			InitializeComponent();
		}

		/// <summary>What to say, top to bottom; null or empty draws nothing.</summary>
		public IReadOnlyList<MapPopupBandLine>? Lines
		{
			get => (IReadOnlyList<MapPopupBandLine>?)GetValue(LinesProperty);
			set => SetValue(LinesProperty, value);
		}

		public static readonly DependencyProperty LinesProperty =
			DependencyProperty.Register(nameof(Lines), typeof(IReadOnlyList<MapPopupBandLine>), typeof(MapPopupBandLines), new PropertyMetadata(null));
	}
}
