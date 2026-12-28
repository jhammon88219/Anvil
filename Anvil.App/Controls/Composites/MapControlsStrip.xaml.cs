using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Anvil.Models;
using Anvil.ViewModels;
using DragDock;
using DragDock.WinUI;

namespace Anvil.Controls.Composites
{
	/// <summary>
	/// The Map Tools section's view, docked or floating: networks, map layers, fit to view, reset north, markers, location, inspect,
	/// rings / ruler (see the XAML header for the shapes and the rules).
	/// </summary>
	/// <remarks>
	/// History: the bottom chrome's horizontal tier until 2026-11-04 (and before that a notched island over the bar's
	/// pull-tab), then a vertical rail beside the left pane until 2026-12-08, then a tab at the foot of the map until 2026-12-28.
	/// docs/ui-bottom-bar.md keeps the older story. Pane layout and isolation moved to the top menu bar.
	/// </remarks>
	public sealed partial class MapControlsStrip : UserControl
	{
		private DockSlot? _slot;

		public MapControlsStrip()
		{
			InitializeComponent();
			Loaded += (_, _) => Follow(DockSlot.Of(this));
			Unloaded += (_, _) => Follow(null);
		}

		// The section it is in says which shape it has now.
		private void Follow(DockSlot? slot)
		{
			if (_slot is not null) _slot.ShapeChanged -= OnShapeChanged;
			_slot = slot;
			if (slot is null) return;
			slot.ShapeChanged += OnShapeChanged;
			ShowShape();
		}

		private void OnShapeChanged(object? sender, EventArgs e) => ShowShape();

		private void ShowShape()
		{
			var shape = _slot?.Shape ?? DockShape.Section;
			IsColumn = shape == DockShape.Column;
			VisualStateManager.GoToState(this, shape switch
			{
				DockShape.Strip => "MapToolsStrip",
				DockShape.Column => "MapToolsColumn",
				_ => "MapToolsSection",
			}, false);
		}

		/// <summary>The tools are one under the other, so the lists open to the side.</summary>
		public bool IsColumn
		{
			get => (bool)GetValue(IsColumnProperty);
			private set => SetValue(IsColumnProperty, value);
		}

		public static readonly DependencyProperty IsColumnProperty =
			DependencyProperty.Register(nameof(IsColumn), typeof(bool), typeof(MapControlsStrip), new PropertyMetadata(false));

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(MapControlsStrip), new PropertyMetadata(null));

		// ===== The PastCast loading screen's lock (RadarViewModel.AreControlsLocked) =====
		// EVERY tool on this tier greys while it is up (Location and the marker viewer too - the user's call 2026-10-04);
		// the site picker is already off in PastCast.
		public bool Free(bool locked) => !locked;
		public bool FreeAnd(bool enabled, bool locked) => enabled && !locked;

		// (The old horizontal tier's side-section alignment, AlignToWindowEdges and its dot spacer, is GONE: the row is
		// centred in the tab by layout alone.)

		// Reset north - animate bearing + pitch back to 0. Fire-and-forget through IMapService, the same
		// seam the Settings window's Map tab uses.
		private void OnResetNorthClick(object sender, RoutedEventArgs e) =>
			_ = ViewModel?.ResetOrientationAsync();

		// Fit to view - frame the effective region (isolated state, else CONUS).
		private void OnFitToViewClick(object sender, RoutedEventArgs e) =>
			_ = ViewModel?.FitToViewAsync();

		// ===== Map (the basemap key + its flyout) =====
		// The tooltip speaks for the CLICK, like the site-markers toggle.
		public string MapShownTooltip(bool shown) => shown ? "Hide the map (blank background)" : "Show the map";

		public Visibility HiddenNoteVisibility(bool shown) => shown ? Visibility.Collapsed : Visibility.Visible;

		// The layer flyout's TREE rows (static: called from the row DataTemplates). The chevron shows only on an
		// expander and turns like DragMoveLayerExpander's (E76C right -> down); the leaves show while it is open.
		public static Visibility VisibleIf(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

		public static double ChevronAngle(bool expanded) => expanded ? 90 : 0;

		// (Pane layout moved to the top menu bar, Radar, Pane Mode - Primitives/PaneModeComboBox.)

		// Location (moved here from the bar). The transient locate status WINS in the tooltip: there is nowhere
		// else a failed fix ("Location unavailable") would show - the toggle would simply spring back up.
		public string LocationTooltip(bool hasMarker, string status) =>
			status.Length > 0 ? status
			: hasMarker ? "Remove your location marker"
			: "Drop a marker at your location";

		// Important: Re-assert IsChecked AFTER the await: the click already flipped the toggle optimistically, and the
		// resolve can fail without changing any view-model property, so nothing would pull it back down.
		private async void OnToggleUserLocation(object sender, RoutedEventArgs e)
		{
			if (ViewModel is not { } vm)
			{
				return;
			}
			await vm.Markers.ToggleUserLocationAsync();
			LocationToggle.IsChecked = vm.Markers.HasUserLocationMarker;
		}
	}
}
