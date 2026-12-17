// ===== EVERY OVERLAY ON THE NATIVE MAP, IN DRAW ORDER =====
//
// The stack builds the map's style and answers its clicks:
//
// STYLE: the basemap theme, with the UnderBoundaries overlays (the model field's image, then the radar) put in just under
// its first boundary layer, as model-field.js and radar.js do; then every Top overlay's layers appended, bottom to top:
//
//   tropical zones, SPC outlook, discussions, alerts, damage surveys, storm cells, range rings and ruler, county names,
//   the state isolation (hover, mask, outline: they cover everything below), storm report dots, radar-site keys
//
// CLICKS: one handler for the whole map, so the overlays cannot race. Overlays are asked TOP FIRST, which is also
// MapLibre's yield order for Anvil's marks (the smallest mark sits highest):
//
//   radar-site key, storm report dot, storm cell, damage survey mark, meso discussion area, tropical zone, nothing
//
// The first overlay that answers wins; a click nobody answers closes an open card, as MapLibre's closeOnClick does. The
// state isolation's click is apart (Map/MapOverlays/MapOverlayStates.cs): it only acts while armed.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.WinUI;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map
{
	/// <summary>Every overlay on the native map in draw order: builds the style and answers clicks. See the file header.</summary>
	public sealed class MapOverlayStack
	{
		private readonly NativeMapHost _host;
		private readonly MapViewModel _viewModel;
		private readonly ILogger _logger;
		private readonly List<MapOverlay> _overlays;

		/// <param name="overlays">Bottom to top.</param>
		public MapOverlayStack(NativeMapHost host, MapViewModel viewModel, ILogger logger, IEnumerable<MapOverlay> overlays)
		{
			_host = host;
			_viewModel = viewModel;
			_logger = logger;
			_overlays = overlays.ToList();
			foreach (var overlay in _overlays)
				overlay.Changed += (_, _) => Changed?.Invoke(this, EventArgs.Empty);

			// WHERE A CLICKED ALERT'S TEXT SHOWS: the card's switch and the pane's both set the view model's place; either
			// way the text then moves, so the one place that moves it is here.
			host.PopupPlaceRequested += (_, place) =>
			{
				// The open card may not have come from a click (a Storm Reports list row opens one): take it as the details.
				if (host.OpenPopup is { CanDock: true } open)
					viewModel.ShowDetails(new ClickedDetails(open, host.OpenPopupAt.Longitude, host.OpenPopupAt.Latitude, host.OpenPopupPane));
				if (place == DetailsPlace.Pane) viewModel.OpenDetailsPane();
				viewModel.AlertDetailsPlace = place;
				// The place may already be the pane (the card was up because the pane was minimized): no change is raised then.
				ShowDetailsWhereChosen();
			};
			viewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapViewModel.AlertDetailsPlace)) ShowDetailsWhereChosen();
			};
		}

		/// <summary>Raised when any overlay's layers changed: the map's style must be rebuilt.</summary>
		public event EventHandler? Changed;

		/// <summary>
		/// Which overlay added each overlay layer in the last composed style, by layer id: the overlay's class name without
		/// "MapOverlay" ("States", "Alerts"). Basemap layers are not in it. Read by the Debug-only Map Tuner to group layers.
		/// </summary>
		public IReadOnlyDictionary<string, string> LayerOwners => _layerOwners;

		private Dictionary<string, string> _layerOwners = new();

		/// <summary>
		/// True while the Debug-only Map Tuner is picking on the map: clicks then go to the tuner, not to the overlays,
		/// so no card opens.
		/// </summary>
		public bool ClicksPaused { get; set; }

		/// <summary>The map's whole style: the theme with every overlay's layers in their places.</summary>
		public NativeMapStyle ComposeStyle(NativeMapStyle theme)
		{
			var owners = new Dictionary<string, string>();
			List<StyleLayer> LayersOf(MapOverlay overlay, NativeMapStyle basemap)
			{
				var layers = overlay.Layers(basemap).ToList();
				var name = overlay.GetType().Name.Replace("MapOverlay", "", StringComparison.Ordinal);
				foreach (var layer in layers) owners[layer.Id] = name;
				return layers;
			}

			var basemapLayers = theme.Layers.ToList();
			var boundaries = basemapLayers.FindIndex(l => l.Id.StartsWith("boundaries", StringComparison.Ordinal));
			var under = _overlays.Where(o => o.Zone == MapOverlayZone.UnderBoundaries).ToList();
			basemapLayers.InsertRange(boundaries < 0 ? basemapLayers.Count : boundaries,
				under.SelectMany(o => LayersOf(o, theme)).ToList());
			var basemap = new NativeMapStyle(theme.Name, basemapLayers);

			var top = _overlays.Where(o => o.Zone == MapOverlayZone.Top).SelectMany(o => LayersOf(o, basemap)).ToList();
			_layerOwners = owners;
			return new NativeMapStyle(basemap.Name, basemap.Layers.Concat(top));
		}

		// From MainWindow's view Loaded / Unloaded: every overlay, bottom to top, then the click handler.
		public async Task StartAsync(NativeMapView view)
		{
			foreach (var overlay in _overlays)
				await overlay.StartAsync(view);
			view.MapClicked += OnMapClicked;
		}

		public void Stop(NativeMapView view)
		{
			view.MapClicked -= OnMapClicked;
			foreach (var overlay in _overlays)
				overlay.Stop(view);
		}

		// The last clicked alert or report, on the map as a card or in the pane (it shows itself there: the view model's
		// PaneDetails). A card that was open comes down when the text is the pane's. With that pane minimized or hidden the
		// card opens after all, so a click never goes nowhere.
		private void ShowDetailsWhereChosen()
		{
			if (_viewModel.ClickedDetails is not { } details) return;
			if (_viewModel.IsDetailsInPane && _viewModel.CanPaneShowDetails)
				_host.ClosePopup();
			else
				_host.ShowPopup(new GeoPoint(details.Longitude, details.Latitude), details.Popup, details.Pane);
		}

		// The fetched text came in: it replaces what was shown meanwhile, on the card only while that card is still open (one
		// the user closed stays closed).
		private void CompleteDetails(MapPopup shown, MapPopup complete)
		{
			_viewModel.CompleteDetails(shown, complete);
			if (ReferenceEquals(_host.OpenPopup, shown))
				_host.ShowPopup(_host.OpenPopupAt, complete, _host.OpenPopupPane);
		}

		private async void OnMapClicked(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view || ClicksPaused) return;
			try
			{
				var topFirst = Enumerable.Reverse(_overlays).ToList();
				if (topFirst.Any(o => o.ClickBeforeQuery(view, e))) return;

				var hits = await view.QueryFeaturesAsync(e.Position);
				if (!ReferenceEquals(_host.View, view)) return;

				var answer = topFirst.Select(o => o.Click(hits)).FirstOrDefault(a => a != null);
				// The card opens in the pane that was clicked.
				if (answer?.Popup is { CanDock: true } dockable)
				{
					// A warning or a storm report: the text goes where the user chose, the map's card or the pane's section.
					var at = answer.At ?? e.Location;
					_viewModel.ShowDetails(new ClickedDetails(dockable, at.Longitude, at.Latitude, e.Pane));
					ShowDetailsWhereChosen();
					if (answer.Complete is { } complete) CompleteDetails(dockable, await complete);
				}
				else if (answer?.Popup is { } popup)
					_host.ShowPopup(answer.At ?? e.Location, popup, e.Pane);
				else
					_host.ClosePopup();
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps click failed");
			}
		}
	}
}
