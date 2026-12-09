// ===== TEMPORARY: AN OVERLAY STILL LIVING IN MAINWINDOW =====
//
// While the overlay families move out of the MainWindow.NativeMap*.cs partial files one at a time, each family that has
// not moved yet joins the stack through one of these: its layers and its click are MainWindow's methods, handed in as
// functions. When a family moves, its bridge is replaced by its own MapOverlay class. When the last one has moved, this
// file is deleted.

using System;
using System.Collections.Generic;
using NativeMaps.Core.Features;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.WinUI;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map
{
	/// <summary>TEMPORARY: an overlay whose code is still in MainWindow. See the file header.</summary>
	public sealed class MapOverlayBridge(
		Func<NativeMapStyle, IEnumerable<StyleLayer>> layers,
		MapOverlayZone zone = MapOverlayZone.Top,
		Func<IReadOnlyList<FeatureHit>, MapOverlayClick?>? click = null,
		Func<NativeMapView, MapPointerEventArgs, bool>? clickBeforeQuery = null) : MapOverlay
	{
		public override MapOverlayZone Zone => zone;

		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap) => layers(basemap);

		public override bool ClickBeforeQuery(NativeMapView view, MapPointerEventArgs e) =>
			clickBeforeQuery?.Invoke(view, e) == true;

		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits) => click?.Invoke(hits);
	}
}
