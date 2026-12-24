using System;
using Anvil.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// What a <see cref="MapPopup"/> says, minus its header (see the XAML header): shown by the
	/// Selected Details section. A null <see cref="Popup"/> draws nothing.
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
			DependencyProperty.Register(nameof(Popup), typeof(MapPopup), typeof(MapPopupDetails),
				// Another text starts at its top, not where the last one was scrolled to.
				new PropertyMetadata(null, (d, _) => ((MapPopupDetails)d).MapPopupDetailsBodyScroller?.ScrollToTop()));

		// No facts: no gap where they would be.
		public Thickness FactsMargin(bool hasFacts) => hasFacts ? new Thickness(14, 2, 14, 10) : new Thickness(0);

		public Thickness FactsDivider(bool hasFacts) => hasFacts ? new Thickness(0, 1, 0, 0) : new Thickness(0);

		public Visibility ShowsAction(MapPopup? popup) => popup is { HasAction: true } ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The action button was pressed; the host runs it.</summary>
		public event EventHandler? ActionClicked;

		private void OnActionClick(object sender, RoutedEventArgs e) => ActionClicked?.Invoke(this, EventArgs.Empty);

		public Visibility ShowsFooter(bool hasBody, bool hasSource) => hasBody || hasSource ? Visibility.Visible : Visibility.Collapsed;
	}
}
