using System;
using Anvil.Converters;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>What the Selected Details section shows, docked or floating (see the XAML header).</summary>
	public sealed partial class TemporalPaneSelectedDetailsContent : UserControl
	{
		public TemporalPaneSelectedDetailsContent() => InitializeComponent();

		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneSelectedDetailsContent),
				new PropertyMetadata(null));

		// The action ("Load radar here" on a storm report) just runs: the section stays where it is.
		private void OnActionClicked(object? sender, EventArgs e) => ViewModel?.PaneDetails?.Action?.Invoke();

		// -- x:Bind helpers: what shows for the details (null while nothing is selected, or the text is on the map) --

		public string HintText(ClickedDetails? clicked, bool isOnMap) =>
			clicked is not null ? "Showing on the map"
			: isOnMap ? "Set to the map: a warning, watch or storm report you click opens there"
			: "Click a warning, watch or storm report on the map to read it here";

		public string TitleText(MapPopup? details) => details?.Title ?? "";

		public Visibility ShowsHint(MapPopup? details) => Shown(details is null);

		public Visibility ShowsText(MapPopup? details) => Shown(details is not null);

		public Visibility ShowsHazardBand(MapPopup? details) => Shown(details is { HasBand: true });

		public Visibility ShowsPlainBand(MapPopup? details) => Shown(details is { HasBand: false });

		private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		public Brush BandFill(MapPopup? details) => HazardBrush(details?.BandFill);

		public Brush BandInk(MapPopup? details) => HazardBrush(details?.BandInk);

		// The band's colours are DATA (the hazard's); no band = nothing painted.
		private static Brush HazardBrush(string? hex) =>
			new SolidColorBrush(string.IsNullOrEmpty(hex) ? Microsoft.UI.Colors.Transparent : ColorUtil.FromHex(hex));
	}
}
