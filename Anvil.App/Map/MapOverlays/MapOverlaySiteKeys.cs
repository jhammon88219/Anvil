// ===== RADAR-SITE KEYS (moved out of MainWindow 2026-12-09) =====
//
// The radar-site keys, drawn by NativeMaps on the GPU with radar-site-keys.css's look (they were XAML buttons over the
// map, which cost about a second of UI thread at startup and drifted from the map while it moved):
//
//        +--------------------------+     86 x 22 px, centred on the site, corners 6
//        | ((  KTLX            v    |     glyph + ICAO = LOAD the site (an offline key's does nothing)
//        +--------------------------+     chevron (the right 22 px) = the site menu (MainWindow's SiteMenu)
//
// - DATA: the shown keys (MapMarkersMirror.Keys, IsShown) go into the "anvil-sitekeys" source as points with their
//   network, ink, chevron ink and whether they are the loaded site; rebuilt (once per batch of changes) when the site
//   list, a key's rules or its status change. The hovered zone is a one-point source of its own, "anvil-sitekey-marks",
//   so a hover rebuilds only that.
// - LOOK: a MapIcon bakes its colours in, so there is one layer per ink (glyph, chevron, name, selected edge), each
//   filtered to its ink. Every layer draws above the labels, and the names (a text layer marked so too) above the keys.
// - HIT-TESTING is done here, not by a feature query: a key is a box, and NativeMaps' icon hits are circles. Each shown
//   key is placed with TryLocationToPoint and the pointer tested against its box; the nearest key wins.
// - HOVER lifts the zone under the pointer one step (the load zone only while the site can load) and raises
//   HoverChanged; MapOverlayStates owns the hand cursor, which shows over a key or a hovered state. No tooltip (the
//   user's call, 2026-12-03).
// - CLICK (MapOverlayStack's ClickBeforeQuery, and the state isolation's click) checks the keys first; a press that
//   drags pans the map, as anywhere else.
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
	public sealed class MapOverlaySiteKeys : MapOverlay
	{
		private const string KeysSource = "anvil-sitekeys";
		private const string MarksSource = "anvil-sitekey-marks";

		// The key's box in pixels from the site: 86 x 22 (glyph cell 22, the ICAO with its margins, chevron cell 22).
		private const float HalfWidth = 43;
		private const float HalfHeight = 11;
		private const float Corner = 6;
		// Where the chevron's zone starts, and the centres of the glyph and chevron cells; the ICAO starts at TextX.
		private const float MenuFrom = HalfWidth - 22;
		private const float GlyphX = -HalfWidth + 11;
		private const float ChevronX = HalfWidth - 11;
		private const float TextX = -HalfWidth + 25;
		// The site menu opens this far under the key, as the page's does.
		private const double MenuGap = 4;

		// The key's chrome: one grey face, its hover step and its edge, in both themes (radar-site-keys.css).
		private static readonly ColorRgba Face = ColorRgba.FromHex("#2B2D31");
		private static readonly ColorRgba HoverFace = ColorRgba.FromHex("#36393E");
		private static readonly ColorRgba Edge = ColorRgba.FromHex("#4A4E55");

		private static readonly RadarSiteClass[] Networks = [RadarSiteClass.Operational, RadarSiteClass.Tdwr, RadarSiteClass.Research];
		private static readonly SiteAvailability[] Statuses = [SiteAvailability.Online, SiteAvailability.Offline, SiteAvailability.Unknown];

		// The layers, made once (style layers compare icons and filters as objects, so restyling keeps the keys' meshes).
		private static readonly IReadOnlyList<StyleLayer> LayerList = MakeLayers();

		/// <summary>Every key layer's id: hidden in the panes after the first.</summary>
		public static readonly IReadOnlyList<string> LayerIds = LayerList.Select(l => l.Id).ToList();

		private readonly MapMarkersMirror? _markers;
		private readonly MapViewModel _viewModel;
		private readonly NativeMapHost _host;
		private readonly Action<string, double, double> _openSiteMenu;
		private readonly ILogger _logger;
		private readonly DispatcherQueue _dispatcher;
		private readonly GeoJsonSource _keys = new();
		private readonly GeoJsonSource _marks = new();

		// The keys whose changes are listened to, whether a rebuild is already queued, and what the pointer is over.
		private IReadOnlyList<RadarSiteKey> _watched = Array.Empty<RadarSiteKey>();
		private bool _rebuildQueued;
		private (RadarSiteKey Key, bool Menu)? _hover;

		/// <param name="markers">The marker mirror, or null when the map service has none (then no keys are drawn).</param>
		/// <param name="openSiteMenu">Opens the site menu for a site id at a point of the host (MainWindow's SiteMenu).</param>
		public MapOverlaySiteKeys(MapMarkersMirror? markers, MapViewModel viewModel, NativeMapHost host,
			Action<string, double, double> openSiteMenu, ILogger logger, DispatcherQueue dispatcher)
		{
			_markers = markers;
			_viewModel = viewModel;
			_host = host;
			_openSiteMenu = openSiteMenu;
			_logger = logger;
			_dispatcher = dispatcher;
			if (markers is null) return;
			markers.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(MapMarkersMirror.Keys)) return;
				Watch(markers.Keys);
				QueueRebuild();
			};
			Watch(markers.Keys);
		}

		/// <summary>Raised when the pointer moves onto, off or between keys. The sender is the view.</summary>
		public event EventHandler? HoverChanged;

		/// <summary>Whether the pointer is over a key.</summary>
		public bool IsHovering => _hover is not null;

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
			if (e.PropertyName is nameof(RadarSiteKey.IsShown) or nameof(RadarSiteKey.IsSelected) or nameof(RadarSiteKey.Ink))
				QueueRebuild();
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
				if (_hover is { } hover)
					SetHover(_host.View, hover.Key.IsShown ? hover : null, force: true);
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

		private static string NetworkName(RadarSiteClass network) => network switch
		{
			RadarSiteClass.Tdwr => "tdwr",
			RadarSiteClass.Research => "research",
			_ => "nexrad",
		};

		// HIT-TESTING

		/// <summary>
		/// The shown key under a point of the view, and whether the point is on its chevron; null when none. Keys live in
		/// pane 0 only. Where keys overlap, the one whose site is nearest the point wins.
		/// </summary>
		public (RadarSiteKey Key, bool Menu)? KeyAt(NativeMapView view, Windows.Foundation.Point position)
		{
			if (_markers is not { } markers || !view.GetPaneBounds(0).Contains(position.X, position.Y)) return null;
			(RadarSiteKey Key, bool Menu)? best = null;
			var bestDistance = double.MaxValue;
			foreach (var key in markers.Keys)
			{
				if (!key.IsShown || !view.TryLocationToPoint(new GeoPoint(key.Longitude, key.Latitude), 0, out var site)) continue;
				double dx = position.X - site.X, dy = position.Y - site.Y;
				if (Math.Abs(dx) > HalfWidth || Math.Abs(dy) > HalfHeight) continue;
				var distance = dx * dx + dy * dy;
				if (distance >= bestDistance) continue;
				bestDistance = distance;
				best = (key, dx >= MenuFrom);
			}
			return best;
		}

		/// <summary>
		/// A click on a key loads its site (its glyph and name) or opens the site menu under it (its chevron). True when a
		/// key took the click.
		/// </summary>
		public override bool ClickBeforeQuery(NativeMapView view, MapPointerEventArgs e)
		{
			if (e.Pane != 0 || KeyAt(view, e.Position) is not { } hit) return false;
			if (hit.Menu)
			{
				// Under the key's bottom-left corner, in the host's pixels (the view fills the host).
				if (view.TryLocationToPoint(new GeoPoint(hit.Key.Longitude, hit.Key.Latitude), 0, out var site))
					_openSiteMenu(hit.Key.Id, site.X - HalfWidth, site.Y + HalfHeight + MenuGap);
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
			SetHover(view, e.Pane == 0 ? KeyAt(view, e.Position) : null, force: false);
		}

		private void OnPointerExited(object? sender, EventArgs e)
		{
			if (sender is NativeMapView view) SetHover(view, null, force: false);
		}

		private void SetHover(NativeMapView view, (RadarSiteKey Key, bool Menu)? hover, bool force)
		{
			var same = hover?.Key == _hover?.Key && hover?.Menu == _hover?.Menu;
			if (same && !force) return;
			_hover = hover;
			HoverChanged?.Invoke(view, EventArgs.Empty);
			try
			{
				// The lifted zone: the chevron's always, the load zone only on a key that can load.
				if (hover is { } h && (h.Menu || h.Key.CanLoad))
				{
					var buffer = new ArrayBufferWriter<byte>();
					using (var json = new Utf8JsonWriter(buffer))
					{
						json.WriteStartObject();
						json.WriteString("type", "FeatureCollection");
						json.WriteStartArray("features");
						WritePoint(json, h.Key.Longitude, h.Key.Latitude);
						json.WriteString("k", h.Menu ? "menu" : "load");
						json.WriteEndObject();
						json.WriteEndObject();
						json.WriteEndArray();
						json.WriteEndObject();
					}
					_marks.SetData(Encoding.UTF8.GetString(buffer.WrittenSpan));
				}
				else
				{
					_marks.Clear();
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps could not draw the site key hover");
			}
		}

		// THE LOOK

		// radar-site-keys.css's layers, bottom to top: the face, the selected and hovered lifts, the edge (chrome, or the
		// loaded site's own ink), the glyphs, the chevrons and the names.
		private static List<StyleLayer> MakeLayers()
		{
			const string layer = GeoJsonSource.DefaultLayerName;
			const string keys = KeysSource;
			const string marks = MarksSource;
			var selected = FeatureFilter.Is("sel", "1");
			var inks = Networks.SelectMany(n => Statuses.Select(s => RadarSiteKey.InkOf(s, n))).Distinct().ToList();
			var chevronInks = Networks.SelectMany(n => Statuses.Select(s => RadarSiteKey.ChevronInkOf(s, n))).Distinct().ToList();

			var layers = new List<StyleLayer>
			{
				new IconStyleLayer("anvil-sitekey-face", keys, layer, Pill(Face, -HalfWidth, HalfWidth, true, true))
					{ DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-selected-face", keys, layer, Pill(HoverFace, -HalfWidth, HalfWidth, true, true))
					{ Filter = selected, DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-hover-load", marks, layer, Pill(HoverFace, -HalfWidth, MenuFrom, true, false))
					{ Filter = FeatureFilter.Is("k", "load"), DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-hover-menu", marks, layer, Pill(HoverFace, MenuFrom, HalfWidth, false, true))
					{ Filter = FeatureFilter.Is("k", "menu"), DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-edge", keys, layer, Outline(Edge))
					{ DrawsAboveLabels = true },
			};
			foreach (var ink in inks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-selected-edge-{ink}", keys, layer, Outline(ColorRgba.FromHex(ink)))
					{ Filter = FeatureFilter.All(selected, FeatureFilter.Is("ink", ink)), DrawsAboveLabels = true });
			}
			foreach (var network in Networks)
			{
				var name = NetworkName(network);
				foreach (var ink in Statuses.Select(s => RadarSiteKey.InkOf(s, network)).Distinct())
				{
					layers.Add(new IconStyleLayer($"anvil-sitekey-glyph-{name}-{ink}", keys, layer, Glyph(network, ColorRgba.FromHex(ink)))
						{ Filter = FeatureFilter.All(FeatureFilter.Is("net", name), FeatureFilter.Is("ink", ink)), DrawsAboveLabels = true });
				}
			}
			foreach (var ink in chevronInks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-chevron-{ink}", keys, layer, Chevron(ColorRgba.FromHex(ink)))
					{ Filter = FeatureFilter.Is("chev", ink), DrawsAboveLabels = true });
			}
			foreach (var ink in inks)
			{
				layers.Add(new SymbolStyleLayer($"anvil-sitekey-name-{ink}", keys, layer, "id", 12, ColorRgba.FromHex(ink))
				{
					Filter = FeatureFilter.Is("ink", ink), Font = LabelFonts.NotoSansMedium, HaloWidth = 0,
					Anchor = LabelAnchor.Left, Offset = new Vector2(TextX, 0), AllowOverlap = true, DrawsAboveLabels = true,
				});
			}
			return layers;
		}

		// The key's box from x = left to x = right, the left and right corners rounded or square, filled.
		private static MapIcon Pill(ColorRgba color, float left, float right, bool roundLeft, bool roundRight) =>
			MapIcon.Create(icon => icon.Fill(color, Box(left, right, -HalfHeight, HalfHeight,
				roundLeft ? Corner : 0, roundRight ? Corner : 0)));

		// The key's 1 px edge, drawn inside its box as a XAML Border's is.
		private static MapIcon Outline(ColorRgba color) =>
			MapIcon.Create(icon => icon.Stroke(color, 1, closed: true, Box(-HalfWidth + 0.5f, HalfWidth - 0.5f,
				-HalfHeight + 0.5f, HalfHeight - 0.5f, Corner - 0.5f, Corner - 0.5f)));

		// A rectangle's outline, clockwise from the top-left, with rounded left and right corners of the given radii.
		private static Vector2[] Box(float left, float right, float top, float bottom, float leftRadius, float rightRadius)
		{
			var points = new List<Vector2>();
			CornerArc(points, left, top, leftRadius, 180, 270, left + leftRadius, top + leftRadius);
			CornerArc(points, right, top, rightRadius, 270, 360, right - rightRadius, top + rightRadius);
			CornerArc(points, right, bottom, rightRadius, 0, 90, right - rightRadius, bottom - rightRadius);
			CornerArc(points, left, bottom, leftRadius, 90, 180, left + leftRadius, bottom - leftRadius);
			return points.ToArray();
		}

		// One corner: the corner point itself when square, else a quarter circle round (cx, cy) from one angle to the other
		// (degrees, y down, so 270 is up).
		private static void CornerArc(List<Vector2> points, float x, float y, float radius, float from, float to, float cx, float cy)
		{
			if (radius <= 0)
			{
				points.Add(new Vector2(x, y));
				return;
			}
			const int steps = 6;
			for (var i = 0; i <= steps; i++)
			{
				var angle = (from + (to - from) * i / steps) * MathF.PI / 180;
				points.Add(new Vector2(cx + radius * MathF.Cos(angle), cy + radius * MathF.Sin(angle)));
			}
		}

		// The network glyphs, from the XAML key's 15 px paths (their box centred in the 22 px glyph cell).
		private static MapIcon Glyph(RadarSiteClass network, ColorRgba ink) => MapIcon.Create(icon =>
		{
			var origin = new Vector2(GlyphX - 7.5f, -7.5f);
			Vector2 P(float x, float y) => origin + new Vector2(x, y);
			switch (network)
			{
				case RadarSiteClass.Tdwr:
				{
					// A plane, nose up: its rounded nose is two short curves.
					var plane = new List<Vector2> { P(7.5f, 1.25f) };
					Cubic(plane, P(7.5f, 1.25f), P(7.875f, 1.25f), P(8.125f, 1.8125f), P(8.125f, 2.5f));
					plane.AddRange((Vector2[])[P(8.125f, 5.75f), P(12.5f, 8.25f), P(12.5f, 9.4375f), P(8.125f, 8.1875f), P(8.125f, 10.625f),
						P(9.375f, 11.5625f), P(9.375f, 12.5f), P(7.5f, 11.875f), P(5.625f, 12.5f), P(5.625f, 11.5625f),
						P(6.875f, 10.625f), P(6.875f, 8.1875f), P(2.5f, 9.4375f), P(2.5f, 8.25f), P(6.875f, 5.75f), P(6.875f, 2.5f)]);
					Cubic(plane, P(6.875f, 2.5f), P(6.875f, 1.8125f), P(7.125f, 1.25f), P(7.5f, 1.25f));
					plane.RemoveAt(plane.Count - 1); // the last curve ends where the outline began
					icon.Fill(ink, plane.ToArray());
					break;
				}
				case RadarSiteClass.Research:
				{
					// A flask: its rim, then its body with rounded bottom corners.
					const float w = 1.25f;
					Stroke(icon, ink, w, P(5.625f, 1.875f), P(9.375f, 1.875f));
					var flask = new List<Vector2> { P(6.25f, 1.875f), P(6.25f, 5), P(3.5f, 10.1875f) };
					Cubic(flask, P(3.5f, 10.1875f), P(3.2f, 10.9f), P(3.75f, 11.875f), P(4.5625f, 11.875f));
					flask.Add(P(10.4375f, 11.875f));
					Cubic(flask, P(10.4375f, 11.875f), P(11.25f, 11.875f), P(11.8f, 10.9f), P(11.5f, 10.1875f));
					flask.AddRange((Vector2[])[P(8.75f, 5), P(8.75f, 1.875f)]);
					Stroke(icon, ink, w, flask.ToArray());
					break;
				}
				default:
				{
					// A radar sweep: a dot and two arcs round it, up to the right.
					var centre = P(3.75f, 11.25f);
					icon.Fill(ink, Circle(centre, 1.1665f));
					Stroke(icon, ink, 1.667f, Arc(centre, 3.75f));
					Stroke(icon, ink, 1.667f, Arc(centre, 7.917f));
					break;
				}
			}
		});

		// The chevron, the XAML key's 13 px path centred in the 22 px chevron cell.
		private static MapIcon Chevron(ColorRgba ink) => MapIcon.Create(icon =>
		{
			var origin = new Vector2(ChevronX - 6.5f, -6.5f);
			Stroke(icon, ink, 1.408f, origin + new Vector2(3.25f, 4.875f), origin + new Vector2(6.5f, 8.125f), origin + new Vector2(9.75f, 4.875f));
		});

		// An open stroke with round ends (a small disc on each end: NativeMaps strokes have square ends).
		private static void Stroke(MapIcon.Builder icon, ColorRgba ink, float width, params Vector2[] points)
		{
			icon.Stroke(ink, width, closed: false, points);
			icon.Fill(ink, Circle(points[0], width / 2));
			icon.Fill(ink, Circle(points[^1], width / 2));
		}

		private static Vector2[] Circle(Vector2 centre, float radius)
		{
			const int steps = 12;
			var points = new Vector2[steps];
			for (var i = 0; i < steps; i++)
			{
				var angle = i * 2 * MathF.PI / steps;
				points[i] = centre + radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
			}
			return points;
		}

		// A quarter circle from straight up to straight right of the centre (y down).
		private static Vector2[] Arc(Vector2 centre, float radius)
		{
			const int steps = 10;
			var points = new Vector2[steps + 1];
			for (var i = 0; i <= steps; i++)
			{
				var angle = -MathF.PI / 2 + i * (MathF.PI / 2) / steps;
				points[i] = centre + radius * new Vector2(MathF.Cos(angle), MathF.Sin(angle));
			}
			return points;
		}

		// A cubic curve's points after its start (the start is the caller's last point).
		private static void Cubic(List<Vector2> points, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
		{
			const int steps = 4;
			for (var i = 1; i <= steps; i++)
			{
				var t = (float)i / steps;
				var u = 1 - t;
				points.Add(u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d);
			}
		}
	}
}
