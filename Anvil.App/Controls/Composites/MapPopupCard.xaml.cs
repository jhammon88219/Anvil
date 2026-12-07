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

		private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

		// The action closes the card first (what it opens, such as the Timeframe window, takes over), then runs.
		private void OnActionClick(object sender, RoutedEventArgs e)
		{
			var action = Popup?.Action;
			CloseRequested?.Invoke(this, EventArgs.Empty);
			action?.Invoke();
		}

		// The chip's colour is DATA (the feature's own colour on the map), so it comes from the popup, not a theme.
		public Brush ChipBrush(string? hex) => new SolidColorBrush(ColorUtil.FromHex(hex));

		public CornerRadius ChipCorners(bool round) => new(round ? 6 : 2);

		public Visibility ShowsFooter(bool hasBody, bool hasSource) => hasBody || hasSource ? Visibility.Visible : Visibility.Collapsed;
	}
}
