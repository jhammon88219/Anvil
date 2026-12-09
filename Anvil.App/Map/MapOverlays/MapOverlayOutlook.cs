// ===== SPC OUTLOOK (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the SPC outlook from the same cached file the page fetches, with outlook.js's look:
//
//     areas     filled in each area's own SPC colour at the section's opacity, outlined 1.5 px in its own stroke
//     CIG1      dashed "/"    hatched in the hatch ink (theme: light on dark, dark on light), the groups clipped into
//     CIG2      solid "\"     rings so each shows only its own band, and every hatched area outlined in the ink;
//     CIG3      cross-hatch   the legend's Show box and slider hide and fade all of it
//     no areas  SPC's own sentence across CONUS (NativeMapHost's overlay), as spc.noaa.gov
//
// - WHAT it draws is MapService.Outlook (MapOutlookMirror): the page's showOutlook / clearOutlook / opacity / hatching
//   commands, so both outlook sections (ForeCast, PastCast) feed both maps. The file is prepared by SpcOutlookMap
//   (the CIG clip, the kinds, the colours used), then given to the source.
// - COLOURS ARE DATA (the feed's own fill and stroke). NativeMaps colours a layer with one colour, so the file's areas
//   get one fill and one outline layer per colour it uses; a new file can bring new layers.
// - THE HATCH INK follows the app's theme; MainWindow recomposes the whole style when the theme changes.
// - ORDER: at the bottom of the overlays, over the tropical zones (outlook.js sits just under the place labels).
// - PREVIOUS ISSUANCE (ForeCast's Cycle stepper, showOutlookPrevious): the cycle before the drawn one as a faint dashed
//   outline in each area's own stroke (hatched areas in the ink), from its own source, so it stays while a held step
//   clears the main outlook.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The SPC outlook and its previous issuance. See the file header.</summary>
	public sealed class MapOverlayOutlook : MapOverlay
	{
		private const string OutlookSource = "anvil-outlook";
		private const float HatchTile = 28;
		private const float HatchWidth = 1.6f;

		private static readonly FillHatch HatchCig1 = new(HatchTile, HatchWidth, HatchLines.ForwardDashed);
		private static readonly FillHatch HatchCig2 = new(HatchTile, HatchWidth, HatchLines.Backward);
		private static readonly FillHatch HatchCig3 = new(HatchTile, HatchWidth, HatchLines.Forward | HatchLines.Backward);
		private static readonly FeatureFilter None = FeatureFilter.Is("_k", "");

		private readonly ISpcOutlookService _spcOutlookService;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;
		private readonly GeoJsonSource _source = new();
		private readonly MapOutlookMirror? _outlook;

		// The drawn file's colours, and the filters for them (kept per file, so restyling keeps the tiles).
		private IReadOnlyList<string> _fills = [];
		private IReadOnlyList<string> _strokes = [];
		private readonly Dictionary<string, FeatureFilter> _filters = new();
		private int _version;

		/// <param name="outlook">The outlook mirror, or null when the map service has none (then nothing is drawn).</param>
		public MapOverlayOutlook(MapOutlookMirror? outlook, ISpcOutlookService spcOutlookService, NativeMapHost host,
			ILogger logger, DispatcherQueue dispatcher)
		{
			_outlook = outlook;
			_spcOutlookService = spcOutlookService;
			_host = host;
			_logger = logger;
			if (outlook is null) return;
			outlook.Post = change =>
			{
				if (dispatcher.HasThreadAccess) change();
				else dispatcher.TryEnqueue(() => change());
			};
			outlook.PropertyChanged += (_, e) =>
			{
				if (_host.View is null) return;
				if (e.PropertyName == nameof(MapOutlookMirror.Url))
					_ = ReadOutlookAsync();
				else if (e.PropertyName == nameof(MapOutlookMirror.PreviousUrl))
					_ = ReadPreviousAsync();
				else
					RaiseChanged();
			};
		}

		public override async Task StartAsync(NativeMapView view)
		{
			view.AddSource(OutlookSource, _source);
			view.AddSource(PreviousSource, _previous);
			await ReadOutlookAsync();
			await ReadPreviousAsync();
		}

		public override void Stop(NativeMapView view)
		{
			view.RemoveSource(OutlookSource);
			view.RemoveSource(PreviousSource);
		}

		// THE PREVIOUS ISSUANCE: a faint dashed outline of each area, in its own stroke (the hatched ones in the ink).

		private const string PreviousSource = "anvil-outlook-prev";
		private readonly GeoJsonSource _previous = new();
		private IReadOnlyList<string> _previousStrokes = [];
		private int _previousVersion;

		private async Task ReadPreviousAsync()
		{
			var version = ++_previousVersion;
			var prepared = await ReadFileAsync(_outlook?.PreviousUrl);
			if (version != _previousVersion) return;
			if (prepared is null)
			{
				_previous.Clear();
				_previousStrokes = [];
			}
			else
			{
				_previous.SetData(prepared.GeoJson);
				_previousStrokes = prepared.Strokes;
			}
			if (_host.View is not null) RaiseChanged();
		}

		// An outlook file from the page's URL, prepared; null when there is none or it cannot be read.
		private async Task<SpcOutlookMap.Prepared?> ReadFileAsync(string? url)
		{
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_spcOutlookService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			try
			{
				if (path is null || !File.Exists(path)) return null;
				var text = await File.ReadAllTextAsync(path);
				return await Task.Run(() => SpcOutlookMap.Prepare(text));
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
				or InvalidOperationException or FormatException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read an outlook file");
				return null;
			}
		}

		// outlook.js addPreviousLayers: one dashed outline per stroke colour, 1.25 px at 0.75, and the hatched areas in the ink.
		private List<StyleLayer> PreviousLayers(ColorRgba ink)
		{
			var layers = new List<StyleLayer>();
			if (_outlook?.PreviousUrl is null) return layers;
			const string layer = GeoJsonSource.DefaultLayerName;
			foreach (var stroke in _previousStrokes)
			{
				layers.Add(new LineStyleLayer($"anvil-outlook-prev-{stroke}", PreviousSource, layer, OutlookColor(stroke, SpcOutlookMap.FallbackStroke), 1.25)
				{
					Filter = Filter("prev " + stroke, () => FeatureFilter.All(FeatureFilter.Is("_k", "area"), FeatureFilter.Is("stroke", stroke))),
					Opacity = 0.75,
					Dashes = MapOverlayPaint.Dashes2x2,
				});
			}
			layers.Add(new LineStyleLayer("anvil-outlook-prev-sig", PreviousSource, layer, ink, 1.25)
			{
				Filter = Filter("prev sig", () => FeatureFilter.IsAnyOf("_k", "sig1", "sig2", "sig3")),
				Opacity = 0.75,
				Dashes = MapOverlayPaint.Dashes2x2,
			});
			return layers;
		}

		// The page loads https://spcoutlooks/<file>; the same file sits in SpcOutlookService's cache folder.
		private async Task ReadOutlookAsync()
		{
			var version = ++_version;
			var prepared = await ReadFileAsync(_outlook?.Url);
			if (version != _version) return; // a newer outlook was asked for meanwhile

			if (prepared is null)
			{
				_source.Clear();
				_fills = _strokes = [];
				_host.OutlookNote = null;
			}
			else
			{
				_source.SetData(prepared.GeoJson);
				_fills = prepared.Fills;
				_strokes = prepared.Strokes;
				_host.OutlookNote = prepared.NoteText;
				_logger.LogInformation("NativeMaps outlook: {Count} shapes, {Fills} colours", _source.ShapeCount, prepared.Fills.Count);
			}
			_filters.Clear();
			if (_host.View is not null) RaiseChanged();
		}

		private FeatureFilter Filter(string key, Func<FeatureFilter> make)
		{
			if (!_filters.TryGetValue(key, out var filter))
				_filters[key] = filter = make();
			return filter;
		}

		// outlook.js's layers: the area fills, the three hatches, the area outlines, the hatched areas' outline.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var layers = new List<StyleLayer>();
			var ink = ColorRgba.FromHex(MapOverlayPaint.IsLightTheme(_host) ? "#1E1E1ED9" : "#EBEBEBE6");
			// The previous issuance is independent of the drawn one (a held step clears the main outlook while it fetches).
			if (_outlook is not { Url: not null } outlook) return PreviousLayers(ink);
			const string layer = GeoJsonSource.DefaultLayerName;
			var hatching = outlook.HatchingVisible;

			foreach (var fill in _fills)
			{
				layers.Add(new FillStyleLayer($"anvil-outlook-fill-{fill}", OutlookSource, layer, OutlookColor(fill, SpcOutlookMap.FallbackFill))
				{
					Filter = Filter("fill " + fill, () => FeatureFilter.All(FeatureFilter.Is("_k", "area"), FeatureFilter.Is("fill", fill))),
					Opacity = outlook.Opacity,
				});
			}
			foreach (var (rank, hatch) in new[] { (1, HatchCig1), (2, HatchCig2), (3, HatchCig3) })
			{
				layers.Add(new FillStyleLayer($"anvil-outlook-sig{rank}", OutlookSource, layer, ink)
				{
					Filter = hatching ? Filter("sig" + rank, () => FeatureFilter.Is("_k", "sig" + rank)) : None,
					Opacity = outlook.HatchOpacity,
					Hatch = hatch,
				});
			}
			foreach (var stroke in _strokes)
			{
				layers.Add(new LineStyleLayer($"anvil-outlook-line-{stroke}", OutlookSource, layer, OutlookColor(stroke, SpcOutlookMap.FallbackStroke), 1.5)
				{
					Filter = Filter("stroke " + stroke, () => FeatureFilter.All(FeatureFilter.Is("_k", "area"), FeatureFilter.Is("stroke", stroke))),
				});
			}
			layers.Add(new LineStyleLayer("anvil-outlook-sig-line", OutlookSource, layer, ink, 1.5)
			{
				Filter = hatching ? Filter("sig", () => FeatureFilter.IsAnyOf("_k", "sig1", "sig2", "sig3")) : None,
				Opacity = outlook.HatchOpacity,
			});
			layers.AddRange(PreviousLayers(ink));
			return layers;
		}

		// The feed's colours are hex; anything else falls back, as outlook.js's coalesce.
		private static ColorRgba OutlookColor(string hex, string fallback)
		{
			try
			{
				return ColorRgba.FromHex(hex);
			}
			catch (Exception ex) when (ex is FormatException or ArgumentException)
			{
				return ColorRgba.FromHex(fallback);
			}
		}
	}
}
