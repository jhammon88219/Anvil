// ===== WARNINGS AND WATCHES, NOWCAST AND PASTCAST (moved out of MainWindow 2026-12-09) =====
//
// NativeMaps draws the WARNINGS and WATCHES of both modes from the same cached files MapLibre fetches, each read straight
// from disk into a GeoJsonSource of its own, with the looks of warnings.js and watches.js (past-alerts.js reuses both):
//
//               fill             outline                            bottom to top (the .js sortKey)
//   warnings    0.05 x opacity   1.0 x opacity, 2.5/3.75/5 px by tier   FF, MA, SQ, SV, TO, then higher tier on top
//   watches     0.08 x opacity   0.9 x opacity, 2 px                    flood (FA/FL/FF), SV, TO
//
//   NowCast   WarningService / SpcWatchService's cache file    read on view load + every LastUpdated change (a refresh
//                                                              that pulled data, after the file is written)
//   PastCast  PastAlertService's warnings-* / watches-* file   read whenever the overlay's DataUrl changes (a loaded
//                                                              window), drawn only while t0 <= displayed frame < t1
//
// - Layers are appended AFTER the basemap theme's (watches under warnings, as in MapLibre), so changing them never
//   reloads the basemap. The ticks (ShowTornado...), the overall IsVisible and the Opacity slider re-style live.
// - Filters are made ONCE (NowCast) or once per frame time (PastCast) and kept: MapView compares filters as objects, so
//   an opacity change rebuilds nothing, and a new frame time only re-filters the overlay's tiles in place (MapView restyles
//   a cache whose layers didn't move, showing the old shapes until the new ones are ready, so playback doesn't blink).
// - The file read gate is shared with the tropical overlay (MainWindow makes it): one cached file read at a time.
// - THE FLY-TO (WarningsViewModel.FocusRequested: a NowCast tile's arrows, its state lines, a Warnings list row): the
//   camera glides to frame the warnings' box, and their outlines FLASH - a dashed ink line on a casing, the ruler's
//   theme pair, held 2 s then faded over 0.6 s (warnings.js flash() and map.js focusWarning, ported 2026-12-14). The
//   flash has its OWN source, filled from the request's geometry, so it shows even while that type is unticked.
// - CLICK: a click on a warning opens its text, on the map or in the pane's Selected Details section (MapOverlayStack
//   routes it by MapViewModel.AlertDetailsPlace). NowCast's text is in its file (CAP); PastCast's is the archived bulletin
//   of the polygon version clicked, fetched at the click (PastAlertService.FetchBulletinAsync).
//   A TORNADO or SEVERE THUNDERSTORM WATCH opens SPC's text and probabilities (2026-12-22), fetched at the click in both modes
//   (FetchWatchTextAsync, WatchPopup). Watches cover whole states, so they come after what lies in them: a warning, and a
//   mesoscale discussion, although that overlay is below this one. Flood watches have no text yet: a click falls through.
// - HOVER and SELECTED, for warnings (the user's pick, 2026-12-17: "Fill, then line"): the warning a click would open
//   fills with its own colour; the one whose text is on screen has a light line round it instead, under its own outline, so
//   the radar inside stays clear. The selected one is followed through its updates (its VTEC key), so PastCast's line moves
//   with the polygon as the frames play. With Inspect on nothing lights up: the radar is being read there.
//   Their layers are always present, matching nothing when there is none, so a hover only re-filters in place.
//   The selected one's outline is also where a dragged card's line ends (SelectedOutline), so that follows the updates too.
//   A watch is lit the same way, but whole, though its file has it county by county: the hover's fill is fainter (it covers
//   the storms), and the selected line runs round all its counties together. That edge is worked out (WatchOutline) into a
//   source of its own, again whenever the counties may have changed: a new frame, new data, a tick (UpdateWatchOutline).
// - NOT YET: drawing under the basemap's boundaries as MapLibre does.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Controls.Composites;
using Anvil.Models;
using Anvil.Services;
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
	/// <summary>Warnings and watches, NowCast's and PastCast's. See the file header.</summary>
	public sealed class MapOverlayAlerts : MapOverlay
	{
		private readonly MapViewModel _viewModel;
		private readonly ISpcWatchService _spcWatchService;
		private readonly IWarningService _warningService;
		private readonly IPastAlertService _pastAlertService;
		private readonly NativeMapHost _host;
		private readonly ILogger _logger;

		/// <param name="readGate">One cached file read at a time, shared with the tropical overlay.</param>
		public MapOverlayAlerts(MapViewModel viewModel, ISpcWatchService spcWatchService, IWarningService warningService,
			IPastAlertService pastAlertService, NativeMapHost host, SemaphoreSlim readGate, ILogger logger)
		{
			_viewModel = viewModel;
			_spcWatchService = spcWatchService;
			_warningService = warningService;
			_pastAlertService = pastAlertService;
			_host = host;
			_read = readGate;
			_logger = logger;
			Init();
		}

		// What a kind of alert looks like. Kinds run bottom to top; each is named by the tick that shows it (TO, SV, FF for
		// the flood row, MA) and lists the phenom codes it draws. One outline width = no tiers.
		private sealed record NativeAlertLook(
			(string Tick, string[] Phenoms, string Color)[] Kinds, double FillOpacity, double LineOpacity, double[] TierWidths);

		// warnings.js. The colours are WarningsViewModel's (the same literals).
		private static readonly NativeAlertLook NativeWarningLook = new(
			[
				("FF", ["FF"], WarningsViewModel.FlashFloodFill),
				("MA", ["MA"], WarningsViewModel.MarineFill),
				("SQ", ["SQ"], WarningsViewModel.SnowSquallFill),
				("SV", ["SV"], WarningsViewModel.SevereFill),
				("TO", ["TO"], WarningsViewModel.TornadoFill),
			],
			FillOpacity: 0.05, LineOpacity: 1.0, TierWidths: [2.5, 3.75, 5]);

		// watches.js. Its TO and SV are WatchesViewModel's (the Alerts rows' swatches read the same); flood is WatchFlood's.
		private static readonly NativeAlertLook NativeWatchLook = new(
			[
				("FF", ["FA", "FL", "FF"], WatchFlood.Color),
				("SV", ["SV"], WatchesViewModel.WatchSevereColor),
				("TO", ["TO"], WatchesViewModel.WatchTornadoColor),
			],
			FillOpacity: 0.08, LineOpacity: 0.9, TierWidths: [2]);

		// The hovered fill, over the resting 0.05, and the selected line: wider than the warning's own outline by 3 px each side,
		// its casing by 1.5 more (mock-up board E, look 2).
		private const double HoverFillOpacity = 0.24;

		// A watch's: a whole region lights up, with the radar under it.
		private const double WatchHoverFillOpacity = 0.10;
		private const double SelectedLineExtra = 6;
		private const double SelectedCasingExtra = 3;
		private const double SelectedCasingOpacity = 0.55;

		// One overlay on the native map: its source, its look, the view model with its ticks and opacity, where its file
		// is, and (PastCast) the moment it shows.
		private sealed class NativeAlertOverlay(string sourceName, string idPrefix, NativeAlertLook look,
			PhenomOverlayViewModel viewModel, string reloadOn, Func<string?> filePath, Func<DateTimeOffset?>? frameTime = null,
			Func<bool>? wholeWindowWhenNoFrame = null)
		{
			// PastCast Reports only: no frame to follow, so the whole range is drawn.
			private bool WholeWindow() => wholeWindowWhenNoFrame?.Invoke() == true;

			private (long? Time, Dictionary<(string, int?), FeatureFilter> Filters)? _filters;

			public string SourceName => sourceName;

			public string What => idPrefix;

			/// <summary>Whether this overlay draws warnings (NowCast's or PastCast's), not watches.</summary>
			public bool IsWarnings => look == NativeWarningLook;

			public GeoJsonSource Source { get; } = new();

			public PhenomOverlayViewModel ViewModel => viewModel;

			/// <summary>The view-model property that means "the file changed: read it again".</summary>
			public string ReloadOn => reloadOn;

			public string? FilePath => filePath();

			public bool IsTimed => frameTime != null;

			// Only the ticked kinds, and nothing while the overlay is hidden (IsVisible folds in its mode being on and any
			// kind being ticked) or, for PastCast, before there is a frame to show.
			public IEnumerable<StyleLayer> Layers(WarningMark? hoveredMark, WarningMark? selectedMark, WatchMark? hoveredWatch,
				(ColorRgba Ink, ColorRgba Casing) line)
			{
				if (!viewModel.IsVisible || Filters() is not { } filters) yield break;
				var shown = look.Kinds.Where(k => IsTicked(k.Tick)).ToList();

				foreach (var (tick, _, color) in shown)
				{
					yield return new FillStyleLayer($"{idPrefix}-fill-{tick}", sourceName, GeoJsonSource.DefaultLayerName, ColorRgba.FromHex(color))
					{
						Filter = filters[(tick, null)],
						Opacity = look.FillOpacity * viewModel.Opacity,
					};
				}

				// Hovered and selected, between the fills and the outlines. Full strength whatever the opacity slider says: they
				// are feedback, not data. The selected one is not filled while hovered, or the click would seem to do nothing.
				if (IsWarnings)
				{
					var selectedHovered = hoveredMark?.IsSameWarning(selectedMark, sameVersion: DrawsEveryVersion(_filters?.Time)) == true;
					_hovered = Find(_hovered, selectedHovered ? null : hoveredMark);
					_selected = Find(_selected, selectedMark);
					var fill = look.Kinds.FirstOrDefault(k => k.Phenoms.Contains(_hovered.Mark?.Phenom)).Color ?? look.Kinds[0].Color;
					yield return new FillStyleLayer($"{idPrefix}-hover", sourceName, GeoJsonSource.DefaultLayerName, ColorRgba.FromHex(fill))
						{ Filter = _hovered.Any, Opacity = HoverFillOpacity };
					for (var tier = 0; tier < look.TierWidths.Length; tier++)
					{
						yield return new LineStyleLayer($"{idPrefix}-selected-casing-{tier}", sourceName, GeoJsonSource.DefaultLayerName,
							line.Casing, look.TierWidths[tier] + SelectedLineExtra + SelectedCasingExtra)
							{ Filter = _selected.Tiers[tier], Opacity = SelectedCasingOpacity };
						yield return new LineStyleLayer($"{idPrefix}-selected-line-{tier}", sourceName, GeoJsonSource.DefaultLayerName,
							line.Ink, look.TierWidths[tier] + SelectedLineExtra)
							{ Filter = _selected.Tiers[tier] };
					}
				}
				else
				{
					var watch = hoveredWatch?.Source == sourceName ? hoveredWatch : null;
					var fill = look.Kinds.FirstOrDefault(k => k.Phenoms.Contains(watch?.Phenom)).Color ?? look.Kinds[0].Color;
					yield return new FillStyleLayer($"{idPrefix}-hover", sourceName, GeoJsonSource.DefaultLayerName, ColorRgba.FromHex(fill))
						{ Filter = HoveredWatchFilter(watch, _filters?.Time), Opacity = WatchHoverFillOpacity };
					yield return new LineStyleLayer($"{idPrefix}-selected-casing", WatchOutlineSource, GeoJsonSource.DefaultLayerName,
						line.Casing, look.TierWidths[0] + SelectedLineExtra + SelectedCasingExtra) { Opacity = SelectedCasingOpacity };
					yield return new LineStyleLayer($"{idPrefix}-selected-line", WatchOutlineSource, GeoJsonSource.DefaultLayerName,
						line.Ink, look.TierWidths[0] + SelectedLineExtra);
				}

				foreach (var (tick, _, color) in shown)
				{
					for (var tier = 0; tier < look.TierWidths.Length; tier++)
					{
						yield return new LineStyleLayer($"{idPrefix}-line-{tick}-{tier}", sourceName, GeoJsonSource.DefaultLayerName,
							ColorRgba.FromHex(color), look.TierWidths[tier])
						{
							Filter = filters[(tick, tier)],
							Opacity = look.LineOpacity * viewModel.Opacity,
						};
					}
				}

				// A mark of another overlay, or of a type that is not ticked, matches nothing here.
				MarkFilters Find(MarkFilters kept, WarningMark? mark)
				{
					if (mark is not null && (mark.Source != sourceName || !shown.Any(k => k.Phenoms.Contains(mark.Phenom)))) mark = null;
					return kept.Mark == mark && kept.Time == _filters?.Time ? kept : MakeMarkFilters(mark, _filters?.Time);
				}
			}

			private bool IsTicked(string tick) => tick switch
			{
				"TO" => viewModel.ShowTornado,
				"SV" => viewModel.ShowSevere,
				"FF" => viewModel.ShowFlashFlood,
				"SQ" => viewModel.SnowSquallOn,
				_ => viewModel.ShowMarine,
			};

			/// <summary>The warning's rings as they are drawn now; empty while it is not drawn (hidden, unticked, not in effect at
			/// this frame, or another overlay's). The same test as the selected line's filter, MakeMarkFilters.</summary>
			public IReadOnlyList<IReadOnlyList<GeoPoint>> Outline(WarningMark mark)
			{
				if (mark.Source != sourceName || !viewModel.IsVisible || Filters() is null
					|| !look.Kinds.Any(k => k.Phenoms.Contains(mark.Phenom) && IsTicked(k.Tick))) return [];
				var time = _filters?.Time;
				return Source.GetOutlines(properties =>
					WarningMark.From(sourceName, properties)?.IsSameWarning(mark, DrawsEveryVersion(time)) == true
					&& IsInEffect(properties, time));
			}

			/// <summary>The rings of the watch's counties as they are drawn now; empty while it is not drawn, as for a warning.</summary>
			public IReadOnlyList<IReadOnlyList<GeoPoint>> CountyRings(WatchMark mark)
			{
				if (mark.Source != sourceName || !viewModel.IsVisible || Filters() is null
					|| !look.Kinds.Any(k => k.Phenoms.Contains(mark.Phenom) && IsTicked(k.Tick))) return [];
				var time = _filters?.Time;
				return Source.GetOutlines(properties => mark.IsPart(properties) && IsInEffect(properties, time));
			}

			// The filters' InEffect, for one shape's properties.
			private static bool IsInEffect(IReadOnlyDictionary<string, object> properties, long? time)
			{
				return time is not { } t || (Number("t0") <= t && t < Number("t1"));

				// NaN (no such number) compares false, as the filter does.
				double Number(string key) =>
					properties.TryGetValue(key, out var value) ? value switch { long whole => whole, double part => part, _ => double.NaN } : double.NaN;
			}

			private (WatchMark? Mark, long? Time, FeatureFilter Filter)? _hoveredWatch;

			// Kept while the watch and the frame time stay, as the warnings' are.
			private FeatureFilter HoveredWatchFilter(WatchMark? mark, long? time)
			{
				if (_hoveredWatch is { } kept && kept.Mark == mark && kept.Time == time) return kept.Filter;
				var filter = mark is null
					? NoneFilter
					: InEffect(FeatureFilter.All(FeatureFilter.Is("phenom", mark.Phenom), FeatureFilter.Is(mark.KeyName, mark.Key)), time);
				_hoveredWatch = (mark, time, filter);
				return filter;
			}

			// The filters of one hovered or selected warning: all of it, and per tier (its outline's width). Kept while the warning
			// and the frame time stay, as the kinds' are.
			private sealed record MarkFilters(WarningMark? Mark, long? Time, FeatureFilter Any, FeatureFilter[] Tiers);

			private static readonly FeatureFilter NoneFilter = FeatureFilter.Is("phenom", "");

			private MarkFilters _hovered = MakeNoMark(look);
			private MarkFilters _selected = MakeNoMark(look);

			// PastCast with no frame to follow: the whole range is on the map, each warning in all its versions.
			private bool DrawsEveryVersion(long? time) => IsTimed && time is null;

			private static MarkFilters MakeNoMark(NativeAlertLook look) =>
				new(null, null, NoneFilter, look.TierWidths.Select(_ => NoneFilter).ToArray());

			private MarkFilters MakeMarkFilters(WarningMark? mark, long? time)
			{
				if (mark is null) return MakeNoMark(look) with { Time = time };
				FeatureFilter any;
				if (mark.VtecKey.Length == 0)
					any = FeatureFilter.Is("cap_id", mark.CapId);
				// The whole range is drawn, so every version of the warning at once: only the one clicked.
				else if (DrawsEveryVersion(time))
					any = FeatureFilter.All(FeatureFilter.Is("vtec_key", mark.VtecKey), FeatureFilter.Is("product_id", mark.ProductId));
				else
					any = InEffect(FeatureFilter.Is("vtec_key", mark.VtecKey), time);
				return new MarkFilters(mark, time, any,
					Enumerable.Range(0, look.TierWidths.Length).Select(tier => OfTier(any, tier)).ToArray());
			}

			// Kept until the frame time moves (NowCast: forever), so an unchanged filter is the same object.
			private Dictionary<(string, int?), FeatureFilter>? Filters()
			{
				long? time = null;
				if (frameTime != null)
				{
					// Reports only has no frame: draw every alert of the range (no time filter, as NowCast).
					if (frameTime() is { } frame) time = frame.ToUnixTimeMilliseconds();
					else if (!WholeWindow()) return null;
				}
				if (_filters is not { } kept || kept.Time != time)
					_filters = kept = (time, MakeFilters(time));
				return kept.Filters;
			}

			// Per kind: one filter for the fill and one per tier for the outline. With tiers, tier 0 is anything not 1 or 2
			// (WarningService.ThreatTier). With a time, only what was in effect then: t0 <= time < t1 (Unix ms, as
			// PastAlertService writes them).
			private Dictionary<(string, int?), FeatureFilter> MakeFilters(long? time)
			{
				var filters = new Dictionary<(string, int?), FeatureFilter>();
				foreach (var (tick, phenoms, _) in look.Kinds)
				{
					var kind = FeatureFilter.IsAnyOf("phenom", phenoms);
					filters[(tick, null)] = InEffect(kind, time);
					for (var tier = 0; tier < look.TierWidths.Length; tier++)
						filters[(tick, tier)] = InEffect(OfTier(kind, tier), time);
				}
				return filters;
			}

			private FeatureFilter OfTier(FeatureFilter filter, int tier) => look.TierWidths.Length == 1
				? filter
				: FeatureFilter.All(filter, tier == 0
					? FeatureFilter.Not(FeatureFilter.Any(FeatureFilter.Is("threat_tier", 1), FeatureFilter.Is("threat_tier", 2)))
					: FeatureFilter.Is("threat_tier", tier));

			private static FeatureFilter InEffect(FeatureFilter filter, long? time) => time is not { } t
				? filter
				: FeatureFilter.All(filter,
					FeatureFilter.Compare("t0", Comparison.LessOrEqual, t),
					FeatureFilter.Compare("t1", Comparison.Greater, t));
		}

		// Bottom to top: watches under warnings, NowCast's then PastCast's (only one mode draws at a time).
		private NativeAlertOverlay[] _alerts = [];

		// One file read at a time: each read takes its file as it is then, so the last one to run shows the newest data.
		private readonly SemaphoreSlim _read;

		// From the constructor.
		private void Init()
		{
			var past = _viewModel.PastAlerts;
			_alerts =
			[
				new("anvil-watches", "anvil-watch", NativeWatchLook, _viewModel.Watches, nameof(WatchesViewModel.LastUpdated),
					// No file until a fetch has worked in this run: before that it is an earlier run's, and its ended watches
					// flashed on the map at launch (2026-12-15). A later failure keeps this run's last good file.
					() => _viewModel.Watches.LastUpdated is null ? null
						: Path.Combine(_spcWatchService.CacheDirectory, SpcWatchService.CacheFileName)),
				new("anvil-warnings", "anvil-warning", NativeWarningLook, _viewModel.Warnings, nameof(WarningsViewModel.LastUpdated),
					// As the watches: an earlier run's warnings have almost surely ended.
					() => _viewModel.Warnings.LastUpdated is null ? null
						: Path.Combine(_warningService.CacheDirectory, WarningService.CacheFileName)),
				new("anvil-past-watches", "anvil-past-watch", NativeWatchLook, past.Watches, nameof(PastPhenomOverlay.DataUrl),
					() => PastAlertFile(past.Watches.DataUrl), () => past.FrameTime, () => past.ShowsWholeWindow),
				new("anvil-past-warnings", "anvil-past-warning", NativeWarningLook, past.Warnings, nameof(PastPhenomOverlay.DataUrl),
					() => PastAlertFile(past.Warnings.DataUrl), () => past.FrameTime, () => past.ShowsWholeWindow),
			];

			foreach (var overlay in _alerts)
			{
				overlay.ViewModel.PropertyChanged += (_, e) =>
				{
					if (_host.View is null) return;
					if (e.PropertyName == overlay.ReloadOn)
						_ = ReadFileAsync(overlay);
					else if (IsAlertLookProperty(e.PropertyName))
					{
						if (!overlay.IsWarnings) UpdateWatchOutline();
						RaiseChanged();
					}
				};
			}
			past.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName is nameof(PastAlertsViewModel.FrameTime) or nameof(PastAlertsViewModel.ShowsWholeWindow)
					&& _host.View is not null)
				{
					UpdateWatchOutline();
					RaiseChanged();
				}
			};
			_viewModel.Warnings.FocusRequested += OnWarningFocusRequested;
		}

		// -- THE FLY-TO AND ITS FLASH (see the file header) --

		private const string FlashSource = "anvil-warning-flash";
		private const double FocusMaxZoom = 9;
		private static readonly TimeSpan FocusGlide = TimeSpan.FromMilliseconds(800);
		private static readonly TimeSpan FlashHold = TimeSpan.FromMilliseconds(2000);
		private static readonly TimeSpan FlashFade = TimeSpan.FromMilliseconds(600);
		private static readonly TimeSpan FlashFadeStep = TimeSpan.FromMilliseconds(100);
		private static readonly float[] FlashDashes = [2, 1.5f];

		private readonly GeoJsonSource _flash = new();
		private readonly Stopwatch _flashClock = new();
		private DispatcherQueueTimer? _flashTimer;
		private double _flashOpacity; // 0 = no flash drawn

		// Raised on the UI thread (a tile's click, a list row's click). The padding keeps the box clear of the panes on the
		// left (up to 520 px, as map.js did); zoom 9 at most, so one small warning isn't framed at street level.
		private void OnWarningFocusRequested(object? sender, WarningFocus focus)
		{
			if (_host.View is not { } view) return;
			// A NaN box fails these as well.
			if (!(focus.West <= focus.East) || !(focus.South <= focus.North)) return;
			var left = Math.Min(520, Math.Round(view.ActualWidth * 0.35));
			view.FitBounds(new GeoPoint(focus.West, focus.South), new GeoPoint(focus.East, focus.North),
				new ViewPadding(left, 90, 90, 90), FocusMaxZoom, FocusGlide);
			StartFlash(focus.GeometryJson);
		}

		// A new flash replaces one still showing: the clock starts over.
		private void StartFlash(string geometryJson)
		{
			_flash.SetData(geometryJson);
			_flashOpacity = 1;
			_flashClock.Restart();
			if (_flashTimer is null)
			{
				_flashTimer = _host.DispatcherQueue.CreateTimer();
				_flashTimer.Tick += OnFlashTick;
			}
			_flashTimer.Stop();
			_flashTimer.Interval = FlashHold;
			_flashTimer.Start();
			RaiseChanged();
		}

		// The first tick ends the hold; then a step every FlashFadeStep lowers the opacity until the fade is done.
		private void OnFlashTick(DispatcherQueueTimer timer, object args)
		{
			var fade = (_flashClock.Elapsed - FlashHold) / FlashFade;
			if (fade >= 1)
			{
				EndFlash();
				return;
			}
			timer.Interval = FlashFadeStep;
			var opacity = fade <= 0 ? 1 : 1 - fade;
			if (opacity == _flashOpacity) return;
			_flashOpacity = opacity;
			RaiseChanged();
		}

		private void EndFlash()
		{
			_flashTimer?.Stop();
			if (_flashOpacity <= 0) return;
			_flashOpacity = 0;
			_flash.Clear();
			RaiseChanged();
		}

		// On top of every alert: the dark casing, then the dashed ink (the ruler's pair, MapOverlayScope).
		private IEnumerable<StyleLayer> FlashLayers()
		{
			if (_flashOpacity <= 0) yield break;
			var (ink, casing) = MapOverlayPaint.MarkInk(_host);
			const string layer = GeoJsonSource.DefaultLayerName;
			yield return new LineStyleLayer("anvil-warning-flash-casing", FlashSource, layer, casing, 7)
				{ Opacity = 0.55 * _flashOpacity };
			yield return new LineStyleLayer("anvil-warning-flash-ink", FlashSource, layer, ink, 3)
				{ Opacity = _flashOpacity, Dashes = FlashDashes };
		}

		private static bool IsAlertLookProperty(string? name) =>
			name is nameof(PhenomOverlayViewModel.IsVisible) or nameof(PhenomOverlayViewModel.Opacity)
				or nameof(PhenomOverlayViewModel.ShowTornado) or nameof(PhenomOverlayViewModel.ShowSevere)
				or nameof(PhenomOverlayViewModel.ShowFlashFlood) or nameof(PhenomOverlayViewModel.ShowMarine)
				or nameof(PhenomOverlayViewModel.ShowSnowSquall);

		// The page loads https://pastalerts/<file>; the same file sits in PastAlertService's cache folder. Empty = no window.
		private string? PastAlertFile(string url) =>
			Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? Path.Combine(_pastAlertService.CacheDirectory, Path.GetFileName(uri.AbsolutePath))
				: null;

		public override async Task StartAsync(NativeMapView view)
		{
			foreach (var overlay in _alerts)
				view.AddSource(overlay.SourceName, overlay.Source);
			view.AddSource(FlashSource, _flash);
			view.AddSource(WatchOutlineSource, _watchOutlineShape);
			foreach (var overlay in _alerts)
				await ReadFileAsync(overlay);
		}

		public override void Stop(NativeMapView view)
		{
			foreach (var overlay in _alerts)
				view.RemoveSource(overlay.SourceName);
			// Quietly: no style rebuild for a view that is going.
			_flashTimer?.Stop();
			_flashOpacity = 0;
			_flash.Clear();
			view.RemoveSource(FlashSource);
			view.RemoveSource(WatchOutlineSource);
		}

		// No file (never fetched, or no replay loaded) = nothing to draw. A file that can't be read or parsed leaves the
		// last shapes up: the next refresh or load tries again.
		private async Task ReadFileAsync(NativeAlertOverlay overlay)
		{
			await _read.WaitAsync();
			try
			{
				if (overlay.FilePath is not { } path || !File.Exists(path))
				{
					overlay.Source.Clear();
					if (!overlay.IsWarnings) UpdateWatchOutline();
					return;
				}
				var bytes = await File.ReadAllBytesAsync(path);
				await Task.Run(() => overlay.Source.SetData(bytes));
				_logger.LogInformation("NativeMaps {What}: {Count} shapes", overlay.What, overlay.Source.ShapeCount);
				// The new data redraws itself; a dragged card's line has to be told its alert may have a new shape.
				if (!overlay.IsWarnings) UpdateWatchOutline();
				_host.RefreshPopupOutline();
			}
			catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
			{
				_logger.LogWarning(ex, "NativeMaps could not read the {What} file", overlay.What);
			}
			finally
			{
				_read.Release();
			}
		}

		// A click on warning polygons: the topmost one's text. NowCast's carry their text (from CAP); PastCast's name the bulletin
		// that has it, fetched now. With no warning there, the watch's text. Drawn order is the layer index, so the
		// highest is the one on top.
		public override MapOverlayClick? Click(IReadOnlyList<FeatureHit> hits)
		{
			if (WarningsIn(hits).FirstOrDefault() is not { Mark: { } mark } top) return ClickWatch(hits);
			if (AlertPopup.For(top.Hit.Properties) is { } popup) return new MapOverlayClick(popup with { Mark = mark });

			if (PastWarningClick.From(top.Hit.Properties) is not { } past) return null;
			var waiting = AlertPopup.ForPast(past, null, AlertPopup.GettingText) with { Mark = mark };
			var complete = WithBulletinAsync(past, waiting);
			// Fetched before: the text is already here, so it shows at once.
			return complete.IsCompletedSuccessfully
				? new MapOverlayClick(complete.Result)
				: new MapOverlayClick(waiting) { Complete = complete };
		}

		private MapOverlayClick? ClickWatch(IReadOnlyList<FeatureHit> hits)
		{
			if (WatchIn(hits) is not { } watch) return null;
			var complete = WithTextAsync();
			return complete.IsCompletedSuccessfully
				? new MapOverlayClick(complete.Result)
				: new MapOverlayClick(WatchPopup.Waiting(watch)) { Complete = complete };

			async Task<MapPopup> WithTextAsync() => WatchPopup.For(watch,
				await _pastAlertService.FetchWatchTextAsync(watch.Number, watch.Year, watch.Until ?? DateTimeOffset.UtcNow));
		}

		// The topmost tornado or severe thunderstorm watch among the hits (WatchClick.From has no other); none on a mesoscale
		// discussion, which is the smaller area and takes the click.
		private WatchClick? WatchIn(IReadOnlyList<FeatureHit> hits) => MapOverlayDiscussions.IsIn(hits)
			? null
			: (from hit in hits
				where _alerts.Any(o => !o.IsWarnings && o.SourceName == hit.Source && hit.Layer.Id.StartsWith(o.What + "-fill-", StringComparison.Ordinal))
				orderby hit.LayerIndex descending
				select WatchClick.From(hit.Source, hit.Properties)).FirstOrDefault(watch => watch is not null);

		// The service answers null for a bulletin it could not get; that, and one with nothing to read, says so on the card.
		private async Task<MapPopup> WithBulletinAsync(PastWarningClick past, MapPopup waiting)
		{
			var raw = await _pastAlertService.FetchBulletinAsync(past.ProductId);
			return AlertPopup.ForPast(past, WarningBulletin.Parse(raw, past.VtecKey), AlertPopup.NoText) with { Mark = waiting.Mark };
		}

		// The readable warnings among the hits, topmost first. Only the resting fills count, not the hover's: that one lies
		// over them all, and would hold the pointer off a warning drawn above the hovered one.
		private IEnumerable<(FeatureHit Hit, WarningMark Mark)> WarningsIn(IReadOnlyList<FeatureHit> hits) =>
			from hit in hits
			where _alerts.Any(o => o.IsWarnings && o.SourceName == hit.Source && hit.Layer.Id.StartsWith(o.What + "-fill-", StringComparison.Ordinal))
			orderby hit.LayerIndex descending
			let mark = WarningMark.From(hit.Source, hit.Properties)
			where mark is not null
			select (hit, mark);

		// -- HOVER AND SELECTED (see the file header) --

		private WarningMark? _hoveredMark;
		private WarningMark? _selectedMark;

		private WatchMark? _hoveredWatch;
		private WatchMark? _selectedWatch;

		public override IEnumerable<string> HoverSources => _alerts.Select(o => o.SourceName);

		public override bool Hover(IReadOnlyList<FeatureHit> hits)
		{
			if (_viewModel.Radar.IsInspecting) hits = [];
			var mark = WarningsIn(hits).Select(w => w.Mark).FirstOrDefault();
			var watch = mark is null ? WatchIn(hits)?.Mark : null;
			SetHovering(mark is not null || watch is not null);
			if (mark != _hoveredMark || watch != _hoveredWatch)
			{
				_hoveredMark = mark;
				_hoveredWatch = watch;
				RaiseChanged();
			}
			return IsHovering;
		}

		public override IReadOnlyList<IReadOnlyList<GeoPoint>>? SelectedOutline => _selectedWatch is not null
			? _watchOutline
			: _selectedMark is { } mark
				? _alerts.FirstOrDefault(o => o.IsWarnings && o.SourceName == mark.Source)?.Outline(mark)
				: null;

		public override void Select(object? mark)
		{
			if (mark as WarningMark == _selectedMark && mark as WatchMark == _selectedWatch) return;
			_selectedMark = mark as WarningMark;
			_selectedWatch = mark as WatchMark;
			UpdateWatchOutline();
			RaiseChanged();
		}

		// The selected watch is not filled while hovered, as a warning.
		private bool SelectedIsHovered => _hoveredWatch == _selectedWatch;

		// THE SELECTED WATCH'S EDGE (see the file header)

		private const string WatchOutlineSource = "anvil-watch-outline";

		private readonly GeoJsonSource _watchOutlineShape = new();

		// The counties the edge was made from, and the edge.
		private IReadOnlyList<IReadOnlyList<GeoPoint>> _watchCounties = [];
		private IReadOnlyList<IReadOnlyList<GeoPoint>> _watchOutline = [];

		// Runs on every frame of a PastCast loop, so without a selected watch, or with the same counties, it does nothing.
		private void UpdateWatchOutline()
		{
			var counties = _selectedWatch is { } mark
				? _alerts.FirstOrDefault(o => o.SourceName == mark.Source)?.CountyRings(mark) ?? []
				: [];
			if (counties.Count == _watchCounties.Count && counties.Zip(_watchCounties).All(pair => pair.First.SequenceEqual(pair.Second))) return;
			_watchCounties = counties;
			_watchOutline = WatchOutline.Outer(counties);
			if (_watchOutline.Count == 0)
				_watchOutlineShape.Clear();
			else
				_watchOutlineShape.SetData(LinesJson(_watchOutline));
		}

		// Closed lines, not polygons: a hole in the watch is an edge like any other.
		private static string LinesJson(IReadOnlyList<IReadOnlyList<GeoPoint>> rings)
		{
			var json = new StringBuilder("{\"type\":\"MultiLineString\",\"coordinates\":[");
			for (var r = 0; r < rings.Count; r++)
			{
				json.Append(r == 0 ? "[" : ",[");
				foreach (var point in rings[r].Append(rings[r][0]))
					json.Append(CultureInfo.InvariantCulture, $"[{point.Longitude:R},{point.Latitude:R}],");
				json.Length--;
				json.Append(']');
			}
			return json.Append("]}").ToString();
		}

		// Every alert overlay's layers, bottom to top (watches under warnings), then the fly-to flash on top. Their place
		// among the other overlays is MapOverlayStack's.
		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap)
		{
			var line = MapOverlayPaint.MarkInk(_host);
			return _alerts.SelectMany(o => o.Layers(_hoveredMark, _selectedMark, SelectedIsHovered ? null : _hoveredWatch, line)).Concat(FlashLayers());
		}
	}
}
