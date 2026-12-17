using System;
using Anvil.Converters;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The Selected Details section of the NowCast and PastCast panes (see the XAML header): the clicked warning's or storm
	/// report's text, with the Map | Pane switch. It reads <see cref="ViewModel"/> and sets its place; the map side is MapOverlayStack's.
	/// </summary>
	public sealed partial class TemporalPaneSelectedDetails : UserControl
	{
		public TemporalPaneSelectedDetails()
		{
			InitializeComponent();
		}

		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneSelectedDetails),
				new PropertyMetadata(null, OnViewModelChanged));

		/// <summary>Whether the body shows. A click on the header toggles it; a new click on the map opens it.</summary>
		public bool IsOpen
		{
			get => (bool)GetValue(IsOpenProperty);
			set => SetValue(IsOpenProperty, value);
		}

		public static readonly DependencyProperty IsOpenProperty =
			DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(TemporalPaneSelectedDetails), new PropertyMetadata(true));

		private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var control = (TemporalPaneSelectedDetails)d;
			if (e.OldValue is MapViewModel old) old.PaneDetailsArrived -= control.OnPaneDetailsArrived;
			if (e.NewValue is MapViewModel vm) vm.PaneDetailsArrived += control.OnPaneDetailsArrived;
		}

		private void OnPaneDetailsArrived(object? sender, EventArgs e) => IsOpen = true;

		private void OnHeaderClick(object sender, RoutedEventArgs e) => IsOpen = !IsOpen;

		// A ToggleButton flips itself when pressed; the view model's value is the truth, so put it back after setting it.
		private void OnPlaceMapClick(object sender, RoutedEventArgs e) => SetPlace(DetailsPlace.Map);

		private void OnPlacePaneClick(object sender, RoutedEventArgs e) => SetPlace(DetailsPlace.Pane);

		private void SetPlace(string place)
		{
			if (ViewModel is not { } vm) return;
			vm.AlertDetailsPlace = place;
			TemporalPaneSelectedDetailsPlaceMapButton.IsChecked = vm.IsDetailsOnMap;
			TemporalPaneSelectedDetailsPlacePaneButton.IsChecked = vm.IsDetailsInPane;
		}

		// The action ("Load radar here" on a storm report) just runs: the section stays where it is.
		private void OnActionClicked(object? sender, EventArgs e) => ViewModel?.PaneDetails?.Action?.Invoke();

		public string ChevronGlyph(bool open) => open ? "" : "";

		public Visibility ShowsDetails(MapPopup? details) => details is null ? Visibility.Collapsed : Visibility.Visible;

		public Visibility ShowsHint(MapPopup? details) => details is null ? Visibility.Visible : Visibility.Collapsed;

		public string HintText(MapPopup? details, bool onMap) =>
			details is not null ? "" : onMap
				? "The clicked warning or report shows on the map. Press Pane to read it here."
				: "Click a warning or a storm report on the map.";

		// The band's fill and ink are DATA (the hazard's colours); no band = nothing painted.
		public Brush BandBrush(string? hex) =>
			string.IsNullOrEmpty(hex) ? new SolidColorBrush(Microsoft.UI.Colors.Transparent) : new SolidColorBrush(ColorUtil.FromHex(hex));
	}
}
