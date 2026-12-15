// ===== THE PANES ON A HIGHER TILT (2026-12-15, docs/radar-tilts.md) =====
//
// The loop's frames are always the base tilt's. A pane on another tilt draws from that tilt's own files
// (MapRadarMirror.TiltFrames, which RadarTiltLoader fills), on a layer of its own ("anvil-radar-pane-<n>"):
//
//     pane on the base tilt    the shared product layers, as ever; its own layer is empty and hidden
//     pane on a higher tilt    its own layer alone
//
// - Its layer shows its tilt's cut for the shown frame. Until the first one is decoded it goes on showing what the pane
//   showed (the base tilt, or the tilt before), and between frames the last one stays, as everywhere else.
//   A frame whose volume has no such cut ("") shows nothing.
// - Only the products those panes draw are decoded (SRV: velocity until the storm motion is known, its stand-in after).
// - Every pane on the base tilt: nothing here decodes, ranks or changes anything.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using NativeMaps.Core.Styles;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	public sealed partial class MapOverlayRadar
	{
		// What a pane's own layer shows. IsOwn = a cut of the pane's tilt has been shown there (else it follows the base tilt).
		// AskedAt = when its tilt was picked, until that tilt first shows (the pick-to-screen time in the log).
		private readonly (MapImage? Image, bool IsOwn, long AskedAt)[] _tiltSlots = new (MapImage?, bool, long)[PaneLayoutInfo.MaxPanes];
		private readonly float?[] _tiltsApplied = new float?[PaneLayoutInfo.MaxPanes];

		private static string TiltLayerId(int pane) => $"anvil-radar-pane-{pane}";

		// The file a pane draws for the shown frame: null = not here yet, "" = its volume has no such cut.
		private string? PaneUrl(int pane) => _radar is { } radar ? radar.UrlAt(radar.PaneTilts[pane], radar.ShownIndex) : null;

		private void ClearTiltSlots() => Array.Clear(_tiltSlots);

		// A pane changed tilt.
		private void ApplyPaneTilts(NativeMapView view)
		{
			for (var pane = 0; pane < _tiltSlots.Length; pane++)
			{
				var tilt = _radar?.PaneTilts[pane];
				if (tilt == _tiltsApplied[pane]) continue;
				_tiltsApplied[pane] = tilt;
				_tiltSlots[pane] = tilt is null ? default : _tiltSlots[pane] with { AskedAt = Stopwatch.GetTimestamp() };
			}
			UpdateTiltSlots();
			RaiseChanged();
			ApplyPaneLayers(view);
			PumpDecodes();
			RefreshInspect();
		}

		// Each pane's own layer takes the shown frame's cut once it is decoded. True = a layer's image changed.
		private bool UpdateTiltSlots()
		{
			if (_radar is not { } radar) return false;
			var changed = false;
			for (var pane = 0; pane < _tiltSlots.Length; pane++)
			{
				if (radar.PaneTilts[pane] is not { } tilt) continue;
				var slot = _tiltSlots[pane];
				var product = radar.PaneProducts[pane];
				var url = PaneUrl(pane);
				if (url is { Length: 0 })
				{
					slot.Image = null;
					slot.IsOwn = true;
				}
				else if (url is not null && _frames.TryGetValue(url, out var images) && TryImage(images, product, out var image))
				{
					slot.Image = image;
					slot.IsOwn = true;
					if (slot.AskedAt != 0)
					{
						RadarDiagnostics.Log("tilt", "shown", ("pane", pane + 1), ("tilt", Math.Round(tilt, 2)), ("product", product),
							("ms", (long)Stopwatch.GetElapsedTime(slot.AskedAt).TotalMilliseconds));
						slot.AskedAt = 0;
					}
				}
				else if (!slot.IsOwn)
				{
					TryImage(_shown, product, out slot.Image);
				}
				changed |= !ReferenceEquals(slot.Image, _tiltSlots[pane].Image);
				_tiltSlots[pane] = slot;
			}
			return changed;
		}

		// A product's image, velocity standing in where SRV is not built. False = neither is decoded yet.
		private static bool TryImage(Dictionary<string, MapImage?> images, string product, out MapImage? image) =>
			images.TryGetValue(product, out image) && (image is not null || product != RadarProducts.StormRelativeVelocity.Id)
			|| product == RadarProducts.StormRelativeVelocity.Id && images.TryGetValue(RadarProducts.Velocity.Id, out image);

		// The higher tilts on screen, each with what its frames should have.
		private List<(float Tilt, List<RadarProduct> Wanted, HashSet<string> Inspected)> VisibleTilts()
		{
			var tilts = new List<(float, List<RadarProduct>, HashSet<string>)>();
			if (_radar is not { } radar) return tilts;
			foreach (var tilt in radar.PaneTilts.Take(_viewModel.Radar.PaneLayout.PaneCount()).OfType<float>().Distinct())
			{
				var ids = TiltProducts(tilt);
				var wanted = ids.Select(id => id == RadarProducts.StormRelativeVelocity.Id && radar.StormMotion is null ? RadarProducts.Velocity.Id : id)
					.Distinct().Select(RadarProducts.Find).OfType<RadarProduct>().ToList();
				tilts.Add((tilt, wanted, InspectedProducts(ids)));
			}
			return tilts;
		}

		private List<string> TiltProducts(float tilt) => _radar!.PaneProducts.Take(_viewModel.Radar.PaneLayout.PaneCount())
			.Where((_, pane) => _radar.PaneTilts[pane] == tilt).ToList();

		// From this rank on, a decode may not take the decoder kept for a shown frame still on its way.
		private const int FirstRankBehindShown = 3;

		// The order while a higher tilt is up: 0 the base tilt's shown frame, 1 the tilts' shown frame, 2 the rest of the loop
		// (and any product a base pane shows), 3 the tilts' other frames, 4 what the loop builds ahead.
		private int BaseRank(int index, string url, bool isFilled, List<RadarProduct> lacks)
		{
			if (index == _radar!.ShownIndex && !_frames.ContainsKey(url)) return 0;
			return !isFilled || lacks.Any(p => VisibleProducts().Contains(p.Id)) ? 2 : 4;
		}

		// A higher tilt on screen whose file for the shown frame is not here yet: its picture is being waited for.
		private bool IsShownTiltAwaited(List<(float Tilt, List<RadarProduct> Wanted, HashSet<string> Inspected)> tilts) =>
			_radar is { } radar && tilts.Any(tilt => radar.UrlAt(tilt.Tilt, radar.ShownIndex) is null);

		// The tilt's next frame to decode when it comes before `best`, in play order from the shown one.
		private ((int, int) Best, string Url, List<RadarProduct> Missing)? NextTiltDecode(
			(float Tilt, List<RadarProduct> Wanted, HashSet<string> Inspected) tilt, (int, int) best)
		{
			((int, int), string, List<RadarProduct>)? next = null;
			if (_radar is not { } radar || !radar.TiltFrames.TryGetValue(tilt.Tilt, out var urls)) return null;
			for (var i = 0; i < urls.Count; i++)
			{
				var place = i >= radar.ShownIndex ? i - radar.ShownIndex : i - radar.ShownIndex + urls.Count;
				var rank = (place == 0 ? 1 : FirstRankBehindShown, place);
				if (rank.CompareTo(best) >= 0 || urls[i] is not { Length: > 0 } url) continue;
				if (MissingProducts(url, tilt.Wanted, tilt.Inspected) is not { Count: > 0 } lacks) continue;
				best = rank;
				next = (rank, url, lacks);
			}
			return next;
		}

		// With no visible pane on the base tilt: per frame, whether the first pane's picture is decoded. Null otherwise.
		private bool[]? TiltReady()
		{
			if (_radar is not { } radar || radar.PaneTilts[0] is not { } tilt || VisibleProducts().Count > 0) return null;
			var ready = new bool[radar.Frames.Count];
			for (var i = 0; i < ready.Length; i++)
			{
				ready[i] = radar.UrlAt(tilt, i) is { } url
					&& (url.Length == 0 || _frames.TryGetValue(url, out var images) && TryImage(images, radar.PaneProducts[0], out _));
			}
			return ready;
		}

		// The frame line in the diagnostics file is the loop's own; a higher tilt's decode gets this one.
		private void LogTiltFrame(string url, List<RadarProduct> products, DecodeMeasure? measure, double roundMs)
		{
			if (measure is null || IndexOfFrame(url) >= 0) return;
			RadarDiagnostics.Log("tilt", "decode", ("file", Path.GetFileName(url)), ("products", string.Join("+", products.Select(p => p.Id))),
				("waitMs", (int)measure.WaitMs), ("readMs", (int)measure.ReadMs), ("decodeMs", (int)measure.DecodeMs), ("roundMs", (int)roundMs));
		}
	}
}
