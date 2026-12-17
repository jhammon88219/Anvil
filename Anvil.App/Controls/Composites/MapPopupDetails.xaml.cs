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

		/// <summary>The height of the facts, which always show; 0 when there are none (a warning).</summary>
		public double FactsHeight => Popup is { HasFacts: true }
			? MapPopupDetailsFacts.ActualHeight + MapPopupDetailsFacts.Margin.Top + MapPopupDetailsFacts.Margin.Bottom
			: 0;

		/// <summary>The height everything takes with nothing scrolled, whatever room there is now.</summary>
		public double FullHeight
		{
			get
			{
				if (Popup is not { } popup) return 0;
				var height = FactsHeight + (popup.HasAction ? MapPopupDetailsAction.ActualHeight : 0);
				if (!popup.HasBody && !popup.HasSource) return height;
				return height + MapPopupDetailsBody.Padding.Top + MapPopupDetailsBody.Padding.Bottom + MapPopupDetailsBody.BorderThickness.Top
					+ MapPopupDetailsBodyRows.RowSpacing
					+ (popup.HasBody ? MapPopupDetailsBodyText.ActualHeight : 0)
					+ (popup.HasSource ? MapPopupDetailsSource.ActualHeight : 0);
			}
		}

		/// <summary><see cref="FactsHeight"/> or <see cref="FullHeight"/> may have changed (another popup, or a narrower pane
		/// wrapping more).</summary>
		public event EventHandler? PartsChanged;

		private void OnPartSizeChanged(object sender, SizeChangedEventArgs e) => PartsChanged?.Invoke(this, EventArgs.Empty);

		// No facts: no gap where they would be. A margin, not a Visibility, so their size still changes and PartsChanged comes.
		public Thickness FactsMargin(bool hasFacts) => hasFacts ? new Thickness(14, 2, 14, 10) : new Thickness(0);

		public Thickness FactsDivider(bool hasFacts) => hasFacts ? new Thickness(0, 1, 0, 0) : new Thickness(0);

		public Visibility ShowsAction(MapPopup? popup) => popup is { HasAction: true } ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The action button was pressed; the host decides what else happens (the card closes first).</summary>
		public event EventHandler? ActionClicked;

		private void OnActionClick(object sender, RoutedEventArgs e) => ActionClicked?.Invoke(this, EventArgs.Empty);

		public Visibility ShowsFooter(bool hasBody, bool hasSource) => hasBody || hasSource ? Visibility.Visible : Visibility.Collapsed;
	}
}
