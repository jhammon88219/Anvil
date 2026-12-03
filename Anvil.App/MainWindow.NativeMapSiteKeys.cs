// ===== NATIVE-MAP (bolt-on) radar-site keys, 2026-12-03 — part of MainWindow.NativeMap.cs's bolt-on =====
//
// The radar-site keys, drawn by NativeMaps on the GPU with radar-site-keys.css's look (they were XAML buttons over the
// map, which cost about a second of UI thread at startup and drifted from the map while it moved):
//
//        +--------------------------+     86 x 22 px, centred on the site, corners 6
//        | ((  KTLX            v    |     glyph + ICAO = LOAD the site (an offline key's does nothing)
//        +--------------------------+     chevron (the right 22 px) = the site menu (MainWindow's SiteMenu)
//
// • DATA: the shown keys (MapMarkersMirror.Keys, IsShown) go into the "anvil-sitekeys" source as points with their
//   network, ink, chevron ink and whether they are the loaded site; rebuilt (once per batch of changes) when the site
//   list, a key's rules or its status change. The hovered zone is a one-point source of its own, "anvil-sitekey-marks",
//   so a hover rebuilds only that.
// • LOOK: a MapIcon bakes its colours in, so there is one layer per ink (glyph, chevron, name, selected edge), each
//   filtered to its ink. Every layer draws above the labels, and the names (a text layer marked so too) above the keys.
// • HIT-TESTING is done here, not by a feature query: a key is a box, and NativeMaps' icon hits are circles. Each shown
//   key is placed with TryLocationToPoint and the pointer tested against its box; the nearest key wins.
// • HOVER lifts the zone under the pointer one step (the load zone only while the site can load), shows the hand cursor
//   and the key's tooltip (a chip in NativeMapHost.xaml, under the key).
// • CLICK (MainWindow.NativeMapClicks.cs, and the state isolation's click) checks the keys first; a press that drags
//   pans the map, as anywhere else.
// • PANES: the keys show in pane 0 only, as on the page (ApplyNativePaneLayers hides them in the others).

using System;
using System.Buffers;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Anvil.Models;
using Anvil.Services;
using Microsoft.Extensions.Logging;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Features;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.WinUI;
using NativeMapView = NativeMaps.WinUI.MapView;

namespace Anvil
{
	public sealed partial class MainWindow
	{
		private const string NativeSiteKeysSource = "anvil-sitekeys";
		private const string NativeSiteKeyMarksSource = "anvil-sitekey-marks";

		// The key's box in pixels from the site: 86 x 22 (glyph cell 22, the ICAO with its margins, chevron cell 22).
		private const float NativeKeyHalfWidth = 43;
		private const float NativeKeyHalfHeight = 11;
		private const float NativeKeyCorner = 6;
		// Where the chevron's zone starts, and the centres of the glyph and chevron cells; the ICAO starts at NativeKeyTextX.
		private const float NativeKeyMenuFrom = NativeKeyHalfWidth - 22;
		private const float NativeKeyGlyphX = -NativeKeyHalfWidth + 11;
		private const float NativeKeyChevronX = NativeKeyHalfWidth - 11;
		private const float NativeKeyTextX = -NativeKeyHalfWidth + 25;
		// The site menu opens this far under the key, as the page's does.
		private const double NativeKeyMenuGap = 4;

		// The key's chrome: one grey face, its hover step and its edge, in both themes (radar-site-keys.css).
		private static readonly ColorRgba NativeKeyFace = ColorRgba.FromHex("#2B2D31");
		private static readonly ColorRgba NativeKeyHover = ColorRgba.FromHex("#36393E");
		private static readonly ColorRgba NativeKeyEdge = ColorRgba.FromHex("#4A4E55");

		private static readonly RadarSiteClass[] NativeKeyNetworks = [RadarSiteClass.Operational, RadarSiteClass.Tdwr, RadarSiteClass.Research];
		private static readonly SiteAvailability[] NativeKeyStates = [SiteAvailability.Online, SiteAvailability.Offline, SiteAvailability.Unknown];

		// The layers, made once (style layers compare icons and filters as objects, so restyling keeps the keys' meshes).
		private static readonly IReadOnlyList<StyleLayer> NativeSiteKeyLayerList = MakeNativeSiteKeyLayers();

		/// <summary>Every key layer's id: hidden in the panes after the first (ApplyNativePaneLayers).</summary>
		private static readonly IReadOnlyList<string> NativeSiteKeyLayerIds = NativeSiteKeyLayerList.Select(l => l.Id).ToList();

		private readonly GeoJsonSource _nativeSiteKeys = new();
		private readonly GeoJsonSource _nativeSiteKeyMarks = new();

		// The keys whose changes are listened to, whether a rebuild is already queued, and what the pointer is over.
		private IReadOnlyList<RadarSiteKey> _nativeKeysWatched = Array.Empty<RadarSiteKey>();
		private bool _nativeKeysRebuildQueued;
		private (RadarSiteKey Key, bool Menu)? _nativeKeyHover;

		// Called once from InitNativeMarkers.
		private void InitNativeSiteKeys(MapMarkersMirror markers)
		{
			markers.PropertyChanged += (_, e) =>
			{
				if (e.PropertyName != nameof(MapMarkersMirror.Keys)) return;
				WatchNativeKeys(markers.Keys);
				QueueNativeKeysRebuild();
			};
			WatchNativeKeys(markers.Keys);
		}

		// From OnNativeMapViewLoaded / Unloaded.
		private void StartNativeSiteKeys(NativeMapView view)
		{
			view.AddSource(NativeSiteKeysSource, _nativeSiteKeys);
			view.AddSource(NativeSiteKeyMarksSource, _nativeSiteKeyMarks);
			view.MapPointerMoved += OnNativeKeyPointerMoved;
			view.MapPointerExited += OnNativeKeyPointerExited;
			SetNativeSiteKeysData();
		}

		private void StopNativeSiteKeys(NativeMapView view)
		{
			view.MapPointerMoved -= OnNativeKeyPointerMoved;
			view.MapPointerExited -= OnNativeKeyPointerExited;
			view.RemoveSource(NativeSiteKeysSource);
			view.RemoveSource(NativeSiteKeyMarksSource);
			_nativeKeyHover = null;
			NativeMapHost.HoveredSiteKey = null;
		}

		private IEnumerable<StyleLayer> NativeSiteKeyLayers() => NativeSiteKeyLayerList;

		private void WatchNativeKeys(IReadOnlyList<RadarSiteKey> keys)
		{
			foreach (var key in _nativeKeysWatched)
				key.PropertyChanged -= OnNativeKeyChanged;
			_nativeKeysWatched = keys;
			foreach (var key in keys)
				key.PropertyChanged += OnNativeKeyChanged;
		}

		private void OnNativeKeyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(RadarSiteKey.IsShown) or nameof(RadarSiteKey.IsSelected) or nameof(RadarSiteKey.Ink))
				QueueNativeKeysRebuild();
		}

		// A rule or status change touches up to every key at once, each raising its own change: they are gathered into one
		// rebuild, run as soon as the change that raised them is finished (the mirror runs on the UI thread).
		private void QueueNativeKeysRebuild()
		{
			if (_nativeKeysRebuildQueued) return;
			_nativeKeysRebuildQueued = true;
			if (!DispatcherQueue.TryEnqueue(() =>
			{
				_nativeKeysRebuildQueued = false;
				SetNativeSiteKeysData();
			}))
				_nativeKeysRebuildQueued = false;
		}

		// The shown keys into the source (a couple of hundred points at most, so it is written on the spot).
		private void SetNativeSiteKeysData()
		{
			if (NativeMapHost.View is null || _nativeMarkers is not { } markers) return;
			try
			{
				_nativeSiteKeys.SetData(NativeKeysGeoJson(markers.Keys.Where(k => k.IsShown)));
				// The hovered key may have gone, changed its status (an offline key's load zone has no hover) or its tooltip.
				if (_nativeKeyHover is { } hover)
					SetNativeKeyHover(NativeMapHost.View, hover.Key.IsShown ? hover : null, force: true);
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps could not draw the radar-site keys");
			}
		}

		private static string NativeKeysGeoJson(IEnumerable<RadarSiteKey> keys)
		{
			var buffer = new ArrayBufferWriter<byte>();
			using (var json = new Utf8JsonWriter(buffer))
			{
				json.WriteStartObject();
				json.WriteString("type", "FeatureCollection");
				json.WriteStartArray("features");
				foreach (var key in keys)
				{
					WriteNativeKeyPoint(json, key.Longitude, key.Latitude);
					json.WriteString("id", key.Id);
					json.WriteString("net", NativeKeyNetworkName(key.Network));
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
		private static void WriteNativeKeyPoint(Utf8JsonWriter json, double longitude, double latitude)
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

		private static string NativeKeyNetworkName(RadarSiteClass network) => network switch
		{
			RadarSiteClass.Tdwr => "tdwr",
			RadarSiteClass.Research => "research",
			_ => "nexrad",
		};

		// ── Hit-testing ──

		/// <summary>
		/// The shown key under a point of the view, and whether the point is on its chevron; null when none. Keys live in
		/// pane 0 only. Where keys overlap, the one whose site is nearest the point wins.
		/// </summary>
		private (RadarSiteKey Key, bool Menu)? NativeSiteKeyAt(NativeMapView view, Windows.Foundation.Point position)
		{
			if (_nativeMarkers is not { } markers || !view.GetPaneBounds(0).Contains(position.X, position.Y)) return null;
			(RadarSiteKey Key, bool Menu)? best = null;
			var bestDistance = double.MaxValue;
			foreach (var key in markers.Keys)
			{
				if (!key.IsShown || !view.TryLocationToPoint(new GeoPoint(key.Longitude, key.Latitude), 0, out var site)) continue;
				double dx = position.X - site.X, dy = position.Y - site.Y;
				if (Math.Abs(dx) > NativeKeyHalfWidth || Math.Abs(dy) > NativeKeyHalfHeight) continue;
				var distance = dx * dx + dy * dy;
				if (distance >= bestDistance) continue;
				bestDistance = distance;
				best = (key, dx >= NativeKeyMenuFrom);
			}
			return best;
		}

		/// <summary>
		/// For the shared click: a click on a key loads its site (its glyph and name) or opens the site menu under it (its
		/// chevron). True when a key took the click.
		/// </summary>
		private bool TryNativeSiteKeyClick(NativeMapView view, MapPointerEventArgs e)
		{
			if (e.Pane != 0 || NativeSiteKeyAt(view, e.Position) is not { } hit) return false;
			if (hit.Menu)
			{
				// Under the key's bottom-left corner, in the host's pixels (the view fills the host).
				if (view.TryLocationToPoint(new GeoPoint(hit.Key.Longitude, hit.Key.Latitude), 0, out var site))
					OnRadarSiteMenuRequested(hit.Key.Id, site.X - NativeKeyHalfWidth, site.Y + NativeKeyHalfHeight + NativeKeyMenuGap);
			}
			else if (hit.Key.CanLoad)
			{
				ViewModel.Radar.OnRadarSiteClicked(hit.Key.Id);
			}
			return true;
		}

		// ── Hover ──

		private void OnNativeKeyPointerMoved(object? sender, MapPointerEventArgs e)
		{
			if (sender is not NativeMapView view) return;
			SetNativeKeyHover(view, e.Pane == 0 ? NativeSiteKeyAt(view, e.Position) : null, force: false);
		}

		private void OnNativeKeyPointerExited(object? sender, EventArgs e)
		{
			if (sender is NativeMapView view) SetNativeKeyHover(view, null, force: false);
		}

		private void SetNativeKeyHover(NativeMapView view, (RadarSiteKey Key, bool Menu)? hover, bool force)
		{
			var same = hover?.Key == _nativeKeyHover?.Key && hover?.Menu == _nativeKeyHover?.Menu;
			if (same && !force) return;
			_nativeKeyHover = hover;
			view.ShowsHandCursor = hover is not null || _nativeHoveredState is not null;
			NativeMapHost.HoveredSiteKey = hover?.Key;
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
						WriteNativeKeyPoint(json, h.Key.Longitude, h.Key.Latitude);
						json.WriteString("k", h.Menu ? "menu" : "load");
						json.WriteEndObject();
						json.WriteEndObject();
						json.WriteEndArray();
						json.WriteEndObject();
					}
					_nativeSiteKeyMarks.SetData(Encoding.UTF8.GetString(buffer.WrittenSpan));
				}
				else
				{
					_nativeSiteKeyMarks.Clear();
				}
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "NativeMaps could not draw the site key hover");
			}
		}

		// ── The look ──

		// radar-site-keys.css's layers, bottom to top: the face, the selected and hovered lifts, the edge (chrome, or the
		// loaded site's own ink), the glyphs, the chevrons and the names.
		private static List<StyleLayer> MakeNativeSiteKeyLayers()
		{
			const string layer = GeoJsonSource.DefaultLayerName;
			const string keys = NativeSiteKeysSource;
			const string marks = NativeSiteKeyMarksSource;
			var selected = FeatureFilter.Is("sel", "1");
			var inks = NativeKeyNetworks.SelectMany(n => NativeKeyStates.Select(s => RadarSiteKey.InkOf(s, n))).Distinct().ToList();
			var chevronInks = NativeKeyNetworks.SelectMany(n => NativeKeyStates.Select(s => RadarSiteKey.ChevronInkOf(s, n))).Distinct().ToList();

			var layers = new List<StyleLayer>
			{
				new IconStyleLayer("anvil-sitekey-face", keys, layer, NativeKeyPill(NativeKeyFace, -NativeKeyHalfWidth, NativeKeyHalfWidth, true, true))
					{ DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-selected-face", keys, layer, NativeKeyPill(NativeKeyHover, -NativeKeyHalfWidth, NativeKeyHalfWidth, true, true))
					{ Filter = selected, DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-hover-load", marks, layer, NativeKeyPill(NativeKeyHover, -NativeKeyHalfWidth, NativeKeyMenuFrom, true, false))
					{ Filter = FeatureFilter.Is("k", "load"), DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-hover-menu", marks, layer, NativeKeyPill(NativeKeyHover, NativeKeyMenuFrom, NativeKeyHalfWidth, false, true))
					{ Filter = FeatureFilter.Is("k", "menu"), DrawsAboveLabels = true },
				new IconStyleLayer("anvil-sitekey-edge", keys, layer, NativeKeyOutline(NativeKeyEdge))
					{ DrawsAboveLabels = true },
			};
			foreach (var ink in inks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-selected-edge-{ink}", keys, layer, NativeKeyOutline(ColorRgba.FromHex(ink)))
					{ Filter = FeatureFilter.All(selected, FeatureFilter.Is("ink", ink)), DrawsAboveLabels = true });
			}
			foreach (var network in NativeKeyNetworks)
			{
				var name = NativeKeyNetworkName(network);
				foreach (var ink in NativeKeyStates.Select(s => RadarSiteKey.InkOf(s, network)).Distinct())
				{
					layers.Add(new IconStyleLayer($"anvil-sitekey-glyph-{name}-{ink}", keys, layer, NativeKeyGlyph(network, ColorRgba.FromHex(ink)))
						{ Filter = FeatureFilter.All(FeatureFilter.Is("net", name), FeatureFilter.Is("ink", ink)), DrawsAboveLabels = true });
				}
			}
			foreach (var ink in chevronInks)
			{
				layers.Add(new IconStyleLayer($"anvil-sitekey-chevron-{ink}", keys, layer, NativeKeyChevron(ColorRgba.FromHex(ink)))
					{ Filter = FeatureFilter.Is("chev", ink), DrawsAboveLabels = true });
			}
			foreach (var ink in inks)
			{
				layers.Add(new SymbolStyleLayer($"anvil-sitekey-name-{ink}", keys, layer, "id", 12, ColorRgba.FromHex(ink))
				{
					Filter = FeatureFilter.Is("ink", ink), Font = LabelFonts.NotoSansMedium, HaloWidth = 0,
					Anchor = LabelAnchor.Left, Offset = new Vector2(NativeKeyTextX, 0), AllowOverlap = true, DrawsAboveLabels = true,
				});
			}
			return layers;
		}

		// The key's box from x = left to x = right, the left and right corners rounded or square, filled.
		private static MapIcon NativeKeyPill(ColorRgba color, float left, float right, bool roundLeft, bool roundRight) =>
			MapIcon.Create(icon => icon.Fill(color, NativeKeyBox(left, right, -NativeKeyHalfHeight, NativeKeyHalfHeight,
				roundLeft ? NativeKeyCorner : 0, roundRight ? NativeKeyCorner : 0)));

		// The key's 1 px edge, drawn inside its box as a XAML Border's is.
		private static MapIcon NativeKeyOutline(ColorRgba color) =>
			MapIcon.Create(icon => icon.Stroke(color, 1, closed: true, NativeKeyBox(-NativeKeyHalfWidth + 0.5f, NativeKeyHalfWidth - 0.5f,
				-NativeKeyHalfHeight + 0.5f, NativeKeyHalfHeight - 0.5f, NativeKeyCorner - 0.5f, NativeKeyCorner - 0.5f)));

		// A rectangle's outline, clockwise from the top-left, with rounded left and right corners of the given radii.
		private static Vector2[] NativeKeyBox(float left, float right, float top, float bottom, float leftRadius, float rightRadius)
		{
			var points = new List<Vector2>();
			NativeKeyCornerArc(points, left, top, leftRadius, 180, 270, left + leftRadius, top + leftRadius);
			NativeKeyCornerArc(points, right, top, rightRadius, 270, 360, right - rightRadius, top + rightRadius);
			NativeKeyCornerArc(points, right, bottom, rightRadius, 0, 90, right - rightRadius, bottom - rightRadius);
			NativeKeyCornerArc(points, left, bottom, leftRadius, 90, 180, left + leftRadius, bottom - leftRadius);
			return points.ToArray();
		}

		// One corner: the corner point itself when square, else a quarter circle round (cx, cy) from one angle to the other
		// (degrees, y down, so 270 is up).
		private static void NativeKeyCornerArc(List<Vector2> points, float x, float y, float radius, float from, float to, float cx, float cy)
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
		private static MapIcon NativeKeyGlyph(RadarSiteClass network, ColorRgba ink) => MapIcon.Create(icon =>
		{
			var origin = new Vector2(NativeKeyGlyphX - 7.5f, -7.5f);
			Vector2 P(float x, float y) => origin + new Vector2(x, y);
			switch (network)
			{
				case RadarSiteClass.Tdwr:
				{
					// A plane, nose up: its rounded nose is two short curves.
					var plane = new List<Vector2> { P(7.5f, 1.25f) };
					NativeKeyCubic(plane, P(7.5f, 1.25f), P(7.875f, 1.25f), P(8.125f, 1.8125f), P(8.125f, 2.5f));
					plane.AddRange((Vector2[])[P(8.125f, 5.75f), P(12.5f, 8.25f), P(12.5f, 9.4375f), P(8.125f, 8.1875f), P(8.125f, 10.625f),
						P(9.375f, 11.5625f), P(9.375f, 12.5f), P(7.5f, 11.875f), P(5.625f, 12.5f), P(5.625f, 11.5625f),
						P(6.875f, 10.625f), P(6.875f, 8.1875f), P(2.5f, 9.4375f), P(2.5f, 8.25f), P(6.875f, 5.75f), P(6.875f, 2.5f)]);
					NativeKeyCubic(plane, P(6.875f, 2.5f), P(6.875f, 1.8125f), P(7.125f, 1.25f), P(7.5f, 1.25f));
					plane.RemoveAt(plane.Count - 1); // the last curve ends where the outline began
					icon.Fill(ink, plane.ToArray());
					break;
				}
				case RadarSiteClass.Research:
				{
					// A flask: its rim, then its body with rounded bottom corners.
					const float w = 1.25f;
					NativeKeyStroke(icon, ink, w, P(5.625f, 1.875f), P(9.375f, 1.875f));
					var flask = new List<Vector2> { P(6.25f, 1.875f), P(6.25f, 5), P(3.5f, 10.1875f) };
					NativeKeyCubic(flask, P(3.5f, 10.1875f), P(3.2f, 10.9f), P(3.75f, 11.875f), P(4.5625f, 11.875f));
					flask.Add(P(10.4375f, 11.875f));
					NativeKeyCubic(flask, P(10.4375f, 11.875f), P(11.25f, 11.875f), P(11.8f, 10.9f), P(11.5f, 10.1875f));
					flask.AddRange((Vector2[])[P(8.75f, 5), P(8.75f, 1.875f)]);
					NativeKeyStroke(icon, ink, w, flask.ToArray());
					break;
				}
				default:
				{
					// A radar sweep: a dot and two arcs round it, up to the right.
					var centre = P(3.75f, 11.25f);
					icon.Fill(ink, NativeKeyCircle(centre, 1.1665f));
					NativeKeyStroke(icon, ink, 1.667f, NativeKeyArc(centre, 3.75f));
					NativeKeyStroke(icon, ink, 1.667f, NativeKeyArc(centre, 7.917f));
					break;
				}
			}
		});

		// The chevron, the XAML key's 13 px path centred in the 22 px chevron cell.
		private static MapIcon NativeKeyChevron(ColorRgba ink) => MapIcon.Create(icon =>
		{
			var origin = new Vector2(NativeKeyChevronX - 6.5f, -6.5f);
			NativeKeyStroke(icon, ink, 1.408f, origin + new Vector2(3.25f, 4.875f), origin + new Vector2(6.5f, 8.125f), origin + new Vector2(9.75f, 4.875f));
		});

		// An open stroke with round ends (a small disc on each end: NativeMaps strokes have square ends).
		private static void NativeKeyStroke(MapIcon.Builder icon, ColorRgba ink, float width, params Vector2[] points)
		{
			icon.Stroke(ink, width, closed: false, points);
			icon.Fill(ink, NativeKeyCircle(points[0], width / 2));
			icon.Fill(ink, NativeKeyCircle(points[^1], width / 2));
		}

		private static Vector2[] NativeKeyCircle(Vector2 centre, float radius)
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
		private static Vector2[] NativeKeyArc(Vector2 centre, float radius)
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
		private static void NativeKeyCubic(List<Vector2> points, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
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
