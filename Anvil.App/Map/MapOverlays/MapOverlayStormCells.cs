// ===== STORM CELLS (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the radar's storm cells for the scan of the displayed frame, with storm-cells.js's look, and a click
// on a cell opens the map popup card:
//
//                   v TVS (red, filled; an elevated TVS is the same triangle hollow), 15 px above the cell
//        - - - - -(o)---+----+----+--->     o the cell now, id beneath     + forecast +15/30/45 min (ticks across
//        (the past track is dashed and faint)
//        past track  O  <> 1.75"              the track); > +60 min, the arrowhead, turned along the track
//                   H1                     O mesocyclone ring (rank 5+; thicker at 8+)
//                                          <> severe hail (POSH 50%+), size beside it; bigger at 2"+
//
// - DATA: the view model's scans (StormCellsViewModel.Scans / DisplayedScanIndex); the scan on show is turned into
//   GeoJSON by StormCellMap.ScanGeoJson (a port of storm-cells.js scanGeojson) and handed to the source whenever the
//   scan changes, and again when the Settings Units change (the hail size label carries its unit).
// - ICONS are NativeMaps MapIcons drawn from storm-cells.js's canvas shapes. Arrowheads and ticks lie on the map, turned
//   by `brg`, so they stay on a turned map's track; the TVS triangle and hail diamond stand upright on screen.
// - Every layer is always present; an unticked kind (or no mode running) gets a filter that matches nothing.
// - ORDER: above the damage surveys and below the labels and the state mask, as storm-cells.js sits under the labels.
// - CLICK (MapOverlayStack): a report dot under the click wins; then any cell mark opens the cell's card, on the cell.
//   Stepping to another scan closes the card (its numbers were that scan's).
// - NOT YET: the lines and ticks have square ends, not round.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Features;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The radar's storm cells for the displayed scan: drawn, and clicked for a card. See the file header.</summary>
	public sealed class MapOverlayStormCells : MapOverlay
	{
		private const string CellsSource = "anvil-cells";
		private const double CellPastOpacity = 0.45;
		private const double CellLabelMinZoom = 6.5;

		private static readonly ColorRgba CellCasing = ColorRgba.FromHex("#141414D9");

		private static readonly ColorRgba CellWhite = ColorRgba.FromHex(StormCellMap.TrackWhite);
		private static readonly ColorRgba CellRed = ColorRgba.FromHex(StormCellMap.TvsRed);
		private static readonly ColorRgba CellCyan = ColorRgba.FromHex(StormCellMap.HailCyan);

		// storm-cells.js's canvas icons, as vector shapes centred on the point (the canvas's top-left corner minus half its size).
		private static readonly MapIcon CellArrow = MapIcon.Create(icon =>
		{
			Vector2[] head = [new(0, -5.5f), new(4.5f, 4), new(0, 1.5f), new(-4.5f, 4)];
			icon.Stroke(CellCasing, 2.5f, closed: true, head).Fill(CellWhite, head);
		});
		private static readonly MapIcon CellTick = MapIcon.Create(icon => icon
			.Stroke(CellCasing, 3.5f, closed: false, new(-3.5f, 0), new(3.5f, 0))
			.Stroke(CellWhite, 1.5f, closed: false, new(-3.5f, 0), new(3.5f, 0)));
		private static readonly MapIcon CellTvs = TvsTriangle(filled: true);
		private static readonly MapIcon CellElevatedTvs = TvsTriangle(filled: false);
		private static readonly MapIcon CellHail = HailDiamond(13);
		private static readonly MapIcon CellBigHail = HailDiamond(18);

		private static MapIcon TvsTriangle(bool filled) => MapIcon.Create(icon =>
		{
			Vector2[] triangle = [new(-8, -7), new(8, -7), new(0, 8)];
			icon.Stroke(CellCasing, 3, closed: true, triangle);
			if (filled) icon.Fill(CellRed, triangle);
			icon.Stroke(CellRed, filled ? 1 : 2, closed: true, triangle);
		});

		private static MapIcon HailDiamond(float size) => MapIcon.Create(icon =>
		{
			var r = size / 2 - 1.5f;
			Vector2[] diamond = [new(0, -r), new(r, 0), new(0, r), new(-r, 0)];
			icon.Fill(CellCyan, diamond).Stroke(CellCasing, 1.5f, closed: true, diamond);
		});

		// Filters by what they pick, made once so restyling keeps the tiles; and one that matches nothing.
		private static readonly FeatureFilter CellNone = FeatureFilter.Is("k", "");
		private static readonly Dictionary<string, FeatureFilter> CellFilters = MakeFilters();

		private static Dictionary<string, FeatureFilter> MakeFilters()
		{
			var cell = FeatureFilter.Is("k", "cell");
			var meso = FeatureFilter.Compare("meso", Comparison.GreaterOrEqual, StormCellThresholds.MesoRank);
			var strongMeso = FeatureFilter.Compare("meso", Comparison.GreaterOrEqual, 8);
			var hail = FeatureFilter.Compare("posh", Comparison.GreaterOrEqual, StormCellThresholds.SeverePosh);
			var bigHail = FeatureFilter.Compare("size", Comparison.GreaterOrEqual, StormCellMap.BigHailInches);
			return new Dictionary<string, FeatureFilter>
			{
				["past"] = FeatureFilter.Is("k", "past"),
				["fcst"] = FeatureFilter.Is("k", "fcst"),
				["tick"] = FeatureFilter.Is("k", "fcsttick"),
				["head"] = FeatureFilter.Is("k", "fcsthead"),
				["cell"] = cell,
				["meso"] = FeatureFilter.All(cell, meso, FeatureFilter.Not(strongMeso)),
				["meso-strong"] = FeatureFilter.All(cell, strongMeso),
				["hail"] = FeatureFilter.All(cell, hail, FeatureFilter.Not(bigHail)),
				["hail-big"] = FeatureFilter.All(cell, hail, bigHail),
				["hail-label"] = FeatureFilter.All(cell, hail),
				["tvs"] = FeatureFilter.All(cell, FeatureFilter.Is("tvs", "TVS")),
				["etvs"] = FeatureFilter.All(cell, FeatureFilter.Is("tvs", "ETVS")),
			};
		}

		private readonly MapViewModel _viewModel;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;
		private readonly GeoJsonSource _cells = new();

		public MapOverlayStormCells(MapViewModel viewModel, NativeMapHost host, ILogger logger, DispatcherQueue dispatcher)
		{
			_viewModel = viewModel;
			_host = host;
			_logger = logger;
			viewModel.StormCells.PropertyChanged += (_, e) =>
			{
				if (_host.View is null) return;
				switch (e.PropertyName)
				{
					case nameof(StormCellsViewModel.DisplayedScanIndex):
						if (_host.OpenPopup?.Source.EndsWith(StormCellSourceSuffix, StringComparison.Ordinal) == true)
							_host.ClosePopup();
						SetCellsData();
						break;
					case nameof(StormCellsViewModel.ShowTracks) or nameof(StormCellsViewModel.ShowTvs)
						or nameof(StormCellsViewModel.ShowMeso) or nameof(StormCellsViewModel.ShowHail)
						or nameof(StormCellsViewModel.IsModeActive) or nameof(StormCellsViewModel.Opacity):
						RaiseChanged();
						break;
				}
			};
			// The hail size label is written in the Settings Units.
			UnitFormat.Changed += (_, _) => dispatcher.TryEnqueue(() =>
			{
				if (_host.View is not null) SetCellsData();
			});
		}

		// The cell card's source line ends so: how a scan change recognises the open card as a cell's.
		private const string StormCellSourceSuffix = "NWS storm algorithms via IEM";

		public override System.Threading.Tasks.Task StartAsync(NativeMapView view)
		{
			view.AddSource(CellsSource, _cells);
			SetCellsData();
			return System.Threading.Tasks.Task.CompletedTask;
		}

		public override void Stop(NativeMapView view) => view.RemoveSource(CellsSource);

		// The displayed scan's marks into the source: a few dozen features, so it is built on the spot.
		private void SetCellsData()
		{
			var vm = _viewModel.StormCells;
			try
			{
				if (vm.DisplayedScanIndex < 0)
					_cells.Clear();
				else
					_cells.SetData(StormCellMap.ScanGeoJson(vm.Scans, vm.DisplayedScanIndex));
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps could not draw the storm cells scan");
			}
		}

		// The card for the cell under the click, pointing at the cell. Null when no cell mark was hit. Every cell mark is on
		// the cell's own feature, so its id finds the cell in the scan on show.
		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits)
		{
			var vm = _viewModel.StormCells;
			if (vm.DisplayedScanIndex < 0) return null;
			var id = hits
				.Where(h => h.Source == CellsSource && h.Properties.TryGetValue("k", out var k) && (k as string) == "cell")
				.Select(h => h.Properties.TryGetValue("id", out var v) ? v as string : null)
				.FirstOrDefault(v => !string.IsNullOrEmpty(v));
			var scan = vm.Scans[vm.DisplayedScanIndex];
			if (id is null || scan.Cells.FirstOrDefault(c => c.Id == id) is not { } cell) return null;
			return new MapOverlayClick(StormCellMap.Popup(cell, scan.Valid, vm.LoadedSite), new GeoPoint(cell.Lon, cell.Lat));
		}

		// The hand cursor only (no hover look of its own): a click here is the cell's, not the warning's under it.
		public override IEnumerable<string> HoverSources => (string[])[CellsSource];

		public override bool Hover(IReadOnlyList<FeatureHit> hits)
		{
			SetHovering(Click(hits) is not null);
			return IsHovering;
		}

		// storm-cells.js's layers, bottom to top.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var vm = _viewModel.StormCells;
			var opacity = vm.Opacity;
			FeatureFilter Filter(bool shown, string key) => shown && vm.IsModeActive ? CellFilters[key] : CellNone;
			const string layer = GeoJsonSource.DefaultLayerName;
			const string source = CellsSource;

			return (StyleLayer[])
			[
				new LineStyleLayer("anvil-cell-fcst-casing", source, layer, CellCasing, 3.5) { Filter = Filter(vm.ShowTracks, "fcst"), Opacity = opacity },
				new LineStyleLayer("anvil-cell-fcst-line", source, layer, CellWhite, 1.5) { Filter = Filter(vm.ShowTracks, "fcst"), Opacity = opacity },
				new LineStyleLayer("anvil-cell-past-line", source, layer, CellWhite, 1)
					{ Filter = Filter(vm.ShowTracks, "past"), Opacity = CellPastOpacity * opacity, Dashes = MapOverlayPaint.Dashes2x2 },
				new IconStyleLayer("anvil-cell-fcst-tick", source, layer, CellTick)
					{ Filter = Filter(vm.ShowTracks, "tick"), Opacity = opacity, RotationProperty = "brg", Alignment = IconAlignment.Map },
				new IconStyleLayer("anvil-cell-fcst-arrow", source, layer, CellArrow)
					{ Filter = Filter(vm.ShowTracks, "head"), Opacity = opacity, RotationProperty = "brg", Alignment = IconAlignment.Map },
				new CircleStyleLayer("anvil-cell-dot", source, layer, CellWhite, 3.5)
					{ Filter = Filter(vm.ShowTracks, "cell"), Opacity = opacity, StrokeColor = CellCasing, StrokeWidth = 1.5 },
				new CircleStyleLayer("anvil-cell-meso", source, layer, default, 10)
					{ Filter = Filter(vm.ShowMeso, "meso"), Opacity = opacity, StrokeColor = ColorRgba.FromHex(StormCellMap.MesoYellow), StrokeWidth = 2 },
				new CircleStyleLayer("anvil-cell-meso-strong", source, layer, default, 10)
					{ Filter = Filter(vm.ShowMeso, "meso-strong"), Opacity = opacity, StrokeColor = ColorRgba.FromHex(StormCellMap.MesoYellow), StrokeWidth = 3.5 },
				new IconStyleLayer("anvil-cell-hail", source, layer, CellHail)
					{ Filter = Filter(vm.ShowHail, "hail"), Opacity = opacity, Offset = new Vector2(15, 0) },
				new IconStyleLayer("anvil-cell-hail-big", source, layer, CellBigHail)
					{ Filter = Filter(vm.ShowHail, "hail-big"), Opacity = opacity, Offset = new Vector2(15, 0) },
				new SymbolStyleLayer("anvil-cell-hail-label", source, layer, "hail", 10, CellCyan.WithAlpha((float)opacity))
				{
					Filter = Filter(vm.ShowHail, "hail-label"), Font = LabelFonts.NotoSansMedium,
					HaloColor = CellCasing.WithAlpha(CellCasing.A * (float)opacity), HaloWidth = 1.25,
					Anchor = LabelAnchor.Left, Offset = new Vector2(23, 0), AllowOverlap = true,
				},
				new IconStyleLayer("anvil-cell-tvs", source, layer, CellTvs)
					{ Filter = Filter(vm.ShowTvs, "tvs"), Opacity = opacity, Offset = new Vector2(0, -15) },
				new IconStyleLayer("anvil-cell-etvs", source, layer, CellElevatedTvs)
					{ Filter = Filter(vm.ShowTvs, "etvs"), Opacity = opacity, Offset = new Vector2(0, -15) },
				new SymbolStyleLayer("anvil-cell-label", source, layer, "id", 10, CellWhite.WithAlpha((float)opacity))
				{
					Filter = Filter(vm.ShowTracks, "cell"), Font = LabelFonts.NotoSansMedium, MinZoom = CellLabelMinZoom,
					HaloColor = CellCasing.WithAlpha(CellCasing.A * (float)opacity), HaloWidth = 1.25,
					Anchor = LabelAnchor.Top, Offset = new Vector2(0, 9), AllowOverlap = true,
				},
			];
		}
	}
}
