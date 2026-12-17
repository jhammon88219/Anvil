using System;
using Anvil.Converters;
using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The card that opens where a map feature was clicked (see the XAML header). Shows <see cref="Popup"/>; its host
	/// places it so the tip, the card's bottom centre, sits on the feature, and closes it on <see cref="CloseRequested"/>.
	/// </summary>
	public sealed partial class MapPopupCard : UserControl
	{
		// A plain card is 300 wide; one with a band (a warning) carries long text and gets 400.
		private const double PlainWidth = 300;
		private const double BandWidth = 400;

		public MapPopupCard()
		{
			InitializeComponent();
		}

		/// <summary>What the card says; null while it is closed.</summary>
		public MapPopup? Popup
		{
			get => (MapPopup?)GetValue(PopupProperty);
			set => SetValue(PopupProperty, value);
		}

		public static readonly DependencyProperty PopupProperty =
			DependencyProperty.Register(nameof(Popup), typeof(MapPopup), typeof(MapPopupCard), new PropertyMetadata(null));

		/// <summary>The close button was pressed.</summary>
		public event EventHandler? CloseRequested;

		/// <summary>The Map | Pane switch was pressed: the DetailsPlace token the text should move to.</summary>
		public event EventHandler<string>? PlaceRequested;

		private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

		// The action closes the card first (what it opens, such as the Timeframe window, takes over), then runs.
		private void OnActionClick(object? sender, EventArgs e)
		{
			var action = Popup?.Action;
			CloseRequested?.Invoke(this, EventArgs.Empty);
			action?.Invoke();
		}

		// The card is only ever on the map, so "Map" is always lit; pressing it again changes nothing.
		private void OnPlaceMapClick(object sender, RoutedEventArgs e) => MapPopupCardPlaceMapButton.IsChecked = true;

		private void OnPlacePaneClick(object sender, RoutedEventArgs e)
		{
			MapPopupCardPlacePaneButton.IsChecked = false;
			PlaceRequested?.Invoke(this, DetailsPlace.Pane);
		}

		// The chip's colour is DATA (the feature's own colour on the map), so it comes from the popup, not a theme.
		public Brush ChipBrush(string? hex) => new SolidColorBrush(ColorUtil.FromHex(hex));

		public CornerRadius ChipCorners(bool round) => new(round ? 6 : 2);

		// The band's fill and ink are DATA too (the hazard's colours); no band = nothing painted.
		public Brush BandBrush(string? hex) =>
			string.IsNullOrEmpty(hex) ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : new SolidColorBrush(ColorUtil.FromHex(hex));

		public double CardWidth(MapPopup? popup) => popup is { HasBand: true } ? BandWidth : PlainWidth;
	}
}
