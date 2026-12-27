using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Features;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Text;
using NativeMaps.Core.Tiles;
using NativeMaps.WinUI.Rendering;
using NativeMaps.WinUI.Text;

namespace NativeMaps.WinUI
{
	/// <summary>
	/// A vector map drawn with Direct3D. Add one or more tile sources with <see cref="AddSource"/> under the names the
	/// <see cref="MapStyle"/> uses, and position it with the camera properties (bindable, see MapView.Properties.cs).
	/// Drag to pan; right-drag (or Ctrl+drag) to rotate sideways and tilt up and down; scroll the mouse wheel to zoom
	/// smoothly toward the pointer. Split it into linked panes with <see cref="Panes"/>.
	/// </summary>
	/// <remarks>
	/// The map is drawn on demand: only when the view moves, resizes, a tile finishes loading, or a zoom is still
	/// gliding, never on a fixed timer, so an idle map costs no GPU time. A request to draw waits for the next screen
	/// refresh (CompositionTarget.Rendering), and many requests before then still draw once.
	/// The view does not own its sources: an app that adds a source it opened (a PMTiles file, say) disposes it after
	/// removing it or closing the view.
	/// </remarks>
	public sealed partial class MapView : UserControl
	{
		// One mouse-wheel notch (120 units) zooms by half a level.
		private const double ZoomPerWheelNotch = 0.5;

		// Rotate and tilt drag speeds, in degrees per pixel of pointer movement (MapLibre's values).
		private const double BearingPerPixel = 0.8;
		private const double PitchPerPixel = 0.5;

		private readonly SmoothZoom _smoothZoom = new();
		private readonly DirectWriteTextEngine _textEngine = new();
		private readonly GlyphAtlas _glyphAtlas = new();
		private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
		private readonly List<(string Name, ITileSource Source)> _sources = new();
		private readonly List<TileMeshCache> _tileCaches = new();
		private readonly Microsoft.UI.Dispatching.DispatcherQueue _dispatcher;
		private readonly EventHandler<TileCoord> _onTileLoaded;
		private readonly EventHandler<TileLoadFailedEventArgs> _onTileFailed;
		private readonly EventHandler _onTilesChanged;
		private MapRenderer? _renderer;
		// Where the renderer's frames go on screen; made and dropped with the renderer (it is tied to the renderer's device).
		private MapSurface? _surface;
		private bool _renderQueued;
		private TimeSpan _lastFrameTime;
		private Windows.Foundation.Point? _dragFrom;

		// Where a press that may still be a click started; cleared once the pointer moves further than ClickSlop.
		private Windows.Foundation.Point? _clickFrom;

		// How far (device-independent pixels, across plus down) a press may move and still be a click, not a drag.
		private const double ClickSlop = 4;
		private bool _dragRotates;
		private bool _syncingCameraProperties;
		private CameraState _lastCameraState;

		public MapView()
		{
			InitializeComponent();
			_dispatcher = DispatcherQueue;
			// Tiles finish loading on background threads; drawing must happen on the UI thread.
			_onTileLoaded = (_, _) => _dispatcher.TryEnqueue(Invalidate);
			_onTileFailed = (_, e) => TileFailed?.Invoke(this, e);
			// A source's data changed (it may say so from any thread): its tiles load again, the old ones showing until then.
			_onTilesChanged = (sender, _) => _dispatcher.TryEnqueue(() => ReloadSource(sender));
		}

		/// <summary>
		/// The camera itself, for what the properties do not cover (such as <see cref="MapCamera.ZoomAround"/> or
		/// converting between screen and map positions). After changing it directly, call <see cref="Invalidate"/>.
		/// </summary>
		public MapCamera Camera { get; } = new();

		/// <summary>The sources added so far, by name.</summary>
		public IReadOnlyList<(string Name, ITileSource Source)> Sources => _sources;

		/// <summary>
		/// Raised when a tile cannot be read or decoded. One the source failed to deliver is tried again after a wait
		/// (<see cref="TileLoadFailedEventArgs.RetryAfter"/>); one that cannot be decoded is left blank. Raised on a
		/// background thread.
		/// </summary>
		public event EventHandler<TileLoadFailedEventArgs>? TileFailed;

		/// <summary>
		/// Raised on the UI thread each time the map has been drawn and handed to the screen. Whatever the style held when
		/// the draw was asked for (a new image layer, say) is on screen once this fires.
		/// </summary>
		public event EventHandler? Rendered;

		/// <summary>
		/// Shows tiles from <paramref name="source"/> wherever the style's layers name <paramref name="name"/>. Adding a
		/// name again replaces that source. A source whose data can change (<see cref="IChangingTileSource"/>, such as a
		/// GeoJSON source) is redrawn whenever it says so.
		/// </summary>
		public void AddSource(string name, ITileSource source)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(name);
			ArgumentNullException.ThrowIfNull(source);
			RemoveSource(name);
			_sources.Add((name, source));
			if (source is IChangingTileSource changing)
				changing.TilesChanged += _onTilesChanged;
			RebuildTileCaches();
			Invalidate();
		}

		/// <summary>Stops showing the source added as <paramref name="name"/>. Returns false if there was none.</summary>
		public bool RemoveSource(string name)
		{
			var index = _sources.FindIndex(s => s.Name == name);
			if (index < 0)
				return false;
			if (_sources[index].Source is IChangingTileSource changing)
				changing.TilesChanged -= _onTilesChanged;
			_sources.RemoveAt(index);
			RebuildTileCaches();
			Invalidate();
			return true;
		}

		private void ReloadSource(object? source)
		{
			foreach (var cache in _tileCaches)
			{
				if (ReferenceEquals(cache.Source, source))
				{
					cache.Reload();
					MapTrace.Sink?.Invoke($"reload\t{cache.SourceName}"); // zoom trace
				}
			}
			Invalidate();
		}

		/// <summary>
		/// Makes a font file (TrueType or OpenType) available to label styles under <paramref name="name"/>, beside the
		/// built-in Noto Sans faces (<see cref="LabelFonts"/>). Registering a name again replaces it.
		/// </summary>
		public void RegisterFont(string name, string path, int faceIndex = 0)
		{
			_textEngine.RegisterFont(name, path, faceIndex);
			// Glyphs already drawn or measured under this name may belong to the old font.
			_glyphAtlas.Clear();
			_renderer?.ForgetShapedText();
			Invalidate();
		}

		/// <summary>Asks for the map to be drawn again at the next screen refresh.</summary>
		public void Invalidate()
		{
			if (_renderQueued)
				return;
			_renderQueued = true;
			CompositionTarget.Rendering += OnRendering;
		}

		// One tile cache per source, each building meshes for the current style. A cache is kept when its source is the same
		// and its meshes are still right for the new style (TileMeshBuilder.BuildsSameMeshes): so an app that changes only
		// its overlay's layers (appended after the basemap's) never makes the basemap reload, and a colour or opacity change
		// reloads nothing at all. When only filters changed (a time filter following a replay), the cache is kept and
		// restyled: its tiles are rebuilt with the old ones showing meanwhile, so nothing blinks.
		private void RebuildTileCaches()
		{
			var old = _tileCaches.ToList();
			_tileCaches.Clear();
			foreach (var (name, source) in _sources)
			{
				var kept = old.Find(c => c.SourceName == name && ReferenceEquals(c.Source, source)
					&& TileMeshBuilder.HasSameLayout(c.Style, MapStyle, name));
				if (kept != null)
				{
					if (!TileMeshBuilder.BuildsSameMeshes(kept.Style, MapStyle, name))
					{
						kept.Restyle(MapStyle);
						MapTrace.Sink?.Invoke($"restyle\t{name}"); // zoom trace
					}
					old.Remove(kept);
					_tileCaches.Add(kept);
					continue;
				}
				// zoom trace: this source starts empty, so whatever it showed blanks until its tiles load again
				MapTrace.Sink?.Invoke($"newcache\t{name}\t{(old.Exists(c => c.SourceName == name) ? "replaced" : "first")}");
				var cache = new TileMeshCache(source, name, MapStyle);
				cache.TileLoaded += _onTileLoaded;
				// A failed tile's retry wait is over: drawing again asks for it, which fetches it.
				cache.RetryDue += _onTileLoaded;
				cache.TileFailed += _onTileFailed;
				_tileCaches.Add(cache);
			}
			foreach (var cache in old)
			{
				cache.TileLoaded -= _onTileLoaded;
				cache.RetryDue -= _onTileLoaded;
				cache.TileFailed -= _onTileFailed;
			}
		}

		private void OnRendering(object? sender, object e)
		{
			CompositionTarget.Rendering -= OnRendering;
			_renderQueued = false;

			var started = System.Diagnostics.Stopwatch.GetTimestamp();
			var now = _clock.Elapsed;
			var seconds = (now - _lastFrameTime).TotalSeconds;
			_lastFrameTime = now;
			// The first frame of a glide follows an idle gap; count it as one ordinary frame, not the whole gap.
			if (_smoothZoom.IsActive && _smoothZoom.Step(Camera, Math.Min(seconds, 1.0 / 30)))
				Invalidate();
			StepGlide(now);

			SyncCameraProperties();
			if (_renderer == null || _surface == null)
				return;

			var ok = _renderer.Render(Camera, MapStyle, _tileCaches, PaneDraws(), _surface);
			if (!ok)
			{
				// The GPU was reset (driver update, sleep, docking). Start again with a fresh device.
				DestroyRenderer();
				CreateRenderer();
				Invalidate();
				return;
			}
			LastDrawTimings = _renderer.LastTimings with { Total = System.Diagnostics.Stopwatch.GetElapsedTime(started) };
			// zoom trace: one line per drawn frame
			MapTrace.Sink?.Invoke($"frame\tz {Camera.Zoom:0.000}\tgap {seconds * 1000:0}\tdraw {LastDrawTimings.Total.TotalMilliseconds:0.0}\tnew {LastDrawTimings.NewGpuTiles}\t{string.Join("; ", _renderer.TraceWaiting)}");
			Rendered?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>How long the last draw took on the UI thread, and where the time went. Read it in <see cref="Rendered"/>.</summary>
		public MapDrawTimings LastDrawTimings { get; private set; }

		private void OnLoaded(object sender, RoutedEventArgs e)
		{
			if (_xamlRoot != null)
				_xamlRoot.Changed -= OnXamlRootChanged;
			_xamlRoot = XamlRoot;
			_xamlRoot.Changed += OnXamlRootChanged;
			CreateRenderer();
			Invalidate();
		}

		private void OnUnloaded(object sender, RoutedEventArgs e)
		{
			if (_renderQueued)
			{
				CompositionTarget.Rendering -= OnRendering;
				_renderQueued = false;
			}
			if (_xamlRoot != null)
			{
				_xamlRoot.Changed -= OnXamlRootChanged;
				_xamlRoot = null;
			}
			DestroyRenderer();
		}

		// Kept to unsubscribe on unload, when XamlRoot may already be gone.
		private XamlRoot? _xamlRoot;

		// The window's display scale may have changed (moved to another screen, or the Windows scale setting changed).
		private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ResizeToPanel();

		private void CreateRenderer()
		{
			_renderer = new MapRenderer(_textEngine, _glyphAtlas);
			_surface = new MapSurface(MapSurfaceGrid, _renderer.Device);
			var (width, height) = PixelSize();
			_renderer.Resize(width, height, PixelsPerDip);
			_surface.Resize(width, height, PixelsPerDip);
			UpdateViewport();
		}

		private void DestroyRenderer()
		{
			if (_renderer == null)
				return;
			_surface?.Dispose();
			_surface = null;
			_renderer.Dispose();
			_renderer = null;
		}

		private void OnSurfaceSizeChanged(object sender, SizeChangedEventArgs e) => ResizeToPanel();

		private void ResizeToPanel()
		{
			UpdateViewport();
			if (_renderer != null && _surface != null)
			{
				var (width, height) = PixelSize();
				_renderer.Resize(width, height, PixelsPerDip);
				_surface.Resize(width, height, PixelsPerDip);
			}
			Invalidate();
		}

		// Physical pixels per device-independent pixel: the window's display scale (1.5 at 150%).
		private double PixelsPerDip => XamlRoot?.RasterizationScale ?? 1;

		// The camera sees one pane (every pane is the same size and shows the same view); the overlay covers the primary one.
		private void UpdateViewport()
		{
			var width = MapSurfaceGrid.ActualWidth;
			var height = MapSurfaceGrid.ActualHeight;
			if (width <= 0 || height <= 0)
				return;
			var (paneWidth, paneHeight) = Panes.PaneSize(width, height);
			if (paneWidth > 0 && paneHeight > 0)
				Camera.SetViewport(paneWidth, paneHeight);
			PlaceOverlay();
		}

		// Code, not XAML: the primary pane's place is worked out from the view's size and Panes (MapPanes.Bounds). The
		// clip keeps markers near a pane's edge from spilling into the next pane.
		private void PlaceOverlay()
		{
			var bounds = GetPaneBounds(0);
			OverlayPresenter.Margin = new Thickness(bounds.X, bounds.Y, 0, 0);
			OverlayPresenter.Width = bounds.Width;
			OverlayPresenter.Height = bounds.Height;
			OverlayPresenter.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, bounds.Width, bounds.Height) };
		}

		/// <summary>
		/// Where pane <paramref name="pane"/> is on the view, in device-independent pixels (see <see cref="Panes"/>). A pane
		/// number out of range gives pane 0.
		/// </summary>
		public PaneBounds GetPaneBounds(int pane) =>
			Panes.Bounds(pane, MapSurfaceGrid.ActualWidth, MapSurfaceGrid.ActualHeight);

		/// <summary>The pane a point of the view is in; a point in a gutter counts for the nearest pane.</summary>
		public int PaneAt(Windows.Foundation.Point position) =>
			Panes.PaneAt(position.X, position.Y, MapSurfaceGrid.ActualWidth, MapSurfaceGrid.ActualHeight);

		/// <summary>
		/// Leaves the style layers with the given ids out of pane <paramref name="pane"/> (null or none: that pane draws
		/// every layer again). For panes that show different things over the same map, such as one product per pane. A hidden
		/// layer is also left out of <see cref="QueryFeaturesAsync"/> for a point in that pane.
		/// </summary>
		public void SetHiddenLayers(int pane, IEnumerable<string>? layerIds)
		{
			var ids = layerIds?.ToHashSet();
			if (ids is { Count: > 0 })
				_hiddenLayers[pane] = ids;
			else if (!_hiddenLayers.Remove(pane))
				return;
			Invalidate();
		}

		private readonly Dictionary<int, HashSet<string>> _hiddenLayers = new();

		// Each pane's place on the frame in physical pixels, for the renderer.
		private List<PaneDraw> PaneDraws()
		{
			var scaleX = PixelsPerDip;
			var scaleY = PixelsPerDip;
			var draws = new List<PaneDraw>(Panes.Count);
			for (var pane = 0; pane < Panes.Count; pane++)
			{
				var bounds = GetPaneBounds(pane);
				var left = (int)Math.Round(bounds.X * scaleX);
				var top = (int)Math.Round(bounds.Y * scaleY);
				var right = (int)Math.Round((bounds.X + bounds.Width) * scaleX);
				var bottom = (int)Math.Round((bounds.Y + bounds.Height) * scaleY);
				draws.Add(new PaneDraw(left, top, right - left, bottom - top, _hiddenLayers.GetValueOrDefault(pane)));
			}
			return draws;
		}

		// A point of the view as seen by the camera: relative to the top-left corner of the given pane.
		private Windows.Foundation.Point InPane(Windows.Foundation.Point position, int pane)
		{
			var bounds = GetPaneBounds(pane);
			return new Windows.Foundation.Point(position.X - bounds.X, position.Y - bounds.Y);
		}

		// The map's size in physical pixels: its device-independent size times the display scale (1.5 at 150%).
		private (int Width, int Height) PixelSize() =>
			((int)Math.Ceiling(MapSurfaceGrid.ActualWidth * PixelsPerDip),
			 (int)Math.Ceiling(MapSurfaceGrid.ActualHeight * PixelsPerDip));

		/// <summary>
		/// The map was clicked: pressed and released (left button, touch or pen) without moving further than a few pixels,
		/// so not a drag. Use <see cref="QueryFeaturesAsync"/> with <see cref="MapPointerEventArgs.Position"/> to find what
		/// was clicked.
		/// </summary>
		public event EventHandler<MapPointerEventArgs>? MapClicked;

		/// <summary>
		/// The pointer moved over the map without a button held (a hover), for highlighting what is under it with
		/// <see cref="QueryFeaturesAsync"/>. Not raised while dragging.
		/// </summary>
		public event EventHandler<MapPointerEventArgs>? MapPointerMoved;

		/// <summary>The pointer left the map: a hover highlight should go.</summary>
		public event EventHandler? MapPointerExited;

		/// <summary>
		/// Shows the hand cursor over the map instead of the arrow, to say that what is under the pointer can be clicked.
		/// The app sets it from its hover handling.
		/// </summary>
		public bool ShowsHandCursor
		{
			get => _showsHandCursor;
			set
			{
				if (_showsHandCursor == value)
					return;
				_showsHandCursor = value;
				UpdateCursor();
			}
		}

		/// <summary>
		/// Shows the crosshair cursor over the map instead of the arrow, for a mode that reads the map at a point (the app's
		/// value readout). The hand cursor wins while both are set.
		/// </summary>
		public bool ShowsCrosshairCursor
		{
			get => _showsCrosshairCursor;
			set
			{
				if (_showsCrosshairCursor == value)
					return;
				_showsCrosshairCursor = value;
				UpdateCursor();
			}
		}

		private bool _showsHandCursor;
		private bool _showsCrosshairCursor;

		private void UpdateCursor()
		{
			var shape = _showsHandCursor ? Microsoft.UI.Input.InputSystemCursorShape.Hand
				: _showsCrosshairCursor ? Microsoft.UI.Input.InputSystemCursorShape.Cross
				: (Microsoft.UI.Input.InputSystemCursorShape?)null;
			ProtectedCursor = shape is { } s ? Microsoft.UI.Input.InputSystemCursor.Create(s) : null;
		}

		/// <summary>
		/// Moves the camera to frame a box on the map (see <see cref="MapCamera.FitBounds"/>), gliding there over
		/// <paramref name="duration"/> (0.7 s by default; zero jumps). Keeps the bearing and tilt. Any pan, zoom or rotate
		/// by the user stops the glide where it is.
		/// </summary>
		public void FitBounds(GeoPoint southWest, GeoPoint northEast, ViewPadding padding = default, double maxZoom = 22,
			TimeSpan? duration = null)
		{
			var (center, zoom) = Camera.FitBounds(southWest, northEast, padding, maxZoom);
			GlideTo(center, zoom, duration ?? TimeSpan.FromMilliseconds(700));
		}

		/// <summary>
		/// Glides the camera to a center and zoom over <paramref name="duration"/> (zero jumps). The camera's limits apply,
		/// so a place near the world's edge ends up as near the middle of the view as the edge rule allows.
		/// </summary>
		public void GlideTo(WorldPoint center, double zoom, TimeSpan duration)
		{
			_smoothZoom.Stop();
			// Aim at where the camera can actually settle, so the glide lands on its last frame instead of being pulled
			// short by the limits partway through.
			(center, zoom) = Camera.Settle(center, zoom);
			if (duration <= TimeSpan.Zero)
			{
				_glide = null;
				Camera.SetCenterAndZoom(center, zoom);
				Invalidate();
				return;
			}
			_glide = new Glide(Camera.CenterWorld, Camera.Zoom, center, zoom, Camera.Bearing, Camera.Bearing, Camera.Pitch,
				Camera.Pitch, _clock.Elapsed, duration);
			Invalidate();
		}

		/// <summary>
		/// Turns the map back to north up and flat (bearing 0, tilt 0), gliding over <paramref name="duration"/> (0.5 s by
		/// default; zero jumps). Keeps the center and zoom; it turns the short way round. Any pan, zoom or rotate by the user
		/// stops it where it is.
		/// </summary>
		public void ResetOrientation(TimeSpan? duration = null)
		{
			_smoothZoom.Stop();
			var time = duration ?? TimeSpan.FromMilliseconds(500);
			if (time <= TimeSpan.Zero)
			{
				_glide = null;
				Camera.Bearing = 0;
				Camera.Pitch = 0;
				Invalidate();
				return;
			}
			// The short way round: 350 degrees turns on to 360, not back through 180.
			var toBearing = Camera.Bearing > 180 ? 360.0 : 0.0;
			_glide = new Glide(Camera.CenterWorld, Camera.Zoom, Camera.CenterWorld, Camera.Zoom, Camera.Bearing, toBearing,
				Camera.Pitch, 0, _clock.Elapsed, time);
			Invalidate();
		}

		// A camera move in progress: from where to where, starting when, lasting how long.
		private sealed record Glide(WorldPoint From, double FromZoom, WorldPoint To, double ToZoom, double FromBearing,
			double ToBearing, double FromPitch, double ToPitch, TimeSpan Start, TimeSpan Duration);

		private Glide? _glide;

		// One frame of a glide: fast at first, settling gently (cubic ease-out).
		private void StepGlide(TimeSpan now)
		{
			if (_glide is not { } glide)
				return;
			var t = Math.Clamp((now - glide.Start) / glide.Duration, 0, 1);
			var eased = 1 - Math.Pow(1 - t, 3);
			// Turn and tilt first, so the edge rule below judges the center at this frame's bearing.
			if (glide.FromBearing != glide.ToBearing)
				Camera.Bearing = glide.FromBearing + (glide.ToBearing - glide.FromBearing) * eased;
			if (glide.FromPitch != glide.ToPitch)
				Camera.Pitch = glide.FromPitch + (glide.ToPitch - glide.FromPitch) * eased;
			Camera.SetCenterAndZoom(
				new WorldPoint(glide.From.X + (glide.To.X - glide.From.X) * eased, glide.From.Y + (glide.To.Y - glide.From.Y) * eased),
				glide.FromZoom + (glide.ToZoom - glide.FromZoom) * eased);
			if (t < 1)
				Invalidate();
			else
				_glide = null;
		}

		private void OnPointerExited(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom == null)
				MapPointerExited?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>
		/// The features drawn under <paramref name="position"/> (device-independent pixels on the view), topmost first: what
		/// a click there landed on. Fills count when the point is inside; lines (and polygon outlines) when it is within
		/// half their width plus <paramref name="tolerancePixels"/>; dots when it is within their radius and ring plus
		/// <paramref name="tolerancePixels"/>. Labels are not counted. See <see cref="FeatureQuery"/>.
		/// </summary>
		/// <remarks>
		/// Each source's tile under the point is read again from the source rather than kept in memory, so the answer is
		/// asynchronous; for a local file or app data it is quick. A source that fails to deliver the tile is skipped.
		/// </remarks>
		/// <param name="sources">Only these sources, by name; null (the default) for all of them. Name them in a hover, which
		/// asks on every move: the basemap's tile is by far the largest to read.</param>
		public async Task<IReadOnlyList<FeatureHit>> QueryFeaturesAsync(Windows.Foundation.Point position, double tolerancePixels = 3,
			IReadOnlySet<string>? sources = null)
		{
			var pane = PaneAt(position);
			var hidden = _hiddenLayers.GetValueOrDefault(pane);
			position = InPane(position, pane);
			// The backdrop round the world has nothing on it.
			if (!Camera.TryScreenToWorld(position.X, position.Y, out var world) || !MapCamera.IsOnWorld(world))
				return [];
			var style = MapStyle;
			var zoom = Camera.Zoom;
			var x = world.X;
			var hits = new List<FeatureHit>();
			foreach (var (name, source) in _sources.ToList())
			{
				if (sources != null && !sources.Contains(name))
					continue;
				if (TileUnder(source, x, world.Y) is not { } visible)
					continue;
				byte[]? bytes;
				try
				{
					bytes = await source.GetTileAsync(visible.Tile);
				}
				catch (Exception)
				{
					continue;
				}
				if (bytes is null)
					continue;
				var scale = (double)(1 << visible.Tile.Z);
				hits.AddRange(FeatureQuery.Find(MvtTile.Parse(bytes), style, name, zoom,
					x * scale - visible.Tile.X, world.Y * scale - visible.Tile.Y,
					Camera.GetTileUnitsPerPixel(visible, 1), tolerancePixels));
			}
			if (hidden is { Count: > 0 })
				hits.RemoveAll(hit => hit.LayerIndex >= 0 && hit.LayerIndex < style.Layers.Count && hidden.Contains(style.Layers[hit.LayerIndex].Id));
			hits.Sort((a, b) => b.LayerIndex.CompareTo(a.LayerIndex));
			return hits;
		}

		/// <summary>
		/// Where <paramref name="location"/> is drawn on the view, in device-independent pixels, in the primary pane (the
		/// whole view when it is not split): for placing XAML (a popup,
		/// a marker) over the map. False when the location is behind the camera, as ground far below the bottom edge of a
		/// tilted view can be. The point may lie outside the pane.
		/// </summary>
		public bool TryLocationToPoint(GeoPoint location, out Windows.Foundation.Point position) =>
			TryLocationToPoint(location, 0, out position);

		/// <summary>
		/// Where <paramref name="location"/> is drawn in pane <paramref name="pane"/>, in device-independent pixels on the
		/// view (see <see cref="TryLocationToPoint(GeoPoint, out Windows.Foundation.Point)"/>).
		/// </summary>
		public bool TryLocationToPoint(GeoPoint location, int pane, out Windows.Foundation.Point position)
		{
			if (TryLocationToPanePoint(location, out position))
			{
				var bounds = GetPaneBounds(pane);
				position = new Windows.Foundation.Point(position.X + bounds.X, position.Y + bounds.Y);
				return true;
			}
			return false;
		}

		// The same, measured from the pane's own top-left corner (as the overlay, which covers the primary pane, is).
		internal bool TryLocationToPanePoint(GeoPoint location, out Windows.Foundation.Point position)
		{
			if (Camera.TryWorldToScreen(WebMercator.ToWorld(location), out var screenX, out var screenY))
			{
				position = new Windows.Foundation.Point(screenX, screenY);
				return true;
			}
			position = default;
			return false;
		}

		/// <summary>
		/// The map location under <paramref name="position"/> (device-independent pixels on the view, read in the pane it
		/// falls in), for dropping something where the user pointed or dragged. False when the point is on the backdrop
		/// beside the world, or looks above the horizon of a tilted view.
		/// </summary>
		public bool TryPointToLocation(Windows.Foundation.Point position, out GeoPoint location) =>
			TryPointToLocation(position, PaneAt(position), out location);

		/// <summary>
		/// The same, read in pane <paramref name="pane"/> whichever pane the point is in: for dragging something that lives
		/// in one pane (the overlay's markers, in the primary pane) without it jumping as the pointer crosses into the next.
		/// </summary>
		public bool TryPointToLocation(Windows.Foundation.Point position, int pane, out GeoPoint location)
		{
			position = InPane(position, pane);
			if (!Camera.TryScreenToWorld(position.X, position.Y, out var world) || !MapCamera.IsOnWorld(world))
			{
				location = default;
				return false;
			}
			location = WebMercator.ToGeo(world);
			return true;
		}

		// The tile of this source the map is drawing at a point of the main world copy (the deepest, should several cover
		// it), or null when none does.
		private VisibleTile? TileUnder(ITileSource source, double x, double y)
		{
			VisibleTile? found = null;
			foreach (var visible in Camera.GetVisibleTiles(source.MinZoom, source.MaxZoom))
			{
				var scale = (double)(1 << visible.Tile.Z);
				if (Math.Floor(x * scale) == visible.Tile.X && Math.Floor(y * scale) == visible.Tile.Y
					&& (found is not { } best || visible.Tile.Z > best.Tile.Z))
					found = visible;
			}
			return found;
		}

		private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom != null)
				return;
			var point = e.GetCurrentPoint(MapSurfaceGrid);
			var rotate = false;
			if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
			{
				var ctrl = (e.KeyModifiers & Windows.System.VirtualKeyModifiers.Control) != 0;
				if (point.Properties.IsRightButtonPressed || (point.Properties.IsLeftButtonPressed && ctrl))
					rotate = true;
				else if (!point.Properties.IsLeftButtonPressed)
					return;
			}

			if (MapInputGrid.CapturePointer(e.Pointer))
			{
				_smoothZoom.Stop();
				_glide = null;
				// The whole drag is read in the pane it started in, even where it crosses into the next one.
				_dragPane = PaneAt(point.Position);
				var inPane = InPane(point.Position, _dragPane);
				_dragFrom = inPane;
				_dragRotates = rotate;
				_pressPosition = point.Position;
				_pressCursor = Cursor(e);
				MapTrace.Sink?.Invoke($"press\tat {point.Position.X:0},{point.Position.Y:0}\tcursor {_pressCursor?.X},{_pressCursor?.Y}\tfrom {e.OriginalSource?.GetType().Name}"); // drag trace (temporary, docs/bugs.md U23)
				// A plain press may turn out to be a click; a rotate press never is.
				_clickFrom = rotate ? null : inPane;
				e.Handled = true;
			}
		}

		// The pane the drag under way started in.
		private int _dragPane;

		// Where the press was on the view, and where the mouse was on the screen then (null for a finger or a pen).
		private Windows.Foundation.Point _pressPosition;
		private NativeMethods.POINT? _pressCursor;

		// Where the pointer is on the view during a drag.
		// Important: a mouse is read from the REAL CURSOR, counted from the press, never from the event. While something is laid out
		// again under a held button, WinUI now and then sends a move with a false position far away. Panning to one threw the map to
		// another part of the world (docs/bugs.md U23).
		private Windows.Foundation.Point DragPosition(PointerRoutedEventArgs e)
		{
			var told = e.GetCurrentPoint(MapSurfaceGrid).Position;
			if (_pressCursor is not { } from || Cursor(e) is not { } now)
				return told;
			var scale = XamlRoot?.RasterizationScale ?? 1;
			var real = new Windows.Foundation.Point(_pressPosition.X + (now.X - from.X) / scale, _pressPosition.Y + (now.Y - from.Y) / scale);
			if (MapTrace.Sink is { } sink && Math.Abs(told.X - real.X) + Math.Abs(told.Y - real.Y) > 100) // drag trace
				sink($"FALSE\ttold {told.X:0},{told.Y:0}\treal {real.X:0},{real.Y:0}\tgenerated {e.IsGenerated}\tfrom {e.OriginalSource?.GetType().Name}");
			return real;
		}

		private static NativeMethods.POINT? Cursor(PointerRoutedEventArgs e) =>
			e.Pointer.PointerDeviceType is PointerDeviceType.Mouse or PointerDeviceType.Touchpad && NativeMethods.GetCursorPos(out var cursor) ? cursor : null;

		private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom is not { } from)
			{
				if (MapPointerMoved != null)
				{
					var at = e.GetCurrentPoint(MapSurfaceGrid).Position;
					var pane = PaneAt(at);
					var inPane = InPane(at, pane);
					if (Camera.TryScreenToWorld(inPane.X, inPane.Y, out var over))
					{
						// Onto the backdrop counts as leaving the map, so a hover highlight goes.
						if (MapCamera.IsOnWorld(over))
							MapPointerMoved(this, new MapPointerEventArgs(at, WebMercator.ToGeo(over), pane));
						else
							MapPointerExited?.Invoke(this, EventArgs.Empty);
					}
				}
				return;
			}
			var to = InPane(DragPosition(e), _dragPane);
			if (_clickFrom is { } start && Math.Abs(to.X - start.X) + Math.Abs(to.Y - start.Y) > ClickSlop)
				_clickFrom = null;
			if (_dragRotates)
			{
				// Sideways turns the map around the view's center; up tilts toward the horizon, down back to flat.
				Camera.Bearing -= (to.X - from.X) * BearingPerPixel;
				Camera.Pitch -= (to.Y - from.Y) * PitchPerPixel;
			}
			else
			{
				Camera.Pan(from.X, from.Y, to.X, to.Y);
			}
			_dragFrom = to;
			Invalidate();
			e.Handled = true;
		}

		private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom == null)
				return;
			_dragFrom = null;
			MapInputGrid.ReleasePointerCapture(e.Pointer);
			e.Handled = true;

			if (_clickFrom is not null)
			{
				_clickFrom = null;
				var position = DragPosition(e);
				var inPane = InPane(position, _dragPane);
				// A click on the backdrop beside the world is not a click on the map.
				if (Camera.TryScreenToWorld(inPane.X, inPane.Y, out var world) && MapCamera.IsOnWorld(world))
					MapClicked?.Invoke(this, new MapPointerEventArgs(position, WebMercator.ToGeo(world), _dragPane));
			}
		}

		private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
		{
			_glide = null;
			var point = e.GetCurrentPoint(MapSurfaceGrid);
			var notches = point.Properties.MouseWheelDelta / 120.0;
			if (!_smoothZoom.IsActive)
				_lastFrameTime = _clock.Elapsed;
			var toward = InPane(point.Position, PaneAt(point.Position));
			_smoothZoom.ZoomBy(Camera, notches * ZoomPerWheelNotch, toward.X, toward.Y);
			Invalidate();
			e.Handled = true;
		}
	}
}
