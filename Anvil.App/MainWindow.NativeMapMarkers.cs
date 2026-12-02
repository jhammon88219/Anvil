// ===== NATIVE-MAP (bolt-on) map markers, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// The radar-site keys, the user-location reticle and the search pin on the native map: real WinUI elements declared in
// NativeMapHost.xaml, kept on their places by NativeMaps' MapItemsPanel (the user's call: XAML over the map, not drawn
// by the GPU, so the keys stay buttons with hover, tooltips, keyboard focus and the chevron's menu).
//
// • WHAT THEY SHOW is MapService.Markers (MapMarkersMirror): the page's own marker commands, kept in C#, so every caller
//   (the radar engine marking the loaded site included, which stays untouched) feeds both maps. The visibility rules
//   are radar-sites.js's, ported there; the state-isolation coverage gate is worked out here from the native mask's rings.
// • WHAT THEY DO is what the page's markers post: a key's name loads the site (OnRadarSiteClicked), its chevron opens
//   SiteMenu under the key, a click on the reticle or pin selects it (Selected Marker), and dragging the reticle refines
//   the fix (OnMarkerMoved) and moves the page's reticle too.
// • NOT YET: the collision fan-out of the opt-in TDWR / research keys (they draw where they are), the cursor reveal
//   (SITE-REVEAL, experimental), the grey-to-colour ease as a status pass lands, and the drop shadows.

using System;
using System.Linq;
using Anvil.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using NativeMaps.Core.Cameras;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private MapMarkersMirror? _nativeMarkers;

		// Called once from InitNativeMap.
		private void InitNativeMarkers()
		{
			if (_mapService is not MapService { Markers: var markers }) return;
			_nativeMarkers = markers;
			// The mirror is told from whatever thread a caller is on; the keys are bound to XAML.
			markers.Post = change =>
			{
				if (DispatcherQueue.HasThreadAccess) change();
				else DispatcherQueue.TryEnqueue(() => change());
			};
			markers.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName == nameof(MapMarkersMirror.Keys)) UpdateNativeSiteCoverage();
			};
			NativeMapHost.Markers = markers;
			NativeMapHost.SiteKeyLoadRequested += (_, id) => ViewModel.Radar.OnRadarSiteClicked(id);
			NativeMapHost.SiteKeyMenuRequested += (_, request) => OnNativeSiteKeyMenuRequested(request.Id, request.Key);
			NativeMapHost.MarkerClicked += (_, id) => ViewModel.Markers.OnMarkerClicked(id);
			NativeMapHost.UserLocationDragged += OnNativeUserLocationDragged;
		}

		// The page's chevron reports the key's bottom-left in the WebView's pixels; the native key says where it is itself,
		// in the native host's (the same origin as the WebView's, and the host still shows when the WebView is hidden).
		private void OnNativeSiteKeyMenuRequested(string id, FrameworkElement key)
		{
			try
			{
				var corner = key.TransformToVisual(NativeMapHost).TransformPoint(new Windows.Foundation.Point(0, key.ActualHeight + 4));
				OnRadarSiteMenuRequested(id, corner.X, corner.Y);
			}
			catch (ArgumentException ex)
			{
				_logger.LogWarning(ex, "NativeMaps site menu: the key is not in the window");
			}
		}

		// The reticle was dragged: the marker takes the new place (flagged manual), and the page's reticle moves with it.
		private void OnNativeUserLocationDragged(object? sender, GeoPoint at)
		{
			ViewModel.Markers.OnMarkerMoved("user", at.Longitude, at.Latitude);
			var label = _nativeMarkers?.UserLocation?.Label ?? string.Empty;
			_ = _mapService.ShowUserLocationAsync(at.Longitude, at.Latitude, label);
		}

		// The state-isolation coverage gate (radar-sites.js setIsolation): with a region isolated, only the sites whose
		// range reaches it keep their keys. Run when the region or the site list changes.
		private void UpdateNativeSiteCoverage()
		{
			if (_nativeMarkers is not { } markers) return;
			if (NativeRegionRings() is not { Count: > 0 } rings)
			{
				markers.SetCoverage(null);
				return;
			}
			markers.SetCoverage(markers.Keys
				.Where(k => MapMarkersMirror.CoverageDistanceMeters(k.Longitude, k.Latitude, rings) <= MapMarkersMirror.CoverageMeters)
				.Select(k => k.Id)
				.ToList());
		}
	}
}
