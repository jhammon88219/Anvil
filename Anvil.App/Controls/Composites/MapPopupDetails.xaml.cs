using System;
using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// What a <see cref="MapPopup"/> says, minus its header (see the XAML header): shown by the map's card and by the
	/// pane's Selected Details section. A null <see cref="Popup"/> draws nothing.
	/// </summary>
	public sealed partial class MapPopupDetails : UserControl
	{
		public MapPopupDetails()
		{
			InitializeComponent();
		}

		/// <summary>What to say.</summary>
		public MapPopup? Popup
		{
			get => (MapPopup?)GetValue(PopupProperty);
			set => SetValue(PopupProperty, value);
		}

		public static readonly DependencyProperty PopupProperty =
			DependencyProperty.Register(nameof(Popup), typeof(MapPopup), typeof(MapPopupDetails), new PropertyMetadata(null));

		/// <summary>The action button was pressed; the host decides what else happens (the card closes first).</summary>
		public event EventHandler? ActionClicked;

		private void OnActionClick(object sender, RoutedEventArgs e) => ActionClicked?.Invoke(this, EventArgs.Empty);

		public Visibility ShowsFooter(bool hasBody, bool hasSource) => hasBody || hasSource ? Visibility.Visible : Visibility.Collapsed;
	}
}
