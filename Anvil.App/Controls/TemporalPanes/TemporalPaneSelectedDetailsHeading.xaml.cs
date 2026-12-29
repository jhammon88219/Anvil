using System.Collections.Generic;
using Anvil.Converters;
using Anvil.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>The head of what is selected (see the XAML header).</summary>
	public sealed partial class TemporalPaneSelectedDetailsHeading : UserControl
	{
		public TemporalPaneSelectedDetailsHeading() => InitializeComponent();

		/// <summary>What is selected.</summary>
		public MapPopup? Details
		{
			get => (MapPopup?)GetValue(DetailsProperty);
			set => SetValue(DetailsProperty, value);
		}

		public static readonly DependencyProperty DetailsProperty =
			DependencyProperty.Register(nameof(Details), typeof(MapPopup), typeof(TemporalPaneSelectedDetailsHeading), new PropertyMetadata(null));

		/// <summary>A band's times go in one line.</summary>
		public bool IsShort
		{
			get => (bool)GetValue(IsShortProperty);
			set => SetValue(IsShortProperty, value);
		}

		public static readonly DependencyProperty IsShortProperty =
			DependencyProperty.Register(nameof(IsShort), typeof(bool), typeof(TemporalPaneSelectedDetailsHeading), new PropertyMetadata(false));

		// -- x:Bind helpers --

		public Visibility ShowsBand(MapPopup? details, bool wanted) =>
			details is not null && details.HasBand == wanted ? Visibility.Visible : Visibility.Collapsed;

		public IReadOnlyList<MapPopupBandLine> LinesOf(MapPopup? details, bool isShort) =>
			details is null ? [] : isShort ? [details.ShortBandLine] : details.BandLines;

		public Brush ChipFill(MapPopup? details) => HazardBrush(details?.ChipColor);

		public CornerRadius ChipCorners(MapPopup? details) => new(details is { ChipIsRound: true } ? 6 : 2);

		public Brush BandFill(MapPopup? details) => HazardBrush(details?.BandFill);

		public Brush BandInk(MapPopup? details) => HazardBrush(details?.BandInk);

		// The band's and the chip's colours are DATA (the hazard's, the feature's); none = nothing painted.
		private static Brush HazardBrush(string? hex) =>
			new SolidColorBrush(string.IsNullOrEmpty(hex) ? Colors.Transparent : ColorUtil.FromHex(hex));
	}
}
