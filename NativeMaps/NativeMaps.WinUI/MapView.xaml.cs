using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Text;
using NativeMaps.Core.Tiles;
using NativeMaps.WinUI.Rendering;
using NativeMaps.WinUI.Text;
using Vortice.DXGI;
using ISwapChainPanelNative = Vortice.WinUI.ISwapChainPanelNative;

namespace NativeMaps.WinUI
{
	/// <summary>
	/// A vector map drawn with Direct3D. Add one or more tile sources with <see cref="AddSource"/> under the names the
	/// <see cref="MapStyle"/> uses, and position it with the camera properties (bindable, see MapView.Properties.cs).
	/// Drag to pan; right-drag (or Ctrl+drag) to rotate sideways and tilt up and down; scroll the mouse wheel to zoom
	/// smoothly toward the pointer.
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
		private bool _renderQueued;
		private TimeSpan _lastFrameTime;
		private Windows.Foundation.Point? _dragFrom;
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
					cache.Reload();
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
						kept.Restyle(MapStyle);
					old.Remove(kept);
					_tileCaches.Add(kept);
					continue;
				}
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

			var now = _clock.Elapsed;
			var seconds = (now - _lastFrameTime).TotalSeconds;
			_lastFrameTime = now;
			// The first frame of a glide follows an idle gap; count it as one ordinary frame, not the whole gap.
			if (_smoothZoom.IsActive && _smoothZoom.Step(Camera, Math.Min(seconds, 1.0 / 30)))
				Invalidate();

			SyncCameraProperties();
			if (_renderer == null)
				return;

			var ok = _renderer.Render(Camera, MapStyle, _tileCaches);
			if (!ok)
			{
				// The GPU was reset (driver update, sleep, docking). Start again with a fresh device.
				DestroyRenderer();
				CreateRenderer();
				Invalidate();
			}
		}

		private void OnLoaded(object sender, RoutedEventArgs e)
		{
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
			DestroyRenderer();
		}

		private void CreateRenderer()
		{
			_renderer = new MapRenderer(_textEngine, _glyphAtlas);
			var (width, height) = PixelSize();
			var swapChain = _renderer.GetSwapChain(width, height);
			_renderer.Resize(width, height, MapSwapChainPanel.CompositionScaleX, MapSwapChainPanel.CompositionScaleY);
			SetPanelSwapChain(swapChain);
			UpdateViewport();
		}

		private void DestroyRenderer()
		{
			if (_renderer == null)
				return;
			SetPanelSwapChain(null);
			_renderer.Dispose();
			_renderer = null;
		}

		// Code, not XAML, by necessity: a swap chain can only be attached to a SwapChainPanel through its native COM
		// interface (ISwapChainPanelNative), which XAML has no way to reach.
		private void SetPanelSwapChain(IDXGISwapChain1? swapChain)
		{
			var unknown = WinRT.MarshalInspectable<SwapChainPanel>.FromManaged(MapSwapChainPanel);
			try
			{
				Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, typeof(ISwapChainPanelNative).GUID, out var nativePointer));
				using var native = new ISwapChainPanelNative(nativePointer);
				native.SetSwapChain(swapChain!).CheckError();
			}
			finally
			{
				Marshal.Release(unknown);
			}
		}

		private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e) => ResizeToPanel();

		private void OnPanelCompositionScaleChanged(SwapChainPanel sender, object args) => ResizeToPanel();

		private void ResizeToPanel()
		{
			UpdateViewport();
			if (_renderer != null)
			{
				var (width, height) = PixelSize();
				_renderer.Resize(width, height, MapSwapChainPanel.CompositionScaleX, MapSwapChainPanel.CompositionScaleY);
			}
			Invalidate();
		}

		private void UpdateViewport()
		{
			var width = MapSwapChainPanel.ActualWidth;
			var height = MapSwapChainPanel.ActualHeight;
			if (width > 0 && height > 0)
				Camera.SetViewport(width, height);
		}

		// The panel's size in physical pixels: its device-independent size times the display scale (1.5 at 150%).
		private (int Width, int Height) PixelSize() =>
			((int)Math.Ceiling(MapSwapChainPanel.ActualWidth * MapSwapChainPanel.CompositionScaleX),
			 (int)Math.Ceiling(MapSwapChainPanel.ActualHeight * MapSwapChainPanel.CompositionScaleY));

		private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom != null)
				return;
			var point = e.GetCurrentPoint(MapSwapChainPanel);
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
				_dragFrom = point.Position;
				_dragRotates = rotate;
				e.Handled = true;
			}
		}

		private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (_dragFrom is not { } from)
				return;
			var to = e.GetCurrentPoint(MapSwapChainPanel).Position;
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
		}

		private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
		{
			var point = e.GetCurrentPoint(MapSwapChainPanel);
			var notches = point.Properties.MouseWheelDelta / 120.0;
			if (!_smoothZoom.IsActive)
				_lastFrameTime = _clock.Elapsed;
			_smoothZoom.ZoomBy(Camera, notches * ZoomPerWheelNotch, point.Position.X, point.Position.Y);
			Invalidate();
			e.Handled = true;
		}
	}
}
