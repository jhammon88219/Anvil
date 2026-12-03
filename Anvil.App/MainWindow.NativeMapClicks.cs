// ===== NATIVE-MAP (bolt-on) map clicks, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// ONE click handler for every overlay that reacts to a click on the native map, so they cannot race: it asks once what
// is under the click and gives it to the first overlay in MapLibre's yield order, smallest mark first:
//
//     radar-site key  >  storm report dot  >  storm cell  >  damage survey mark  >  meso discussion area  >  tropical zone  >  nothing (closes)
//
// (storm-cells.js and damage-surveys.js REPORT_LAYERS, discussions.js and tropical.js YIELD_TO.) Any click on the map
// closes an open card unless it opens another, as MapLibre's closeOnClick does. The state isolation's click is apart
// (MainWindow.NativeMapStates.cs): it only acts while armed, when the other overlays' clicks are not the point.

using System;
using System.Collections.Generic;
using Anvil.Models;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Features;
using NativeMaps.WinUI;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		// From OnNativeMapViewLoaded / Unloaded.
		private void StartNativeClicks(NativeMapView view) => view.MapClicked += OnNativeMapClicked;

		private void StopNativeClicks(NativeMapView view) => view.MapClicked -= OnNativeMapClicked;

		private async void OnNativeMapClicked(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view) return;
			try
			{
				// A radar-site key is on top of everything: it takes the click before anything under it is asked.
				if (TryNativeSiteKeyClick(view, e)) return;
				var hits = await view.QueryFeaturesAsync(e.Position);
				if (!ReferenceEquals(NativeMapHost.View, view)) return;
				// The card opens in the pane that was clicked.
				if (NativeStormReportCard(hits) is { } report)
					NativeMapHost.ShowPopup(report.At, report.Popup, e.Pane);
				else if (NativeStormCellCard(hits) is { } cell)
					NativeMapHost.ShowPopup(cell.At, cell.Popup, e.Pane);
				else if (NativeDamageSurveyCard(hits) is { } survey)
					NativeMapHost.ShowPopup(e.Location, survey, e.Pane);
				else if (SelectNativeDiscussion(hits))
					NativeMapHost.ClosePopup();
				else if (NativeTropicalCard(hits) is { } tropical)
					NativeMapHost.ShowPopup(e.Location, tropical, e.Pane);
				else
					NativeMapHost.ClosePopup();
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps click failed");
			}
		}
	}
}
