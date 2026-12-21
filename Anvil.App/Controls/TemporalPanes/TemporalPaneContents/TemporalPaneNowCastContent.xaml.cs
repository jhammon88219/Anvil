using System;
using System.Globalization;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Anvil.Controls.Primitives;
using Anvil.ViewModels;
using Anvil.Diagnostics;

namespace Anvil.Controls.TemporalPanes.TemporalPaneContents
{
	/// <summary>
	/// The NowCast window body (see the XAML header) - watch boxes, storm-based warnings and today's storm
	/// reports, one section each. Bound to the coordinator <see cref="MapViewModel"/>.
	/// <para>No formatting helpers here: every section is a shared control that owns its own. The code is
	/// the four header select-all clicks, which hand the decision to the VM, and the layer ORDER: the saved
	/// one applied on first load, and a re-order handed back to the VM.</para>
	/// </summary>
	public sealed partial class TemporalPaneNowCastContent : UserControl
	{
		private bool _orderApplied;

		// The header clock. Ticks 4x/s but only WRITES when the shown second changes, so a timer that drifts
		// against the wall clock never skips or doubles a second. Runs only while this body is loaded.
		private readonly DispatcherTimer _clock = new() { Interval = System.TimeSpan.FromMilliseconds(250) };
		private long _shownSecond = -1;

		public TemporalPaneNowCastContent()
		{
			InitializeComponent();
			_clock.Tick += (_, _) => UpdateClock();
			Loaded += (_, _) => { _shownSecond = -1; UpdateClock(); _clock.Start(); };
			Unloaded += (_, _) => _clock.Stop();
			// The Now + Fore order is SHARED: a drag in the ForeCast window (its ghost rows) moves these too.
			Loaded += (_, _) => { if (ViewModel is not null) { ViewModel.LayerOrderChanged += OnLayerOrderChanged; } };
			Unloaded += (_, _) => { if (ViewModel is not null) { ViewModel.LayerOrderChanged -= OnLayerOrderChanged; } };
			// Once: Loaded fires again every time the window re-shows this body, and by then the sections
			// already ARE the order (a re-order is saved as it happens).
			Loaded += (_, _) =>
			{
				if (_orderApplied || ViewModel is null) { return; }
				_orderApplied = true;
				DragMoveLayerExpanderHost.ApplyLayerOrder(ViewModel.LayerOrderFor(TemporalMode.Now));
				DragMoveLayerExpanderHost.PersistExpansion("now", ViewModel.IsSectionExpanded, ViewModel.SetSectionExpanded);
			};
			SizeChanged += (_, _) => FitSelectedDetails();
		}

		// Selected Details grows only until a few layer rows are left; the pane's height and the cards' both move that limit.
		private void OnFixedBlockSizeChanged(object sender, SizeChangedEventArgs e) => FitSelectedDetails();

		private void FitSelectedDetails() =>
			TemporalPaneSelectedDetails.FitTo(ActualHeight, TemporalPaneNowCastFixedBlock.ActualHeight);

		private void OnLayersReordered(object? sender, System.EventArgs e) =>
			ViewModel.SetLayerOrder(TemporalMode.Now, DragMoveLayerExpanderHost.LayerOrder);

		// Re-apply the shared order (a no-op when this window made the change - it is already in that order).
		private void OnLayerOrderChanged(object? sender, TemporalMode mode)
		{
			if (mode == TemporalMode.Now) { DragMoveLayerExpanderHost.ApplyLayerOrder(ViewModel.LayerOrderFor(TemporalMode.Now)); }
		}

		// A ghost row shows only while its box is on and its mode runs (MapViewModel.AreForeCastGhostsShown).
		public Visibility GhostVisibility(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

		// Header select-all boxes. IsChecked is bound ONE-WAY: the CheckBox has already flipped itself by the
		// time Click fires, and the VM's answer (raised through AllShown / ShowRadarLayer) overwrites it.
		private void OnRadarHeaderClick(object sender, RoutedEventArgs e) =>
			ViewModel.Radar.ShowRadarLayer = !ViewModel.Radar.ShowRadarLayer;

		private void OnWarningsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Warnings.ToggleAll();

		private void OnWatchesHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Watches.ToggleAll();

		private void OnStormReportsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.StormReports.ToggleAll();

		private void OnStormCellsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.StormCells.ToggleAll();

		private void OnDiscussionsHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Discussions.ToggleAll();

		private void OnTropicalHeaderClick(object sender, RoutedEventArgs e) => ViewModel.Tropical.ToggleAll();

		// -- Header (the tiles are TemporalPaneNowCastWarningTile; their helpers live there) --

		private void UpdateClock()
		{
			var now = System.DateTimeOffset.Now;
			var second = now.ToUnixTimeSeconds();
			if (second == _shownSecond) { return; }
			_shownSecond = second;

			// The date goes in the header's band (no clock since 2026-12-08). The status colour is bound in XAML
			// (WarningsViewModel.HeaderSquareFill).
			// Full weekday + the date part per Settings -> Units -> Date ("Sunday Nov 16", "Sunday 11/16" ...), in the display zone.
			TemporalPaneHeader.Subtitle = Anvil.Models.UnitFormat.Date(now, "dddd") + " " + Anvil.Models.UnitFormat.DateShort(now);
		}

		/// <summary>The layer list - the MINIMIZED pane's keys are its layers (TemporalPane).</summary>
		internal DragMoveLayerExpanders.DragMoveLayerExpanderHost LayerHost => DragMoveLayerExpanderHost;

		/// <summary>The name row - its < minimizes the pane, and the key column's > stands level with it.</summary>
		internal TemporalPaneHeader HeaderRow => TemporalPaneHeader;

		/// <summary>The coordinator view model; bound from the host.</summary>
		public MapViewModel ViewModel
		{
			get => (MapViewModel)GetValue(ViewModelProperty);
			set => SetValue(ViewModelProperty, value);
		}

		public static readonly DependencyProperty ViewModelProperty =
			DependencyProperty.Register(nameof(ViewModel), typeof(MapViewModel), typeof(TemporalPaneNowCastContent), new PropertyMetadata(null));
	}
}
