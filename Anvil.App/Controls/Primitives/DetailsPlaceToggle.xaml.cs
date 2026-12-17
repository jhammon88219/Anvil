using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Primitives
{
	/// <summary>
	/// The Map | Pane toggle (see the XAML header): lights the place the clicked text is in (<see cref="IsOnMap"/>) and asks for
	/// the other one on a click (<see cref="FlipRequested"/>). The host makes the change; this never flips itself.
	/// </summary>
	public sealed partial class DetailsPlaceToggle : UserControl
	{
		public DetailsPlaceToggle()
		{
			InitializeComponent();
			ShowPlace();
			IsEnabledChanged += (_, _) => ShowPlace();
			// Important: no IsEnabledChanged comes while the control is not on screen (bugs.md S44), and the Selected Details section
			// switches this off before it first is, so the look is brought up to date here too.
			Loaded += (_, _) => ShowPlace();
		}

		/// <summary>The text is on a card on the map; false = in the pane.</summary>
		public bool IsOnMap
		{
			get => (bool)GetValue(IsOnMapProperty);
			set => SetValue(IsOnMapProperty, value);
		}

		public static readonly DependencyProperty IsOnMapProperty =
			DependencyProperty.Register(nameof(IsOnMap), typeof(bool), typeof(DetailsPlaceToggle),
				new PropertyMetadata(false, (d, _) => ((DetailsPlaceToggle)d).ShowPlace()));

		/// <summary>The toggle was clicked: move the text to the place that is not lit.</summary>
		public event EventHandler? FlipRequested;

		private void OnClick(object sender, RoutedEventArgs e) => FlipRequested?.Invoke(this, EventArgs.Empty);

		private void ShowPlace() => VisualStateManager.GoToState(this,
			!IsEnabled ? "DetailsPlaceToggleOff" : IsOnMap ? "DetailsPlaceToggleOnMap" : "DetailsPlaceToggleInPane", false);

		// The tooltip, and the name a screen reader says: what a click does.
		public string Hint(bool isOnMap) => isOnMap ? "Show this text in the pane" : "Show this text on the map";
	}
}
