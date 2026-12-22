using System;
using System.ComponentModel;
using Anvil.Converters;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using DragDock;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Anvil.Controls.TemporalPanes
{
	/// <summary>
	/// The Selected Details section of the NowCast and PastCast panes (see the XAML header): the clicked warning's or storm
	/// report's text, the Map | Pane toggle, and the handle that sizes and shuts it. The map side is MapOverlayStack's.
	/// </summary>
	public sealed partial class TemporalPaneSelectedDetails : UserControl
	{
		/// <summary>The smallest the content gets before it shuts: one line, the band's title row.</summary>
		internal const double LeastHeight = 30;

		/// <summary>What always stays for the layer list under the fixed sections: three closed rows and their gaps.</summary>
		internal const double LayerRoom = 120;

		// The content's height as the user left it. Kept while the section is shut and while the pane has less room.
		private double _height = AppSettings.SelectedDetailsDefaultHeight;
		private double _room = double.PositiveInfinity;
		private bool _shut;

		// Where a drag began. The saved height is not always the one showing (the pane may be short, the section shut).
		private double _shownAtDragStart;
		private double _heightAtDragStart;

		public TemporalPaneSelectedDetails()
		{
			InitializeComponent();
			ApplyHeight();
			// Every load, not once: the other pane may have changed the shared height since.
			Loaded += (_, _) => Restore();
		}

		public MapViewModel? ViewModel
		{
			get => (MapViewModel?)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneSelectedDetails),
				new PropertyMetadata(null, OnViewModelChanged));

		/// <summary>The mode this copy belongs to, shown before the title ("NowCast"). Set once by the host.</summary>
		public string Group
		{
			get => (string)GetValue(GroupProperty);
			set => SetValue(GroupProperty, value);
		}

		public static readonly DependencyProperty GroupProperty =
			DependencyProperty.Register(nameof(Group), typeof(string), typeof(TemporalPaneSelectedDetails), new PropertyMetadata(""));

		private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var control = (TemporalPaneSelectedDetails)d;
			if (e.OldValue is MapViewModel old)
			{
				old.PaneDetailsArrived -= control.OnPaneDetailsArrived;
				old.PropertyChanged -= control.OnViewModelPropertyChanged;
			}
			if (e.NewValue is MapViewModel vm)
			{
				vm.PaneDetailsArrived += control.OnPaneDetailsArrived;
				vm.PropertyChanged += control.OnViewModelPropertyChanged;
				control.Restore();
			}
		}

		private void Restore()
		{
			if (ViewModel is not { } vm) return;
			_height = Math.Max(LeastHeight, vm.SelectedDetailsHeight);
			_shut = vm.SelectedDetailsCollapsed;
			ApplyHeight();
		}

		// -- WHAT OPENS A SHUT SECTION, besides its handle --

		private void Open()
		{
			if (!_shut) return;
			_shut = false;
			ApplyHeight();
			// Not the height: NowCast's and PastCast's copies both hear a click, and the one off screen may hold an older one.
			if (ViewModel is { } vm) vm.SelectedDetailsCollapsed = false;
		}

		private void OnPaneDetailsArrived(object? sender, EventArgs e) => Open();

		// The place can change on the map card's toggle too.
		private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(MapViewModel.AlertDetailsPlace) && ViewModel is { IsDetailsInPane: true }) Open();
		}

		private void OnPlaceFlipRequested(object? sender, EventArgs e)
		{
			if (ViewModel is { } vm) vm.AlertDetailsPlace = vm.IsDetailsOnMap ? DetailsPlace.Pane : DetailsPlace.Map;
		}

		// The action ("Load radar here" on a storm report) just runs: the section stays where it is.
		private void OnActionClicked(object? sender, EventArgs e) => ViewModel?.PaneDetails?.Action?.Invoke();

		// -- THE HEIGHT --

		/// <summary>The content's height as it shows now; 0 = shut.</summary>
		internal double ShownHeight => _shut ? 0 : Math.Max(LeastHeight, Math.Min(_height, _room));

		private void ApplyHeight()
		{
			VisualStateManager.GoToState(this, _shut ? "SelectedDetailsShut" : "SelectedDetailsOpen", false);
			if (!_shut) TemporalPaneSelectedDetailsContent.Height = ShownHeight;
		}

		// Cuts off what is taller than the content (a band at one line's height), whatever the parts ask for.
		private void OnContentSizeChanged(object sender, SizeChangedEventArgs e) =>
			TemporalPaneSelectedDetailsContent.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

		/// <summary>
		/// The pane's host says how much there is (its own height) and how much its fixed block takes (this section in it), on
		/// every size change of either: the content may take all but <see cref="LayerRoom"/>, which is the layer list's.
		/// </summary>
		internal void FitTo(double paneHeight, double fixedBlockHeight)
		{
			if (paneHeight <= 0) return;
			var content = _shut ? 0 : TemporalPaneSelectedDetailsContent.ActualHeight;
			_room = Math.Max(0, paneHeight - (fixedBlockHeight - content) - LayerRoom);
			ApplyHeight();
		}

		// -- THE DRAG: this section's own handle, or the one above it (TemporalPaneNowCastContent) making it give or take --

		/// <summary>A drag that will change this section begins.</summary>
		internal void BeginResize()
		{
			_shownAtDragStart = ShownHeight;
			_heightAtDragStart = _height;
		}

		/// <summary>The content's height during a drag; 0 = shut. Saved by <see cref="EndResize"/>, never per move.</summary>
		internal void ResizeTo(double height)
		{
			_shut = height <= 0;
			if (!_shut) _height = height;
			ApplyHeight();
		}

		/// <summary>The drag is over. A shut section keeps the height from before it, so it opens again at that and not at the
		/// one line it was last seen at.</summary>
		internal void EndResize()
		{
			if (_shut) _height = _heightAtDragStart;
			SaveHeight();
		}

		private void SaveHeight()
		{
			if (ViewModel is not { } vm) return;
			vm.SelectedDetailsHeight = _height;
			vm.SelectedDetailsCollapsed = _shut;
		}

		private void OnSplitterDragStarted(object? sender, EventArgs e) => BeginResize();

		// The room is the pane's: what is under the handle is the layer list, and it gives all but its least.
		private void OnSplitterDragDelta(object? sender, double moved) =>
			ResizeTo(DockSplit.Stop(_shownAtDragStart + moved, LeastHeight, _room));

		private void OnSplitterDragEnded(object? sender, EventArgs e) => EndResize();

		// -- x:Bind helpers: what shows for the details (null while nothing is selected, or the text is on the map) --

		public bool IsSelected(ClickedDetails? clicked) => clicked is not null;

		public string HintText(ClickedDetails? clicked) =>
			clicked is null ? "Click a warning, watch or storm report on the map" : "Showing on the map";

		public string TitleText(MapPopup? details) => details?.Title ?? "";

		public Visibility ShowsHint(MapPopup? details) => Shown(details is null);

		public Visibility ShowsText(MapPopup? details) => Shown(details is not null);

		public Visibility ShowsHazardBand(MapPopup? details) => Shown(details is { HasBand: true });

		public Visibility ShowsPlainBand(MapPopup? details) => Shown(details is { HasBand: false });

		private static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		public Brush BandFill(MapPopup? details) => HazardBrush(details?.BandFill);

		public Brush BandInk(MapPopup? details) => HazardBrush(details?.BandInk);

		// The band's colours are DATA (the hazard's); no band = nothing painted.
		private static Brush HazardBrush(string? hex) =>
			new SolidColorBrush(string.IsNullOrEmpty(hex) ? Microsoft.UI.Colors.Transparent : ColorUtil.FromHex(hex));
	}
}
