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
			DependencyProperty.Register(nameof(Popup), typeof(MapPopup), typeof(MapPopupDetails),
				// Another text starts at its top, not where the last one was scrolled to.
				new PropertyMetadata(null, (d, _) => ((MapPopupDetails)d).MapPopupDetailsBodyScroller?.ScrollToTop()));

		/// <summary>True where the host limits the height (the pane's section): the text then scrolls in whatever room it gets,
		/// not at the popup's own BodyMaxHeight.</summary>
		public bool FillsHeight
		{
			get => (bool)GetValue(FillsHeightProperty);
			set => SetValue(FillsHeightProperty, value);
		}

		public static readonly DependencyProperty FillsHeightProperty =
			DependencyProperty.Register(nameof(FillsHeight), typeof(bool), typeof(MapPopupDetails), new PropertyMetadata(false));

		/// <summary>The height of the parts that never scroll (the facts and the action): the least that reads well.</summary>
		public double FixedHeight =>
			MapPopupDetailsFacts.ActualHeight + MapPopupDetailsFacts.Margin.Top + MapPopupDetailsFacts.Margin.Bottom
			+ (Popup is { HasAction: true } ? MapPopupDetailsAction.ActualHeight : 0);

		/// <summary><see cref="FixedHeight"/> may have changed (another popup, or a narrower pane wrapping a fact).</summary>
		public event EventHandler? FixedHeightChanged;

		private void OnFixedPartSizeChanged(object sender, SizeChangedEventArgs e) => FixedHeightChanged?.Invoke(this, EventArgs.Empty);

		// No facts: no gap where they would be. A margin, not a Visibility, so their size still changes and FixedHeightChanged comes.
		public Thickness FactsMargin(bool hasFacts) => hasFacts ? new Thickness(14, 2, 14, 10) : new Thickness(0);

		public Thickness FactsDivider(bool hasFacts) => hasFacts ? new Thickness(0, 1, 0, 0) : new Thickness(0);

		public double BodyLimit(bool fills, double most) => fills ? double.PositiveInfinity : most;

		public Visibility ShowsAction(MapPopup? popup) => popup is { HasAction: true } ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The action button was pressed; the host decides what else happens (the card closes first).</summary>
		public event EventHandler? ActionClicked;

		private void OnActionClick(object sender, RoutedEventArgs e) => ActionClicked?.Invoke(this, EventArgs.Empty);

		public Visibility ShowsFooter(bool hasBody, bool hasSource) => hasBody || hasSource ? Visibility.Visible : Visibility.Collapsed;
	}
}
