// ===== RADAR-SITE KEYS (moved out of MainWindow 2026-12-09) =====
//
// The radar-site keys, drawn by NativeMaps on the GPU (they were XAML buttons over the map, which cost about a second of
// UI thread at startup and drifted from the map while it moved).
// DOTS THAT GROW (the user's pick, 2026-12-17, canvas "Radar site key designs", board G). Zoomed out a key is a 12 px dot.
// It grows into a 40 px circle with the ICAO and a chevron while the pointer is on it and while its site is loaded, and
// every key is the circle from CircleZoom in. The circle above its chevron LOADS the site (an offline key's does nothing);
// the chevron's part opens the site menu (MainWindow's SiteMenu).
//
// - DATA: the shown keys (MapMarkersMirror.Keys, IsShown) go into the "anvil-sitekeys" source as points with their
//   network, ink, chevron ink and whether they are the loaded site; rebuilt (once per batch of changes) when the site
//   list, a key's rules or its status change. The GROWN keys, the hovered one and the loaded one, are a source of their
//   own, "anvil-sitekey-marks", drawn over the rest, so a hover rebuilds only that.
// - LOOK: a MapIcon bakes its colours in, so there is one layer per ink (dot, chevron, name, loaded edge), each filtered
//   to its ink. The dot's shape is its network: a circle (NEXRAD), a diamond (TDWR), a square (research). Every layer
//   draws above the labels, and the names (a text layer marked so too) above the keys.
// - RETURNS (the user's pick, 2026-12-17, same canvas, board H): a key whose site has something in range wears a badge with
//   its icon (rain, snow, hail, birds and bugs), and a dot a halo in the same colour too: thin for some, filled for a lot.
//   A dashed grey ring is "no recent data", no mark is "nothing there". From RadarSiteKey.Mark (Core SiteReturnsRules).
// - HIT-TESTING is done here, not by a feature query, since what takes the pointer is wider than what is drawn: a dot
//   answers from DotReach (a 28 px circle round it), a circle from its own edge. See KeyAt for who wins where they overlap.
// - HOVER lifts the zone under the pointer one step (the load zone only while the site can load). Nothing under a hovered
//   key is hovered (IsHoveredBeforeQuery); MapOverlayStack owns the hand cursor. No tooltip (the user's call, 2026-12-03).
// - CLICK (MapOverlayStack's ClickBeforeQuery, and the state isolation's click) checks the keys first; a press that
//   drags pans the map, as anywhere else.
// - LOADING: a NowCast load puts MapSiteKeyLoadingRing (XAML, in NativeMapHost) round the site's circle until its picture
//   is up. How long the ring takes to fill comes from this PC's own recent loads (Core SiteLoadEstimate).
// - A NEW FRAME: a blue beam turns on the loaded site's circle while one is about to show (MapOverlaySiteKeys.FrameSweep.cs;
//   MapSiteKeyFrameSweep, XAML). It draws the loaded key again, so what the key looks like is there too: change both.
// - PANES: the keys show in pane 0 only, as on the page (the radar's pane layers hide LayerIds in the others).

using System;
using System.Buffers;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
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
using NativeMaps.WinUI;
using NativeMapStyle = NativeMaps.Core.Styles.MapStyle;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil.Map.MapOverlays
{
	/// <summary>The radar-site keys: drawn, hovered and clicked. See the file header.</summary>
	public sealed partial class MapOverlaySiteKeys : MapOverlay
	{
		private const string KeysSource = "anvil-sitekeys";
		private const string MarksSource = "anvil-sitekey-marks";

		// From this zoom every key is the circle. Measured on the 144 lower-48 NEXRAD sites: 44 circles touch another at zoom 4,
		// 12 at 4.5 and 2 from 5 to 5.5.
		private const double CircleZoom = 5.5;

		// Sizes in pixels from the site: the dot with its dark ring, how far from a dot the pointer still counts as on it (the
		// user's "generous but humble"), and the circle.
		private const float DotRadius = 6;
		private const float DotReach = 14;
		private const float CircleRadius = 20;
		// Where the chevron's part of the circle starts. At the dot's lower edge, so a click on the dot itself always loads.
		private const float MenuFrom = DotRadius;
		private const float ChevronY = 10.5f;
		private const float NameY = -2;
		// A dot that just grew answers as the load zone for this long, so a quick click a little below its centre loads the
		// site instead of opening a menu that was not there when the user aimed.
		private const long MenuWakeMs = 250;
		// The site menu opens this far under the key, as the page's does.
		private const double MenuGap = 4;

		// The key's chrome: one grey face, its hover step and its edge, in both themes.
		private static readonly ColorRgba Face = ColorRgba.FromHex("#2B2D31");
		private static readonly ColorRgba HoverFace = ColorRgba.FromHex("#36393E");
		private static readonly ColorRgba Edge = ColorRgba.FromHex("#4A4E55");
		// The dark ring that keeps a dot readable over bright radar.
		private static readonly ColorRgba DotRing = ColorRgba.FromHex("#14161A");

		// The returns marks' colours, and where the badge sits from the site (right and up) on a dot and on the circle.
		// MapSiteKeyReturnsBadge.xaml draws the circle's badge again, over the ring and the sweep: change both.
		private static readonly (SiteReturnsKind Kind, ColorRgba Color)[] Marks =
		[
			(SiteReturnsKind.Rain, ColorRgba.FromHex("#5CD6E8")), (SiteReturnsKind.Snow, ColorRgba.FromHex("#F2F2F2")),
			(SiteReturnsKind.Hail, ColorRgba.FromHex("#FF8FC7")), (SiteReturnsKind.Biological, ColorRgba.FromHex("#D9C77E")),
		];
		private const float HaloRadius = 10;
		private const float DotBadgeAt = 8.5f, DotBadgeRadius = 6, DotBadgeScale = 0.9f;
		private const float CircleBadgeAt = 14.5f, CircleBadgeRadius = 7.5f, CircleBadgeScale = 1.1f;

		private static readonly RadarSiteClass[] Networks = [RadarSiteClass.Operational, RadarSiteClass.Tdwr, RadarSiteClass.Research];
		private static readonly SiteAvailability[] Statuses = [SiteAvailability.Online, SiteAvailability.Delayed, SiteAvailability.Offline, SiteAvailability.Unknown];

		// The layers, made once (style layers compare icons and filters as objects, so restyling keeps the keys' meshes).
		private static readonly IReadOnlyList<StyleLayer> LayerList = MakeLayers();

		/// <summary>Every key layer's id: hidden in the panes after the first.</summary>
		public static readonly IReadOnlyList<string> LayerIds = LayerList.Select(l => l.Id).ToList();

		private readonly MapMarkersMirror? _markers;
		private readonly MapViewModel _viewModel;
		private readonly NativeMapHost _host;
		private readonly ISettingsService _settings;
		private readonly Action<string, double, double> _openSiteMenu;
		private readonly ILogger _logger;
		private readonly DispatcherQueue _dispatcher;
		private readonly GeoJsonSource _keys = new();
		private readonly GeoJsonSource _marks = new();

		// The keys whose changes are listened to, whether a rebuild is already queued, and what the pointer is over.
		private IReadOnlyList<RadarSiteKey> _watched = Array.Empty<RadarSiteKey>();
		private bool _rebuildQueued;
		private (RadarSiteKey Key, bool Menu)? _hover;
		private long _hoverSince; // when the hovered key grew (Environment.TickCount64)

		/// <param name="markers">The marker mirror, or null when the map service has none (then no keys are drawn).</param>
		/// <param name="openSiteMenu">Opens the site menu for a site id at a point of the host (MainWindow's SiteMenu).</param>
		public MapOverlaySiteKeys(MapMarkersMirror? markers, MapViewModel viewModel, NativeMapHost host,
			ISettingsService settings, Action<string, double, double> openSiteMenu, ILogger logger, DispatcherQueue dispatcher)
		{
			_markers = markers;
			_viewModel = viewModel;
			_host = host;
			_settings = settings;
			_openSiteMenu = openSiteMenu;
			_logger = logger;
			_dispatcher = dispatcher;
			if (markers is null) return;
			viewModel.Radar.SiteLoadActivity += OnSiteLoadActivity;
			WatchFrameLead(viewModel.Radar);
			markers.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(MapMarkersMirror.Keys)) return;
				Watch(markers.Keys);
				QueueRebuild();
			};
			Watch(markers.Keys);
		}

		// The keys follow the pointer themselves (OnPointerMoved), ahead of the stack's shared hover: StartAsync runs first.
		public override bool IsHoveredBeforeQuery => _hover is not null;

		public override System.Threading.Tasks.Task StartAsync(NativeMapView view)
		{
			view.AddSource(KeysSource, _keys);
			view.AddSource(MarksSource, _marks);
			view.MapPointerMoved += OnPointerMoved;
			view.MapPointerExited += OnPointerExited;
			SetKeysData();
			return System.Threading.Tasks.Task.CompletedTask;
		}

		public override void Stop(NativeMapView view)
		{
			view.MapPointerMoved -= OnPointerMoved;
			view.MapPointerExited -= OnPointerExited;
			view.RemoveSource(KeysSource);
			view.RemoveSource(MarksSource);
			_hover = null;
			SetHovering(false);
			EndFrameSweep(isShown: false);
		}

		public override IEnumerable<StyleLayer> Layers(NativeMapStyle basemap) => LayerList;

		private void Watch(IReadOnlyList<RadarSiteKey> keys)
		{
			foreach (var key in _watched)
				key.PropertyChanged -= OnKeyChanged;
			_watched = keys;
			foreach (var key in keys)
				key.PropertyChanged += OnKeyChanged;
		}

		private void OnKeyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(RadarSiteKey.IsShown) or nameof(RadarSiteKey.IsSelected) or nameof(RadarSiteKey.Ink)
				or nameof(RadarSiteKey.Mark))
				QueueRebuild();
			// The loaded key changed, or the keys were turned off: the sweep goes with it.
			if (e.PropertyName is nameof(RadarSiteKey.IsShown) or nameof(RadarSiteKey.IsSelected)
				&& (sender == _sweptKey || sender is RadarSiteKey { IsSelected: true }))
				UpdateFrameSweep();
		}

		// A rule or status change touches up to every key at once, each raising its own change: they are gathered into one
		// rebuild, run as soon as the change that raised them is finished (the mirror runs on the UI thread).
		private void QueueRebuild()
		{
			if (_rebuildQueued) return;
			_rebuildQueued = true;
			if (!_dispatcher.TryEnqueue(() =>
			{
				_rebuildQueued = false;
				SetKeysData();
			}))
				_rebuildQueued = false;
		}

		// The shown keys into the source (a couple of hundred points at most, so it is written on the spot).
		private void SetKeysData()
		{
			if (_host.View is null || _markers is not { } markers) return;
			try
			{
				_keys.SetData(KeysGeoJson(markers.Keys.Where(k => k.IsShown)));
				// The hovered key may have gone, or changed its status (an offline key's load zone has no hover).
				SetHover(_hover is { } hover && hover.Key.IsShown ? hover : null, force: true);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps could not draw the radar-site keys");
			}
		}

		private static string KeysGeoJson(IEnumerable<RadarSiteKey> keys)
		{
			var buffer = new ArrayBufferWriter<byte>();
			using (var json = new Utf8JsonWriter(buffer))
			{
				json.WriteStartObject();
				json.WriteString("type", "FeatureCollection");
				json.WriteStartArray("features");
				foreach (var key in keys)
				{
					WritePoint(json, key.Longitude, key.Latitude);
					json.WriteString("id", key.Id);
					json.WriteString("net", NetworkName(key.Network));
					json.WriteString("ink", key.Ink);
					json.WriteString("chev", key.ChevronInk);
					json.WriteString("sel", key.IsSelected ? "1" : "0");
					json.WriteString("ret", MarkName(key));
					json.WriteString("lot", key.Mark is { IsALot: true } ? "1" : "0");
					json.WriteEndObject();
					json.WriteEndObject();
				}
				json.WriteEndArray();
				json.WriteEndObject();
			}
			return Encoding.UTF8.GetString(buffer.WrittenSpan);
		}

		// A point feature up to its open properties object (the caller writes them and closes both).
		private static void WritePoint(Utf8JsonWriter json, double longitude, double latitude)
		{
			json.WriteStartObject();
			json.WriteString("type", "Feature");
			json.WriteStartObject("geometry");
			json.WriteString("type", "Point");
			json.WriteStartArray("coordinates");
			json.WriteNumberValue(longitude);
			json.WriteNumberValue(latitude);
			json.WriteEndArray();
			json.WriteEndObject();
			json.WriteStartObject("properties");
		}

		private static string MarkName(RadarSiteKey key) => key.Mark is { } mark ? mark.Kind.ToString() : "";

		private static string NetworkName(RadarSiteClass network) => network switch
		{
			RadarSiteClass.Tdwr => "tdwr",
			RadarSiteClass.Research => "research",
			_ => "nexrad",
		};

		// HIT-TESTING

		/// <summary>
		/// The shown key under a point of the view, and whether the point is on its chevron; null when none. Keys live in
		/// pane 0 only. Where keys overlap: right on a key's dot that key wins, then the hovered one keeps the pointer (so its
		/// chevron can be reached past a neighbour), then the nearest.
		/// </summary>
		public (RadarSiteKey Key, bool Menu)? KeyAt(NativeMapView view, Windows.Foundation.Point position)
		{
			if (_markers is not { } markers || !view.GetPaneBounds(0).Contains(position.X, position.Y)) return null;
			RadarSiteKey? best = null;
			var bestRank = int.MaxValue;
			double bestDistance = double.MaxValue, bestBelow = 0;
			foreach (var key in markers.Keys)
			{
				if (!key.IsShown || !view.TryLocationToPoint(new GeoPoint(key.Longitude, key.Latitude), 0, out var site)) continue;
				double dx = position.X - site.X, dy = position.Y - site.Y;
				var distance = Math.Sqrt(dx * dx + dy * dy);
				var isHovered = _hover?.Key == key;
				if (distance > (isHovered || IsCircle(view, key) ? CircleRadius : DotReach)) continue;
				var rank = distance <= DotRadius ? 0 : isHovered ? 1 : 2;
				if (rank > bestRank || (rank == bestRank && distance >= bestDistance)) continue;
				(best, bestRank, bestDistance, bestBelow) = (key, rank, distance, dy);
			}
			if (best is null) return null;
			return (best, bestBelow >= MenuFrom && IsMenuAwake(view, best));
		}

		// Whether a key is the circle without the pointer on it.
		private static bool IsCircle(NativeMapView view, RadarSiteKey key) => key.IsSelected || view.Zoom >= CircleZoom;

		// Whether a key's chevron answers: at once on a circle, after MenuWakeMs on a dot that grew under the pointer.
		private bool IsMenuAwake(NativeMapView view, RadarSiteKey key) =>
			IsCircle(view, key)
			|| (_hover is { } hover && hover.Key == key && (hover.Menu || Environment.TickCount64 - _hoverSince >= MenuWakeMs));

		/// <summary>
		/// A click on a key loads its site (its dot and name) or opens the site menu under it (its chevron). True when a
		/// key took the click.
		/// </summary>
		public override bool ClickBeforeQuery(NativeMapView view, MapPointerEventArgs e)
		{
			if (e.Pane != 0 || KeyAt(view, e.Position) is not { } hit) return false;
			// The zone that is lifted is the one that acts.
			if (_hover is { } hover && hover.Key == hit.Key) hit = hover;
			if (hit.Menu)
			{
				// Under the circle, in line with its left edge, in the host's pixels (the view fills the host).
				if (view.TryLocationToPoint(new GeoPoint(hit.Key.Longitude, hit.Key.Latitude), 0, out var site))
					_openSiteMenu(hit.Key.Id, site.X - CircleRadius, site.Y + CircleRadius + MenuGap);
			}
			else if (hit.Key.CanLoad)
			{
				_viewModel.Radar.OnRadarSiteClicked(hit.Key.Id);
			}
			return true;
		}

		// HOVER

		private void OnPointerMoved(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view) return;
			SetHover(e.Pane == 0 ? KeyAt(view, e.Position) : null, force: false);
		}

		private void OnPointerExited(object? sender, EventArgs e) => SetHover(null, force: false);

		private void SetHover((RadarSiteKey Key, bool Menu)? hover, bool force)
		{
			if (hover?.Key != _hover?.Key) _hoverSince = Environment.TickCount64;
			else if (hover?.Menu == _hover?.Menu && !force) return;
			_hover = hover;
			SetHovering(hover is not null);
			try
			{
				SetMarksData();
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps could not draw the site key hover");
			}
		}

		// The grown keys: the loaded one, and the hovered one last so it is drawn over it. "zone" is the part lifted under the
		// pointer: the chevron's always, the load zone only on a key that can load.
		private void SetMarksData()
		{
			var grown = _markers?.Keys.Where(k => k.IsShown && k.IsSelected && k != _hover?.Key).ToList() ?? [];
			if (_hover is { } hover) grown.Add(hover.Key);
			if (grown.Count == 0)
			{
				_marks.Clear();
				return;
			}
			var buffer = new ArrayBufferWriter<byte>();
			using (var json = new Utf8JsonWriter(buffer))
			{
				json.WriteStartObject();
				json.WriteString("type", "FeatureCollection");
				json.WriteStartArray("features");
				foreach (var key in grown)
				{
					WritePoint(json, key.Longitude, key.Latitude);
					json.WriteString("id", key.Id);
					json.WriteString("ink", key.Ink);
					json.WriteString("chev", key.ChevronInk);
					json.WriteString("sel", key.IsSelected ? "1" : "0");
					json.WriteString("ret", MarkName(key));
					json.WriteString("zone", key != _hover?.Key ? "" : _hover.Value.Menu ? "menu" : key.CanLoad ? "load" : "");
					json.WriteEndObject();
					json.WriteEndObject();
				}
				json.WriteEndArray();
				json.WriteEndObject();
			}
			_marks.SetData(Encoding.UTF8.GetString(buffer.WrittenSpan));
		}

		// LOADING

		// A NowCast load from its click to its picture: the ring runs on the site's circle meanwhile, and a load that made it
		// is remembered, so the next ring is timed on it too.
		private void OnSiteLoadActivity(object? sender, SiteLoadActivity load)
		{
			switch (load.Stage)
			{
				case SiteLoadStage.Finding:
					SetSiteLoading(true);
					if (_markers?.Keys.FirstOrDefault(k => k.IsShown && string.Equals(k.Id, load.SiteId, StringComparison.OrdinalIgnoreCase)) is { } key)
						_host.StartSiteKeyLoading(key, SiteLoadEstimate.SecondsFor(_settings.Settings.RecentSiteLoadSeconds));
					else
						_host.StopSiteKeyLoading(isShown: false);
					break;
				case SiteLoadStage.Shown:
					_host.StopSiteKeyLoading(isShown: true);
					SetSiteLoading(false);
					_settings.Settings.RecentSiteLoadSeconds =
						SiteLoadEstimate.Remember(_settings.Settings.RecentSiteLoadSeconds, load.Elapsed.TotalSeconds);
					break;
				case SiteLoadStage.NotFound:
				case SiteLoadStage.Failed:
				case SiteLoadStage.Dropped:
					_host.StopSiteKeyLoading(isShown: false);
					SetSiteLoading(false);
					break;
			}
		}

		// THE LOOK

		// Bottom to top: the halos, the dots, the dots' badges, then the circles that replace them from CircleZoom in, then the grown keys' circles over
		// both, then every name (text draws after the icons).
		private static List<StyleLayer> MakeLayers()
		{
			const string layer = GeoJsonSource.DefaultLayerName;
			const string keys = KeysSource;
			const string marks = MarksSource;
			var loaded = FeatureFilter.Is("sel", "1");
			var notLoaded = FeatureFilter.Is("sel", "0");
			var inks = Networks.SelectMany(n => Statuses.Select(s => RadarSiteKey.InkOf(s, n))).Distinct().ToList();
			var chevronInks = Networks.SelectMany(n => Statuses.Select(s => RadarSiteKey.ChevronInkOf(s, n))).Distinct().ToList();
			var face = Disc(Face);
			var edge = Rim(Edge, 1);
			var chevrons = chevronInks.ToDictionary(ink => ink, ink => Chevron(ColorRgba.FromHex(ink)));

			var layers = new List<StyleLayer>();
			layers.Add(new IconStyleLayer("anvil-sitekey-nodata", keys, layer, NoDataRing())
				{ Filter = FeatureFilter.Is("ret", nameof(SiteReturnsKind.NoData)), MaxZoom = CircleZoom, DrawsAboveLabels = true });
			foreach (var (kind, color) in Marks)
			{
				foreach (var isALot in new[] { false, true })
				{
					layers.Add(new IconStyleLayer($"anvil-sitekey-halo-{kind}-{(isALot ? "lot" : "some")}", keys, layer, Halo(color, isALot))
					{
						Filter = FeatureFilter.All(FeatureFilter.Is("ret", kind.ToString()), FeatureFilter.Is("lot", isALot ? "1" : "0")),
						MaxZoom = CircleZoom, DrawsAboveLabels = true,
					});
				}
			}
			foreach (var network in Networks)
			{
				var name = NetworkName(network);
				foreach (var ink in Statuses.Select(s => RadarSiteKey.InkOf(s, network)).Distinct())
				{
					layers.Add(new IconStyleLayer($"anvil-sitekey-dot-{name}-{ink}", keys, layer, Dot(network, ColorRgba.FromHex(ink)))
					{
						Filter = FeatureFilter.All(FeatureFilter.Is("net", name), FeatureFilter.Is("ink", ink)),
						MaxZoom = CircleZoom, DrawsAboveLabels = true,
					});
				}
			}

			foreach (var (kind, color) in Marks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-badge-{kind}", keys, layer, Badge(kind, color, DotBadgeAt, DotBadgeRadius, DotBadgeScale))
					{ Filter = FeatureFilter.Is("ret", kind.ToString()), MaxZoom = CircleZoom, DrawsAboveLabels = true });
			}

			layers.Add(new IconStyleLayer("anvil-sitekey-face", keys, layer, face) { MinZoom = CircleZoom, DrawsAboveLabels = true });
			layers.Add(new IconStyleLayer("anvil-sitekey-edge", keys, layer, edge) { MinZoom = CircleZoom, DrawsAboveLabels = true });
			foreach (var ink in chevronInks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-chevron-{ink}", keys, layer, chevrons[ink])
					{ Filter = FeatureFilter.Is("chev", ink), MinZoom = CircleZoom, DrawsAboveLabels = true });
			}

			var badges = Marks.ToDictionary(m => m.Kind, m => Badge(m.Kind, m.Color, CircleBadgeAt, CircleBadgeRadius, CircleBadgeScale));
			foreach (var (kind, badge) in badges)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-circle-badge-{kind}", keys, layer, badge)
					{ Filter = FeatureFilter.Is("ret", kind.ToString()), MinZoom = CircleZoom, DrawsAboveLabels = true });
			}

			layers.Add(new IconStyleLayer("anvil-sitekey-grown-face", marks, layer, face) { DrawsAboveLabels = true });
			layers.Add(new IconStyleLayer("anvil-sitekey-grown-loaded-face", marks, layer, Disc(HoverFace))
				{ Filter = loaded, DrawsAboveLabels = true });
			layers.Add(new IconStyleLayer("anvil-sitekey-grown-hover-load", marks, layer, CirclePart(HoverFace, isMenu: false))
				{ Filter = FeatureFilter.Is("zone", "load"), DrawsAboveLabels = true });
			layers.Add(new IconStyleLayer("anvil-sitekey-grown-hover-menu", marks, layer, CirclePart(HoverFace, isMenu: true))
				{ Filter = FeatureFilter.Is("zone", "menu"), DrawsAboveLabels = true });
			layers.Add(new IconStyleLayer("anvil-sitekey-grown-edge", marks, layer, edge) { Filter = notLoaded, DrawsAboveLabels = true });
			foreach (var ink in inks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-grown-loaded-edge-{ink}", marks, layer, Rim(ColorRgba.FromHex(ink), 1.5f))
					{ Filter = FeatureFilter.All(loaded, FeatureFilter.Is("ink", ink)), DrawsAboveLabels = true });
			}
			foreach (var ink in chevronInks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-grown-chevron-{ink}", marks, layer, chevrons[ink])
					{ Filter = FeatureFilter.Is("chev", ink), DrawsAboveLabels = true });
			}

			foreach (var (kind, badge) in badges)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-grown-badge-{kind}", marks, layer, badge)
					{ Filter = FeatureFilter.Is("ret", kind.ToString()), DrawsAboveLabels = true });
			}

			// Text draws over every circle, so a name written by both sources would come out twice, and bolder: the loaded
			// key's is the grown circle's at every zoom, a hovered one's only while the keys themselves are dots.
			foreach (var ink in inks)
			{
				var isInk = FeatureFilter.Is("ink", ink);
				layers.Add(Name($"anvil-sitekey-name-{ink}", keys, ink, FeatureFilter.All(notLoaded, isInk)) with { MinZoom = CircleZoom });
				layers.Add(Name($"anvil-sitekey-grown-name-{ink}", marks, ink, FeatureFilter.All(notLoaded, isInk)) with { MaxZoom = CircleZoom });
				layers.Add(Name($"anvil-sitekey-loaded-name-{ink}", marks, ink, FeatureFilter.All(loaded, isInk)));
			}
			return layers;
		}

		private static SymbolStyleLayer Name(string id, string source, string ink, FeatureFilter filter) =>
			new(id, source, GeoJsonSource.DefaultLayerName, "id", 11, ColorRgba.FromHex(ink))
			{
				Filter = filter, Font = LabelFonts.NotoSansMedium, HaloWidth = 0,
				Offset = new Vector2(0, NameY), AllowOverlap = true, DrawsAboveLabels = true,
			}; // MapSiteKeyFrameSweep.xaml writes it again: change both.

		// The dot, shaped by its network, inside DotRadius with its dark ring (the diamond's points reach a little further).
		private static MapIcon Dot(RadarSiteClass network, ColorRgba ink) => MapIcon.Create(icon =>
		{
			Vector2[] shape = network switch
			{
				RadarSiteClass.Tdwr => [new(0, -6.5f), new(6.5f, 0), new(0, 6.5f), new(-6.5f, 0)],
				RadarSiteClass.Research => [new(-4.75f, -4.75f), new(4.75f, -4.75f), new(4.75f, 4.75f), new(-4.75f, 4.75f)],
				_ => Round(Vector2.Zero, DotRadius - 0.75f, 0, 360, 24),
			};
			icon.Fill(ink, shape);
			icon.Stroke(DotRing, 1.5f, closed: true, shape);
		});

		// The halo round a dot: a thin ring for some, a filled one for a lot.
		private static MapIcon Halo(ColorRgba color, bool isALot) => MapIcon.Create(icon =>
		{
			if (isALot) icon.Fill(color.WithAlpha(0.28f), Round(Vector2.Zero, HaloRadius + 1, 0, 360, 40));
			icon.Stroke(isALot ? color : color.WithAlpha(0.7f), isALot ? 2.25f : 1.25f, closed: true, Round(Vector2.Zero, HaloRadius, 0, 360, 40));
		});

		// Twelve 2 px dashes: no recent data.
		private static MapIcon NoDataRing() => MapIcon.Create(icon =>
		{
			var ink = ColorRgba.FromHex(RadarSiteKey.InkOf(SiteAvailability.Unknown, RadarSiteClass.Operational));
			for (var at = 0; at < 360; at += 30)
				icon.Stroke(ink, 1, closed: false, Round(Vector2.Zero, HaloRadius, at, at + 11.5f, 3));
		});

		// The badge: the kind's icon on a small dark plate, up and to the right of the site.
		private static MapIcon Badge(SiteReturnsKind kind, ColorRgba color, float at, float radius, float scale) => MapIcon.Create(icon =>
		{
			var centre = new Vector2(at, -at);
			Vector2 P(float x, float y) => centre + scale * new Vector2(x, y);
			icon.Fill(DotRing, Round(centre, radius, 0, 360, 32));
			switch (kind)
			{
				case SiteReturnsKind.Rain: // a drop
					icon.Fill(color, [.. Curve(P(0, -4.8f), P(1.7f, -2.2f), P(3.4f, -0.4f), P(3.4f, 1.5f)),
						.. Round(P(0, 1.5f), 3.4f * scale, 0, 180, 16)[1..^1],
						.. Curve(P(-3.4f, 1.5f), P(-3.4f, -0.4f), P(-1.7f, -2.2f), P(0, -4.8f))[..^1]]);
					break;
				case SiteReturnsKind.Snow: // three crossed strokes
					RoundStroke(icon, color, 1.4f * scale, P(0, -4.2f), P(0, 4.2f));
					RoundStroke(icon, color, 1.4f * scale, P(-3.64f, -2.1f), P(3.64f, 2.1f));
					RoundStroke(icon, color, 1.4f * scale, P(-3.64f, 2.1f), P(3.64f, -2.1f));
					break;
				case SiteReturnsKind.Hail: // three stones
					icon.Fill(color, Round(P(0, -2.2f), 1.9f * scale, 0, 360, 16));
					icon.Fill(color, Round(P(-2.4f, 1.9f), 1.9f * scale, 0, 360, 16));
					icon.Fill(color, Round(P(2.4f, 1.9f), 1.9f * scale, 0, 360, 16));
					break;
				case SiteReturnsKind.Biological: // a gull; its wings are two strokes, since the notch between them is too sharp to mitre
					RoundStroke(icon, color, 1.6f * scale, Curve(P(-4.6f, -0.4f), P(-3.2f, -2.8f), P(-1, -2.4f), P(0, 1.4f)));
					RoundStroke(icon, color, 1.6f * scale, Curve(P(0, 1.4f), P(1, -2.4f), P(3.2f, -2.8f), P(4.6f, -0.4f)));
					break;
			}
		});

		// An open stroke with round ends (a small disc on each end: NativeMaps strokes have square ends).
		private static void RoundStroke(MapIcon.Builder icon, ColorRgba color, float width, params Vector2[] points)
		{
			icon.Stroke(color, width, closed: false, points);
			icon.Fill(color, Round(points[0], width / 2, 0, 360, 12));
			icon.Fill(color, Round(points[^1], width / 2, 0, 360, 12));
		}

		// Points along a cubic curve, its ends included.
		private static Vector2[] Curve(Vector2 from, Vector2 control1, Vector2 control2, Vector2 to)
		{
			const int steps = 10;
			var points = new Vector2[steps + 1];
			for (var i = 0; i <= steps; i++)
			{
				float t = i / (float)steps, u = 1 - t;
				points[i] = u * u * u * from + 3 * u * u * t * control1 + 3 * u * t * t * control2 + t * t * t * to;
			}
			return points;
		}

		private static MapIcon Disc(ColorRgba color) =>
			MapIcon.Create(icon => icon.Fill(color, Round(Vector2.Zero, CircleRadius, 0, 360, 64)));

		// The circle's edge, drawn inside it.
		private static MapIcon Rim(ColorRgba color, float width) =>
			MapIcon.Create(icon => icon.Stroke(color, width, closed: true, Round(Vector2.Zero, CircleRadius - width / 2, 0, 360, 64)));

		// One part of the circle, cut across at MenuFrom: the load zone above, the chevron's below.
		private static MapIcon CirclePart(ColorRgba color, bool isMenu)
		{
			var cut = MathF.Asin(MenuFrom / CircleRadius) * 180 / MathF.PI;
			return MapIcon.Create(icon => icon.Fill(color, isMenu
				? Round(Vector2.Zero, CircleRadius, cut, 180 - cut, 32)
				: Round(Vector2.Zero, CircleRadius, 180 - cut, 360 + cut, 48)));
		}

		// The chevron under the name.
		private static MapIcon Chevron(ColorRgba ink) => MapIcon.Create(icon =>
		{
			const float width = 1.4f;
			Vector2 left = new(-3, ChevronY - 1.5f), right = new(3, ChevronY - 1.5f);
			RoundStroke(icon, ink, width, left, new Vector2(0, ChevronY + 1.5f), right);
		});

		// Points round a centre from one angle to another (degrees, y down, so 270 is up). A whole turn leaves out its last
		// point, which is the first again.
		private static Vector2[] Round(Vector2 centre, float radius, float from, float to, int steps)
		{
			var points = new Vector2[to - from >= 360 ? steps : steps + 1];
			for (var i = 0; i < points.Length; i++)
			{
				var angle = (from + (to - from) * i / steps) * MathF.PI / 180;
				points[i] = centre + radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
			}
			return points;
		}
	}
}
