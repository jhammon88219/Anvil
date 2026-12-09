// ===== COUNTY NAMES (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps writes one name per US county from the same bundled file the page uses (Assets/Map/county-labels.geojson,
// the Census gazetteer's points), with counties.js's look:
//
//     zoom 6.5+    CLEVELAND      MCCLAIN        UPPERCASE Noto Sans Medium, amber (dark) or brown (light), a dark or
//                     Norman o       Purcell o   light halo; 10 px at zoom 6.5, 12 at 9, 14 at 12
//
// - ON / OFF: the basemap group County names (Map key's layer flyout), as counties.js.
// - COLLISIONS: the bigger county wins (counties.js sorts by minus the land area): the file is read with a `rank` of
//   minus `area` added, which the label layer sorts on (lower first).
// - ORDER: a label layer, so drawn over every overlay and under the state mask, as on the page.
// - NOT YET: the letter spacing (0.12 em) and wrapping long names onto two lines (text-max-width 8).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The county names. See the file header.</summary>
	public sealed class MapOverlayCounties : MapOverlay
	{
		private const string SourceName = "anvil-counties";

		private static readonly ZoomValue TextSize = ZoomValue.Linear((6.5, 10), (9, 12), (12, 14));

		private readonly MapViewModel _viewModel;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;
		private readonly GeoJsonSource _source = new();
		private Task? _load;

		public MapOverlayCounties(MapViewModel viewModel, NativeMapHost host, ILogger logger)
		{
			_viewModel = viewModel;
			_host = host;
			_logger = logger;
			if (NamesGroup is { } group)
			{
				group.PropertyChanged += (_, e) =>
				{
					if (e.PropertyName == nameof(BasemapGroupOption.IsShown) && _host.View is not null)
						RaiseChanged();
				};
			}
		}

		private BasemapGroupOption? NamesGroup =>
			_viewModel.Basemap.Groups.FirstOrDefault(g => g.Id == BasemapGroups.CountyNames);

		// The file is read once per run.
		public override async Task StartAsync(NativeMapView view)
		{
			view.AddSource(SourceName, _source);
			try
			{
				await (_load ??= LoadAsync());
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
			{
				_load = null; // try again next time the view loads
				_logger.LogWarning(ex, "NativeMaps could not read the county names file");
			}
		}

		public override void Stop(NativeMapView view) => view.RemoveSource(SourceName);

		private async Task LoadAsync()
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
				_source.SetData(root.ToJsonString());
			});
			_logger.LogInformation("NativeMaps county names: {Count} counties", _source.ShapeCount);
		}

		// counties.js's one label layer, while the County names group is ticked. Its colours follow the app's theme.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			if (NamesGroup is { IsShown: false }) return [];
			var light = MapOverlayPaint.IsLightTheme(_host);
			return (StyleLayer[])
			[
				new SymbolStyleLayer("anvil-county-names", SourceName, GeoJsonSource.DefaultLayerName, "name",
					TextSize, ColorRgba.FromHex(light ? "#A15C00" : "#F2B544"))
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
	}
}
