using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// The icon that sends a clicked warning's text to the map or back to the pane (see the XAML header). It shows where a click
	/// would send the text and asks for it (<see cref="FlipRequested"/>); the host makes the change.
	/// </summary>
	public sealed partial class DetailsPlaceButton : UserControl
	{
		public DetailsPlaceButton() => InitializeComponent();

		/// <summary>The text is on a card on the map; false = in the pane.</summary>
		public bool IsOnMap
		{
			get => (bool)GetValue(IsOnMapProperty);
			set => SetValue(IsOnMapProperty, value);
		}

		public static readonly DependencyProperty IsOnMapProperty =
			DependencyProperty.Register(nameof(IsOnMap), typeof(bool), typeof(DetailsPlaceButton), new PropertyMetadata(false));

		/// <summary>Clicked: move the text to the other place.</summary>
		public event EventHandler? FlipRequested;

		private void OnClick(object sender, RoutedEventArgs e) => FlipRequested?.Invoke(this, EventArgs.Empty);

		// -- x:Bind helpers --

		// The tooltip, and the name a screen reader says: what a click does.
		public string Hint(bool isOnMap) => isOnMap ? "Show the text in Selected Details" : "Show the text on the map";

		public Visibility Shown(bool isOnMap, bool when) => isOnMap == when ? Visibility.Visible : Visibility.Collapsed;
	}
}
