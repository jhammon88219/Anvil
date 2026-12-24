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
		private void OnActionClicked(object? sender, EventArgs e) => ViewModel?.ClickedDetails?.Action?.Invoke();

		// -- x:Bind helpers. Not called when the details become null, so none of them may be what hides the text: see the XAML. --

		public string TitleText(MapPopup? details) => details?.Title ?? "";

		public Visibility ShowsHint(bool hasText) => Shown(!hasText);

		public Visibility ShowsHazardBand(MapPopup? details) => Shown(details is { HasBand: true });

		public Visibility ShowsPlainBand(MapPopup? details) => Shown(details is { HasBand: false });

		public Brush ChipFill(MapPopup? details) => HazardBrush(details?.ChipColor);

		public CornerRadius ChipCorners(MapPopup? details) => new(details is { ChipIsRound: true } ? 6 : 2);

		private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		public Brush BandFill(MapPopup? details) => HazardBrush(details?.BandFill);

		public Brush BandInk(MapPopup? details) => HazardBrush(details?.BandInk);

		// The band's and the chip's colours are DATA (the hazard's, the feature's); none = nothing painted.
		private static Brush HazardBrush(string? hex) =>
			new SolidColorBrush(string.IsNullOrEmpty(hex) ? Microsoft.UI.Colors.Transparent : ColorUtil.FromHex(hex));
	}
}
