// ===== NATIVE-MAP (bolt-on) SPC outlook, 2026-11-30 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// NativeMaps draws the SPC outlook from the same cached file the page fetches, with outlook.js's look:
//
//     areas     filled in each area's own SPC colour at the section's opacity, outlined 1.5 px in its own stroke
//     CIG1      dashed "/"    hatched in the hatch ink (theme: light on dark, dark on light), the groups clipped into
//     CIG2      solid "\"     rings so each shows only its own band, and every hatched area outlined in the ink;
//     CIG3      cross-hatch   the legend's Show box and slider hide and fade all of it
//     no areas  SPC's own sentence across CONUS (NativeMapHost's overlay), as spc.noaa.gov
//
// • WHAT it draws is MapService.Outlook (MapOutlookMirror): the page's showOutlook / clearOutlook / opacity / hatching
//   commands, so both outlook sections (ForeCast, PastCast) feed both maps. The file is prepared by SpcOutlookMap
//   (the CIG clip, the kinds, the colours used), then given to the source.
// • COLOURS ARE DATA (the feed's own fill and stroke). NativeMaps colours a layer with one colour, so the file's areas
//   get one fill and one outline layer per colour it uses; a new file can bring new layers.
// • ORDER: at the bottom of the overlays, over the tropical zones (outlook.js sits just under the place labels).
// • NOT YET: the previous issuance's faint dashed outline (ForeCast's Cycle stepper) waits for NativeMaps' dashed lines.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeOutlookSource = "anvil-outlook";
		private const float NativeHatchTile = 28;
		private const float NativeHatchWidth = 1.6f;

		private static readonly FillHatch NativeHatchCig1 = new(NativeHatchTile, NativeHatchWidth, HatchLines.ForwardDashed);
		private static readonly FillHatch NativeHatchCig2 = new(NativeHatchTile, NativeHatchWidth, HatchLines.Backward);
		private static readonly FillHatch NativeHatchCig3 = new(NativeHatchTile, NativeHatchWidth, HatchLines.Forward | HatchLines.Backward);
		private static readonly FeatureFilter NativeOutlookNone = FeatureFilter.Is("_k", "");

		private readonly GeoJsonSource _nativeOutlook = new();
		private MapOutlookMirror? _nativeOutlookMirror;

		// The drawn file's colours, and the filters for them (kept per file, so restyling keeps the tiles).
		private IReadOnlyList<string> _nativeOutlookFills = [];
		private IReadOnlyList<string> _nativeOutlookStrokes = [];
		private readonly Dictionary<string, FeatureFilter> _nativeOutlookFilters = new();
		private int _nativeOutlookVersion;

		// Called once from InitNativeMap.
		private void InitNativeOutlook()
		{
			if (_mapService is not MapService { Outlook: var outlook }) return;
			_nativeOutlookMirror = outlook;
			outlook.Post = change =>
			{
				if (DispatcherQueue.HasThreadAccess) change();
				else DispatcherQueue.TryEnqueue(() => change());
			};
			outlook.PropertyChanged += (_, e) =>
			{
				if (NativeMapHost.View is not { } view) return;
				if (e.PropertyName == nameof(MapOutlookMirror.Url))
					_ = ReadNativeOutlookAsync();
				else
					view.MapStyle = ComposeNativeStyle();
			};
			// The hatch ink and the county names follow the app's theme.
			NativeMapHost.ActualThemeChanged += (_, _) =>
			{
				if (NativeMapHost.View is { } view) view.MapStyle = ComposeNativeStyle();
			};
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private async Task StartNativeOutlookAsync(NativeMapView view)
		{
			view.AddSource(NativeOutlookSource, _nativeOutlook);
			await ReadNativeOutlookAsync();
		}

		private void StopNativeOutlook(NativeMapView view) => view.RemoveSource(NativeOutlookSource);

		// The page loads https://spcoutlooks/<file>; the same file sits in SpcOutlookService's cache folder.
		private async Task ReadNativeOutlookAsync()
		{
			var version = ++_nativeOutlookVersion;
			var url = _nativeOutlookMirror?.Url;
			var path = Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_spcOutlookService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;
			SpcOutlookMap.Prepared? prepared = null;
			try
			{
				if (path is not null && File.Exists(path))
				{
					var text = await File.ReadAllTextAsync(path);
					prepared = await Task.Run(() => SpcOutlookMap.Prepare(text));
				}
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
				or InvalidOperationException or FormatException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the outlook file");
			}
			if (version != _nativeOutlookVersion) return; // a newer outlook was asked for meanwhile

			if (prepared is null)
			{
				_nativeOutlook.Clear();
				_nativeOutlookFills = _nativeOutlookStrokes = [];
				NativeMapHost.OutlookNote = null;
			}
			else
			{
				_nativeOutlook.SetData(prepared.GeoJson);
				_nativeOutlookFills = prepared.Fills;
				_nativeOutlookStrokes = prepared.Strokes;
				NativeMapHost.OutlookNote = prepared.NoteText;
				_logger.LogInformation("NativeMaps outlook: {Count} shapes, {Fills} colours", _nativeOutlook.ShapeCount, prepared.Fills.Count);
			}
			_nativeOutlookFilters.Clear();
			if (NativeMapHost.View is { } view) view.MapStyle = ComposeNativeStyle();
		}

		private FeatureFilter NativeOutlookFilter(string key, Func<FeatureFilter> make)
		{
			if (!_nativeOutlookFilters.TryGetValue(key, out var filter))
				_nativeOutlookFilters[key] = filter = make();
			return filter;
		}

		// outlook.js's layers: the area fills, the three hatches, the area outlines, the hatched areas' outline.
		private List<StyleLayer> NativeOutlookLayers()
		{
			var layers = new List<StyleLayer>();
			if (_nativeOutlookMirror is not { Url: not null } outlook) return layers;
			const string layer = GeoJsonSource.DefaultLayerName;
			var ink = ColorRgba.FromHex(NativeIsLightTheme ? "#1E1E1ED9" : "#EBEBEBE6");
			var hatching = outlook.HatchingVisible;

			foreach (var fill in _nativeOutlookFills)
			{
				layers.Add(new FillStyleLayer($"anvil-outlook-fill-{fill}", NativeOutlookSource, layer, NativeOutlookColor(fill, SpcOutlookMap.FallbackFill))
				{
					Filter = NativeOutlookFilter("fill " + fill, () => FeatureFilter.All(FeatureFilter.Is("_k", "area"), FeatureFilter.Is("fill", fill))),
					Opacity = outlook.Opacity,
				});
			}
			foreach (var (rank, hatch) in new[] { (1, NativeHatchCig1), (2, NativeHatchCig2), (3, NativeHatchCig3) })
			{
				layers.Add(new FillStyleLayer($"anvil-outlook-sig{rank}", NativeOutlookSource, layer, ink)
				{
					Filter = hatching ? NativeOutlookFilter("sig" + rank, () => FeatureFilter.Is("_k", "sig" + rank)) : NativeOutlookNone,
					Opacity = outlook.HatchOpacity,
					Hatch = hatch,
				});
			}
			foreach (var stroke in _nativeOutlookStrokes)
			{
				layers.Add(new LineStyleLayer($"anvil-outlook-line-{stroke}", NativeOutlookSource, layer, NativeOutlookColor(stroke, SpcOutlookMap.FallbackStroke), 1.5)
				{
					Filter = NativeOutlookFilter("stroke " + stroke, () => FeatureFilter.All(FeatureFilter.Is("_k", "area"), FeatureFilter.Is("stroke", stroke))),
				});
			}
			layers.Add(new LineStyleLayer("anvil-outlook-sig-line", NativeOutlookSource, layer, ink, 1.5)
			{
				Filter = hatching ? NativeOutlookFilter("sig", () => FeatureFilter.IsAnyOf("_k", "sig1", "sig2", "sig3")) : NativeOutlookNone,
				Opacity = outlook.HatchOpacity,
			});
			return layers;
		}

		// The feed's colours are hex; anything else falls back, as outlook.js's coalesce.
		private static ColorRgba NativeOutlookColor(string hex, string fallback)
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
