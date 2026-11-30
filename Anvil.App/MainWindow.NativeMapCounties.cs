// ===== NATIVE-MAP (bolt-on) county names, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps writes one name per US county from the same bundled file the page uses (Assets/Map/county-labels.geojson,
// the Census gazetteer's points), with counties.js's look:
//
//     zoom 6.5+    CLEVELAND      MCCLAIN        UPPERCASE Noto Sans Medium, amber (dark) or brown (light), a dark or
//                     Norman o       Purcell o   light halo; 10 px at zoom 6.5, 12 at 9, 14 at 12
//
// • ON / OFF: the basemap group County names (Map key's layer flyout), as counties.js.
// • COLLISIONS: the bigger county wins (counties.js sorts by minus the land area): the file is read with a `rank` of
//   minus `area` added, which the label layer sorts on (lower first).
// • ORDER: a label layer, so drawn over every overlay and under the state mask, as on the page.
// • NOT YET: the letter spacing (0.12 em) and wrapping long names onto two lines (text-max-width 8).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeCountiesSource = "anvil-counties";

		private static readonly ZoomValue NativeCountyTextSize = ZoomValue.Linear((6.5, 10), (9, 12), (12, 14));

		private readonly GeoJsonSource _nativeCounties = new();
		private Task? _nativeCountiesLoad;

		private BasemapGroupOption? NativeCountyNamesGroup =>
			ViewModel.Basemap.Groups.FirstOrDefault(g => g.Id == BasemapGroups.CountyNames);

		// Called once from InitNativeMap.
		private void InitNativeCounties()
		{
			if (NativeCountyNamesGroup is { } group)
			{
				group.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(BasemapGroupOption.IsShown) && NativeMapHost.View is { } view)
						view.MapStyle = ComposeNativeStyle();
				};
			}
		}

		// From OnNativeMapViewLoaded / Unloaded. The file is read once per run.
		private async Task StartNativeCountiesAsync(NativeMapView view)
		{
			view.AddSource(NativeCountiesSource, _nativeCounties);
			try
			{
				await (_nativeCountiesLoad ??= LoadNativeCountiesAsync());
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
			{
				_nativeCountiesLoad = null; // try again next time the view loads
				_logger.LogWarning(ex, "NativeMaps could not read the county names file");
			}
		}

		private void StopNativeCounties(NativeMapView view) => view.RemoveSource(NativeCountiesSource);

		private async Task LoadNativeCountiesAsync()
		{
			var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Map", "county-labels.geojson");
			var text = await File.ReadAllTextAsync(path);
			await Task.Run(() =>
			{
				// The label layer places lower ranks first, so the biggest county (most negative) wins a collision.
				var root = JsonNode.Parse(text)!;
				foreach (var feature in (root["features"] as JsonArray)?.OfType<JsonObject>() ?? [])
				{
					if (feature["properties"] is JsonObject properties && properties["area"] is JsonValue area
						&& area.TryGetValue<double>(out var landArea))
						properties["rank"] = -landArea;
				}
				_nativeCounties.SetData(root.ToJsonString());
			});
			_logger.LogInformation("NativeMaps county names: {Count} counties", _nativeCounties.ShapeCount);
		}

		// counties.js's one label layer, while the County names group is ticked. Its colours follow the app's theme.
		private List<StyleLayer> NativeCountyLayers()
		{
			if (NativeCountyNamesGroup is { IsShown: false }) return [];
			var light = NativeIsLightTheme;
			return
			[
				new SymbolStyleLayer("anvil-county-names", NativeCountiesSource, GeoJsonSource.DefaultLayerName, "name",
					NativeCountyTextSize, ColorRgba.FromHex(light ? "#A15C00" : "#F2B544"))
				{
					Font = LabelFonts.NotoSansMedium,
					Uppercase = true,
					HaloColor = ColorRgba.FromHex(light ? "#FFFFFFE6" : "#000000D9"),
					HaloWidth = 1.4,
					Padding = 6,
					SortKey = "rank",
					MinZoom = 6.5,
				},
			];
		}

		/// <summary>Whether the app is in its light theme, for the overlay colours that follow it (the page's theme CSS).</summary>
		private bool NativeIsLightTheme => NativeMapHost.ActualTheme == Microsoft.UI.Xaml.ElementTheme.Light;
	}
}
