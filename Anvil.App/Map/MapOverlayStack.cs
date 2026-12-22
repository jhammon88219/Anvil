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
//   radar-site key, storm report dot, storm cell, damage survey mark, warning, meso discussion area, watch, tropical zone, nothing
//
// (Watches are the warnings' overlay, above the discussions': it passes on a watch click that is also on a discussion.)
// The first overlay that answers wins; a click nobody answers closes an open card, as MapLibre's closeOnClick does, and
// selects nothing. The state isolation's click is apart (Map/MapOverlays/MapOverlayStates.cs): it only acts while armed.
//
// HOVER: one query for the whole map as the pointer moves, of the overlays' sources only (never the basemap's), asked TOP
// FIRST like a click, so what lights up is exactly what a click would open. One query at a time: moves that arrive meanwhile
// keep only the latest. THE HAND CURSOR is decided here: it shows while any overlay is hovered (IsHovering), including the
// radar-site keys and an armed state, which follow the pointer themselves.
//
// SELECTED is never stored: it is whatever the text ON SCREEN is about (MapPopup.Mark), the open card's, else the pane's.
// So it goes by itself when the card is closed, and it stays while the pane shows the text. A card the user dragged away has a
// line to the selected outline (NativeMapHost draws it); it asks for that outline again whenever an overlay changes.
// A mesoscale discussion is the exception: it is read in its own window, so its selection is Discussions.Selected. A click on
// the empty map puts that away too, unless the window is open (it would go blank).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Features;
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

		// The same, top to bottom: the order clicks and hovers are asked in.
		private readonly List<MapOverlay> _topFirst;
		private readonly HashSet<string> _hoverSources;

		/// <param name="overlays">Bottom to top.</param>
		public MapOverlayStack(NativeMapHost host, MapViewModel viewModel, ILogger logger, IEnumerable<MapOverlay> overlays)
		{
			_host = host;
			_viewModel = viewModel;
			_logger = logger;
			_overlays = overlays.ToList();
			_topFirst = Enumerable.Reverse(_overlays).ToList();
			_hoverSources = _overlays.SelectMany(o => o.HoverSources).ToHashSet();
			foreach (var overlay in _overlays)
			{
				overlay.Changed += (_, _) =>
				{
					Changed?.Invoke(this, EventArgs.Empty);
					host.RefreshPopupOutline();
				};
				overlay.HoverChanged += (_, _) =>
				{
					if (host.View is { } view) view.ShowsHandCursor = _overlays.Any(o => o.IsHovering);
				};
				overlay.DetailsRequested += (_, details) =>
				{
					viewModel.ShowDetails(details);
					ShowDetailsWhereChosen(isFlying: true);
				};
			}

			// The card's size is remembered; the pane's section keeps its own.
			host.PopupSize = viewModel.SelectedDetailsCardSize;
			host.PopupResized += (_, _) => viewModel.SelectedDetailsCardSize = host.PopupSize;
			// Closed by the user: what it was about is not selected any more. A survey's or a cell's card selects nothing.
			host.PopupDismissed += (_, popup) =>
			{
				if (popup.CanDock) viewModel.ClearDetails();
			};
			host.PopupChanged += (_, _) => UpdateSelected();
			// A card with no mark (a damage survey's) is about its point; what is selected then is the pane's warning, not its own.
			host.PopupOutline = () => host.OpenPopup?.Mark is null
				? null
				: _overlays.Select(o => o.SelectedOutline).FirstOrDefault(o => o is not null);

			// WHERE A CLICKED ALERT'S TEXT SHOWS: the card's switch and the pane's both set the view model's place; either
			// way the text then moves, so the one place that moves it is here.
			host.PopupPlaceRequested += (_, place) =>
			{
				if (place == DetailsPlace.Pane) viewModel.OpenDetailsPane();
				viewModel.AlertDetailsPlace = place;
				// The place may already be the pane (the card was up because the pane was minimized): no change is raised then.
				ShowDetailsWhereChosen();
			};
			viewModel.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapViewModel.AlertDetailsPlace))
				{
					ShowDetailsWhereChosen();
					_logger.LogInformation("Details place: {Place}, selected {Title}, section on screen {OnScreen}, card open {CardOpen}",
						viewModel.AlertDetailsPlace, viewModel.ClickedDetails?.Popup.Title ?? "nothing",
						viewModel.CanPaneShowDetails, host.OpenPopup is not null);
				}
				// Forgotten (PastCast cleared, another timeframe or mode): its card goes too.
				if (e.PropertyName == nameof(MapViewModel.ClickedDetails) && viewModel.ClickedDetails is null
					&& host.OpenPopup is { CanDock: true })
					host.ClosePopup();
				// The section was shown, hidden or floated: a card that stood in for it comes down.
				if (e.PropertyName == nameof(MapViewModel.IsSelectedDetailsVisible) && host.OpenPopup is { CanDock: true }
					&& viewModel is { IsDetailsInPane: true, CanPaneShowDetails: true })
					ShowDetailsWhereChosen();
				// Everything that can bring the pane's text on screen or take it off.
				if (e.PropertyName is nameof(MapViewModel.PaneDetails) or nameof(MapViewModel.IsNowPaneShown)
					or nameof(MapViewModel.IsPastPaneShown) or nameof(MapViewModel.IsNowPaneMinimized)
					or nameof(MapViewModel.IsPastPaneMinimized) or nameof(MapViewModel.IsSelectedDetailsVisible))
					UpdateSelected();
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
			view.MapPointerMoved += OnMapPointerMoved;
			view.MapPointerExited += OnMapPointerExited;
		}

		public void Stop(NativeMapView view)
		{
			view.MapClicked -= OnMapClicked;
			view.MapPointerMoved -= OnMapPointerMoved;
			view.MapPointerExited -= OnMapPointerExited;
			ClearHover();
			foreach (var overlay in _overlays)
				overlay.Stop(view);
		}

		// HOVER (see the file header)

		private bool _pointerOver;
		private bool _hoverBusy;
		private MapPointerEventArgs? _hoverNext;

		private async void OnMapPointerMoved(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view) return;
			_pointerOver = true;
			_hoverNext = e;
			if (_hoverBusy) return;
			_hoverBusy = true;
			try
			{
				while (_hoverNext is { } next)
				{
					_hoverNext = null;
					IReadOnlyList<FeatureHit> hits = ClicksPaused || _topFirst.Any(o => o.IsHoveredBeforeQuery)
						? []
						: await view.QueryFeaturesAsync(next.Position, sources: _hoverSources);
					// The pointer may have left, or the view gone, while the tiles were read.
					if (!_pointerOver || !ReferenceEquals(_host.View, view)) return;
					Hover(hits);
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps hover failed");
			}
			finally
			{
				_hoverBusy = false;
			}
		}

		private void OnMapPointerExited(object? sender, EventArgs e) => ClearHover();

		private void ClearHover()
		{
			_pointerOver = false;
			_hoverNext = null;
			Hover([]);
		}

		// The top overlay with something under the pointer takes it; the ones below are told there is nothing.
		private void Hover(IReadOnlyList<FeatureHit> hits)
		{
			foreach (var overlay in _topFirst)
			{
				if (overlay.Hover(hits)) hits = [];
			}
		}

		// SELECTED (see the file header)

		private void UpdateSelected()
		{
			var mark = _host.OpenPopup?.Mark ?? (_viewModel.CanPaneShowDetails ? _viewModel.PaneDetails?.Mark : null);
			foreach (var overlay in _overlays)
				overlay.Select(mark);
		}

		// The last clicked alert or report, on the map as a card or in the pane (it shows itself there: the view model's
		// PaneDetails). A card that was open comes down when the text is the pane's. With that pane or section
		// minimized or hidden the card opens after all, so a click never goes nowhere.
		private void ShowDetailsWhereChosen(bool isFlying = false)
		{
			if (_viewModel.ClickedDetails is not { } details) return;
			if (_viewModel.IsDetailsInPane && _viewModel.CanPaneShowDetails)
				_host.ClosePopup();
			else
				_host.ShowPopup(new GeoPoint(details.Longitude, details.Latitude), details.Popup, details.Pane, isFlying: isFlying);
		}

		// The fetched text came in: it replaces what was shown meanwhile, on the card only while that card is still open (one
		// the user closed stays closed).
		private void CompleteDetails(MapPopup shown, MapPopup complete)
		{
			_viewModel.CompleteDetails(shown, complete);
			if (ReferenceEquals(_host.OpenPopup, shown))
				_host.ShowPopup(_host.OpenPopupAt, complete, _host.OpenPopupPane, keepPlace: true);
		}

		private async void OnMapClicked(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view || ClicksPaused) return;
			try
			{
				if (_topFirst.Any(o => o.ClickBeforeQuery(view, e))) return;

				var hits = await view.QueryFeaturesAsync(e.Position);
				if (!ReferenceEquals(_host.View, view)) return;

				var answer = _topFirst.Select(o => o.Click(hits)).FirstOrDefault(a => a != null);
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
				{
					// It takes the place of a warning's card, so that warning is not selected any more. One in the pane stays.
					if (_host.OpenPopup is { CanDock: true }) _viewModel.ClearDetails();
					_host.ShowPopup(answer.At ?? e.Location, popup, e.Pane);
				}
				else
				{
					// Empty map: nothing is selected any more, in the pane either, or its outline could never be put away.
					if (answer is null)
					{
						_viewModel.ClearDetails();
						if (!_viewModel.IsMesoDiscussionOpen) _viewModel.Discussions.Selected = null;
					}
					_host.ClosePopup();
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps click failed");
			}
		}
	}
}
