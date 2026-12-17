// ===== ONE OVERLAY ON THE NATIVE MAP =====
//
// An overlay is one family of Anvil's marks on the map (the alerts, the storm cells, the radar...). It watches its view
// models from its constructor. MapOverlayStack holds them all in draw order and asks each one, in turn:
//
//   StartAsync / Stop        add its sources to a view that just loaded (and read its data), remove them when it goes
//   Layers(basemap)          its style layers, every time the map's style is rebuilt
//   ClickBeforeQuery / Click whether it answers a click on the map (asked top overlay first)
//
// An overlay that wants the map's style rebuilt (a tick, an opacity, a new frame) raises Changed.
//
// Zone says where its layers go: Top (after the basemap theme, the usual place) or UnderBoundaries (inside the basemap,
// just under its first boundary layer, where the radar and the model field sit as in MapLibre).

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Anvil.Models;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Features;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.WinUI;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map
{
	/// <summary>Where an overlay's layers go in the map's style.</summary>
	public enum MapOverlayZone
	{
		/// <summary>After every basemap layer.</summary>
		Top,

		/// <summary>Inside the basemap, just under its first boundary layer.</summary>
		UnderBoundaries,
	}

	/// <summary>What an overlay does with a click it answers. A null popup = the click was taken: close any open card.
	/// A null At = the card points at the clicked spot.</summary>
	public sealed record MapOverlayClick(MapPopup? Popup, GeoPoint? At = null)
	{
		/// <summary>The finished popup, when part of its text must be fetched first: Popup shows until it is here.</summary>
		public Task<MapPopup>? Complete { get; init; }
	}

	/// <summary>One family of marks on the native map. See the file header.</summary>
	public abstract class MapOverlay
	{
		public virtual MapOverlayZone Zone => MapOverlayZone.Top;

		/// <summary>Raised when the overlay's layers changed and the map's style must be rebuilt.</summary>
		public event EventHandler? Changed;

		protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

		/// <summary>A view loaded: add the overlay's sources to it and read their data.</summary>
		public virtual Task StartAsync(NativeMapView view) => Task.CompletedTask;

		/// <summary>The view is going: remove the overlay's sources from it.</summary>
		public virtual void Stop(NativeMapView view) { }

		/// <summary>The overlay's style layers, bottom to top. The basemap is the theme with the UnderBoundaries layers in it.</summary>
		public abstract IEnumerable<StyleLayer> Layers(NativeMapStyle basemap);

		/// <summary>Asked before the map is queried, for marks that must win even over features under them. True = taken.</summary>
		public virtual bool ClickBeforeQuery(NativeMapView view, MapPointerEventArgs e) => false;

		/// <summary>The click's answer from the features under it, or null to let the overlay below answer.</summary>
		public virtual MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits) => null;
	}
}
