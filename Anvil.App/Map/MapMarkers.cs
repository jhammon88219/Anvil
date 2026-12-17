// ===== THE MAP'S MARKERS: THE RETICLE, THE SEARCH PIN AND THE MIRROR BEHIND THE SITE KEYS (moved 2026-12-09) =====
//
// The user-location reticle and the search pin are real WinUI elements declared in NativeMapHost.xaml, kept on their
// places by NativeMaps' MapItemsPanel. The radar-site keys are drawn by NativeMaps itself (MapOverlaySiteKeys): as XAML,
// the couple of hundred keys took about a second to build and lagged behind the map as it moved.
//
// - WHAT THEY SHOW is MapService.Markers (MapMarkersMirror): the page's own marker commands, kept in C#, so every caller
//   (the radar engine marking the loaded site included) feeds the map. The visibility rules are radar-sites.js's, ported
//   there; the state-isolation coverage gate is set by MapOverlayStates from its mask's rings.
// - WHAT THEY DO is what the page's markers posted: a click on the reticle or pin selects it (Selected Marker), and
//   dragging the reticle refines the fix (OnMarkerMoved) and moves the page's reticle too.
// - A NEW PIN FLIES THE MAP THERE (MarkersViewModel.PlaceFocusRequested): a place search, or a saved event's town.
// - This is not an overlay (it draws no style layers), so it is not in MapOverlayStack.
// - NOT YET: the collision fan-out of the opt-in TDWR / research keys (they draw where they are), the cursor reveal
//   (SITE-REVEAL, experimental), the grey-to-colour ease as a status pass lands, and the drop shadows.

using System;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Cameras;

namespace Anvil.Map
{
	/// <summary>Wires the marker mirror to the map host's reticle and pin. See the file header.</summary>
	public sealed class MapMarkers
	{
		private readonly MapMarkersMirror _markers;
		private readonly MarkersViewModel _viewModel;
		private readonly IMapService _mapService;
		private readonly NativeMapHost _host;

		public MapMarkers(MapMarkersMirror markers, MarkersViewModel viewModel, IMapService mapService, NativeMapHost host,
			DispatcherQueue dispatcher)
		{
			_markers = markers;
			_viewModel = viewModel;
			_mapService = mapService;
			_host = host;

			// The mirror is told from whatever thread a caller is on; the keys are bound to XAML.
			markers.Post = change =>
			{
				if (dispatcher.HasThreadAccess) change();
				else dispatcher.TryEnqueue(() => change());
			};
			host.Markers = markers;
			host.MarkerClicked += (_, id) => _viewModel.OnMarkerClicked(id);
			host.UserLocationDragged += OnUserLocationDragged;
			viewModel.PlaceFocusRequested += OnPlaceFocusRequested;
		}

		private static readonly TimeSpan PlaceGlide = TimeSpan.FromMilliseconds(900);

		// A town lookup can finish on a worker, and the camera belongs to the UI thread.
		private void OnPlaceFocusRequested(object? sender, PlaceFocus focus)
		{
			if (!_host.DispatcherQueue.HasThreadAccess)
			{
				_host.DispatcherQueue.TryEnqueue(() => OnPlaceFocusRequested(sender, focus));
				return;
			}
			_host.View?.GlideTo(WebMercator.ToWorld(new GeoPoint(focus.Longitude, focus.Latitude)), focus.Zoom, PlaceGlide);
		}

		// The reticle was dragged: the marker takes the new place (flagged manual), and the page's reticle moves with it.
		private void OnUserLocationDragged(object? sender, GeoPoint at)
		{
			_viewModel.OnMarkerMoved("user", at.Longitude, at.Latitude);
			var label = _markers.UserLocation?.Label ?? string.Empty;
			_ = _mapService.ShowUserLocationAsync(at.Longitude, at.Latitude, label);
		}
	}
}
