using Anvil.Converters;
using Anvil.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>What is selected, in one line (see the XAML header).</summary>
	public sealed partial class TemporalPaneSelectedDetailsLine : UserControl
	{
		public TemporalPaneSelectedDetailsLine()
		{
			InitializeComponent();
			Loaded += (_, _) => ShowBand(); // a visual state only applies once the control is in the tree
		}

		/// <summary>What is selected.</summary>
		public MapPopup? Details
		{
			get => (MapPopup?)GetValue(DetailsProperty);
			set => SetValue(DetailsProperty, value);
		}

		public static readonly DependencyProperty DetailsProperty =
			DependencyProperty.Register(nameof(Details), typeof(MapPopup), typeof(TemporalPaneSelectedDetailsLine),
				new PropertyMetadata(null, (d, _) => ((TemporalPaneSelectedDetailsLine)d).ShowBand()));

		/// <summary>There is room for the rest of the heading, and for some of the text.</summary>
		public bool IsWide
		{
			get => (bool)GetValue(IsWideProperty);
			set => SetValue(IsWideProperty, value);
		}

		public static readonly DependencyProperty IsWideProperty =
			DependencyProperty.Register(nameof(IsWide), typeof(bool), typeof(TemporalPaneSelectedDetailsLine), new PropertyMetadata(false));

		private void ShowBand() => VisualStateManager.GoToState(this, Details is { HasBand: true } ? "Hazard" : "Plain", false);

		// -- x:Bind helpers. The colours are DATA: the hazard's, the feature's. --

		public Visibility Shown(bool value, bool wanted) => value == wanted ? Visibility.Visible : Visibility.Collapsed;

		public Visibility ShowsBand(MapPopup? details) => Shown(details is { HasBand: true }, true);

		public Visibility ShowsChip(MapPopup? details) => Shown(details is { HasBand: false }, true);

		public Color InkColor(MapPopup? details) => ColorOf(details?.BandInk);

		public Color BandColor(MapPopup? details) => ColorOf(details?.BandFill);

		public Brush ChipFill(MapPopup? details) => new SolidColorBrush(ColorOf(details?.ChipColor));

		public CornerRadius ChipCorners(MapPopup? details) => new(details is { ChipIsRound: true } ? 6 : 2);

		// Clear of the bright edge, or of the chip.
		public Thickness TextMargin(MapPopup? details) => new(details is { HasBand: true } ? 13 : 30, 0, 10, 0);

		// A band's times are short, so the text gets the rest. Other facts can be long: they and the text are one run, cut off at the end.
		public GridLength FactsWidth(MapPopup? details) => details is { HasBand: true } ? GridLength.Auto : new GridLength(1, GridUnitType.Star);

		public GridLength BodyWidth(MapPopup? details) => details is { HasBand: true } ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

		public string FactsText(MapPopup? details) => details switch
		{
			null => "",
			{ HasBand: false, HasBody: true, WideFacts.Length: > 0 } => details.WideFacts + "     " + details.WideBody,
			{ HasBand: false, HasBody: true } => details.WideBody,
			_ => details.WideFacts,
		};

		private static Color ColorOf(string? hex) => string.IsNullOrEmpty(hex) ? Colors.Transparent : ColorUtil.FromHex(hex);
	}
}
