using System;
using System.ComponentModel;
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
	/// report's text in a dock slot, the title row's icons, and the handle that sizes and shuts it. The map side is
	/// MapOverlayStack's.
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

		/// <summary>This pane's own dock item: where its section is, and its names. Set once by the host.</summary>
		public DockItem? Item
		{
			get => (DockItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(DockItem), typeof(TemporalPaneSelectedDetails), new PropertyMetadata(null));

		private void OnFloatClick(object sender, RoutedEventArgs e) => Item?.Float();

		private void OnHideClick(object sender, RoutedEventArgs e) => Item?.Hide();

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

		// -- WHAT OPENS AND SHUTS IT, besides its handle --

		private void Open()
		{
			if (!_shut) return;
			_shut = false;
			ApplyHeight();
			// Not the height: NowCast's and PastCast's copies both hear a click, and the one off screen may hold an older one.
			if (ViewModel is { } vm) vm.SelectedDetailsCollapsed = false;
		}

		private void OnPaneDetailsArrived(object? sender, EventArgs e) => Open();

		// Sent to the map the section shuts, sent back it opens at the height it had (the view model decides). The place can
		// change on the map card's icon too.
		private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(MapViewModel.AlertDetailsPlace) && ViewModel is { } vm)
			{
				_shut = vm.SelectedDetailsCollapsed;
				ApplyHeight();
			}
			// A pane that comes back may find the shared height changed in the other one meanwhile (panes are never unloaded).
			if (e.PropertyName is nameof(MapViewModel.IsNowPaneShown) or nameof(MapViewModel.IsPastPaneShown)) Restore();
		}

		// -- THE HEIGHT --

		// Floating or hidden, the section takes no room here, and nobody's drag may change what it had.
		private bool IsHere => Item is { IsDocked: true };

		/// <summary>The content's height as it shows now; 0 = shut, or not in the pane.</summary>
		internal double ShownHeight => _shut || !IsHere ? 0 : Math.Max(LeastHeight, Math.Min(_height, _room));

		private void ApplyHeight()
		{
			VisualStateManager.GoToState(this, _shut ? "SelectedDetailsShut" : "SelectedDetailsOpen", false);
			if (!_shut) TemporalPaneSelectedDetailsRoom.Height = Math.Max(LeastHeight, Math.Min(_height, _room));
		}

		// Cuts off what is taller than the content (a band at one line's height), whatever the parts ask for.
		private void OnRoomSizeChanged(object sender, SizeChangedEventArgs e) =>
			TemporalPaneSelectedDetailsRoom.Clip = new RectangleGeometry { Rect = new Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };

		/// <summary>
		/// The pane's host says how much there is (its own height) and how much its fixed block takes (this section in it), on
		/// every size change of either: the content may take all but <paramref name="layersLeast"/>, which is the layer list's
		/// (<see cref="LayerRoom"/>, or nothing while the list floats or is hidden).
		/// </summary>
		internal void FitTo(double paneHeight, double fixedBlockHeight, double layersLeast)
		{
			if (paneHeight <= 0) return;
			var content = _shut || !IsHere ? 0 : TemporalPaneSelectedDetailsRoom.ActualHeight;
			_room = Math.Max(0, paneHeight - (fixedBlockHeight - content) - layersLeast);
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
			if (!IsHere) return;
			_shut = height <= 0;
			if (!_shut) _height = height;
			ApplyHeight();
		}

		/// <summary>The drag is over. A shut section keeps the height from before it, so it opens again at that and not at the
		/// one line it was last seen at.</summary>
		internal void EndResize()
		{
			if (!IsHere) return;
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

	}
}
