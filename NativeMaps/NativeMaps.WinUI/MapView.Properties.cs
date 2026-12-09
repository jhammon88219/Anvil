using Microsoft.UI.Xaml;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Themes.Protomaps;

namespace NativeMaps.WinUI
{
	/// <summary>
	/// The map view's bindable properties: where it looks and how it looks. They follow the map both ways: set them (or
	/// bind them, two-way, to a view model) to move the map, and they update as the user pans, zooms, rotates and tilts.
	/// </summary>
	public sealed partial class MapView
	{
		public static readonly DependencyProperty CenterLatitudeProperty = RegisterCameraProperty(nameof(CenterLatitude));

		public static readonly DependencyProperty CenterLongitudeProperty = RegisterCameraProperty(nameof(CenterLongitude));

		public static readonly DependencyProperty ZoomProperty = RegisterCameraProperty(nameof(Zoom));

		public static readonly DependencyProperty BearingProperty = RegisterCameraProperty(nameof(Bearing));

		public static readonly DependencyProperty PitchProperty = RegisterCameraProperty(nameof(Pitch));

		public static readonly DependencyProperty MapStyleProperty = DependencyProperty.Register(
			nameof(MapStyle), typeof(MapStyle), typeof(MapView), new PropertyMetadata(ProtomapsTheme.Light, OnMapStyleChanged));

		public static readonly DependencyProperty OverlayProperty = DependencyProperty.Register(
			nameof(Overlay), typeof(UIElement), typeof(MapView), new PropertyMetadata(null));

		public static readonly DependencyProperty PanesProperty = DependencyProperty.Register(
			nameof(Panes), typeof(MapPanes), typeof(MapView), new PropertyMetadata(MapPanes.Single, OnPanesChanged));

		/// <summary>
		/// How the view is split into panes (one, the default, fills it). Every pane shows the same camera: the camera
		/// properties describe each pane's view, a pan or zoom in any pane moves them all, and the tiles and labels are
		/// worked out once for all of them. The gutters between panes show the style's background colour; lay XAML over
		/// them for anything more. Leave layers out of single panes with <see cref="SetHiddenLayers"/>.
		/// </summary>
		public MapPanes Panes
		{
			get => (MapPanes)GetValue(PanesProperty);
			set => SetValue(PanesProperty, value);
		}

		/// <summary>
		/// XAML shown over the map's primary pane (pane 0; the whole view when it is not split), clipped to it: markers,
		/// pins and other controls. Put items that belong to map places in a <see cref="MapItemsPanel"/> (as an
		/// ItemsControl's panel, or on its own) and they follow the map as it moves. Only the elements themselves take the
		/// pointer; empty space lets presses through to pan the map.
		/// </summary>
		public UIElement? Overlay
		{
			get => (UIElement?)GetValue(OverlayProperty);
			set => SetValue(OverlayProperty, value);
		}

		/// <summary>The latitude at the middle of the view, in degrees north.</summary>
		public double CenterLatitude
		{
			get => (double)GetValue(CenterLatitudeProperty);
			set => SetValue(CenterLatitudeProperty, value);
		}

		/// <summary>The longitude at the middle of the view, in degrees east.</summary>
		public double CenterLongitude
		{
			get => (double)GetValue(CenterLongitudeProperty);
			set => SetValue(CenterLongitudeProperty, value);
		}

		/// <summary>The place at the middle of the view (both <see cref="CenterLatitude"/> and <see cref="CenterLongitude"/>).</summary>
		public GeoPoint Center
		{
			get => new(CenterLongitude, CenterLatitude);
			set
			{
				CenterLongitude = value.Longitude;
				CenterLatitude = value.Latitude;
			}
		}

		/// <summary>The zoom level: each step doubles the scale (the MapLibre and web-map convention).</summary>
		public double Zoom
		{
			get => (double)GetValue(ZoomProperty);
			set => SetValue(ZoomProperty, value);
		}

		/// <summary>The compass direction at the top of the view, in degrees clockwise from north.</summary>
		public double Bearing
		{
			get => (double)GetValue(BearingProperty);
			set => SetValue(BearingProperty, value);
		}

		/// <summary>The tilt in degrees: 0 looks straight down, up to 60 toward the horizon.</summary>
		public double Pitch
		{
			get => (double)GetValue(PitchProperty);
			set => SetValue(PitchProperty, value);
		}

		/// <summary>
		/// The look of the map. Changing it while the map is showing rebuilds every tile for the new style, so themes
		/// (light, dark, and so on) can be switched at any time.
		/// </summary>
		public MapStyle MapStyle
		{
			get => (MapStyle)GetValue(MapStyleProperty);
			set => SetValue(MapStyleProperty, value);
		}

		/// <summary>
		/// The view moved: a pan, zoom, rotation or tilt, by the user or by code. Raised once per drawn frame at most,
		/// after the camera properties above have been updated.
		/// </summary>
		public event EventHandler? CameraChanged;

		private static DependencyProperty RegisterCameraProperty(string name) =>
			DependencyProperty.Register(name, typeof(double), typeof(MapView), new PropertyMetadata(0.0, OnCameraPropertyChanged));

		// An app set a camera property: move the camera to match. Ignored while the map itself is updating them.
		private static void OnCameraPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var view = (MapView)d;
			if (view._syncingCameraProperties)
				return;
			view._smoothZoom.Stop();
			// Center and zoom together, so the edge rule judges the new center at the new zoom.
			view.Camera.SetCenterAndZoom(WebMercator.ToWorld(new GeoPoint(view.CenterLongitude, view.CenterLatitude)), view.Zoom);
			view.Camera.Bearing = view.Bearing;
			view.Camera.Pitch = view.Pitch;
			view.Invalidate();
		}

		private static void OnPanesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var view = (MapView)d;
			if (e.NewValue is null)
			{
				view.Panes = MapPanes.Single;
				return;
			}
			// The camera did not move, but every place on the view did: say so after the next frame, for XAML kept on the map.
			view._lastCameraState = default;
			view.ResizeToPanel();
		}

		private static void OnMapStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			var view = (MapView)d;
			view.RebuildTileCaches();
			view.Invalidate();
		}

		// After a frame: if the camera moved (by the user, an animation, limits, or code using Camera directly), bring the
		// properties up to date and tell the app.
		private void SyncCameraProperties()
		{
			var state = new CameraState(Camera.CenterWorld, Camera.Zoom, Camera.Bearing, Camera.Pitch);
			if (state == _lastCameraState)
				return;
			_lastCameraState = state;

			_syncingCameraProperties = true;
			try
			{
				var center = Camera.Center;
				CenterLatitude = center.Latitude;
				CenterLongitude = center.Longitude;
				Zoom = Camera.Zoom;
				Bearing = Camera.Bearing;
				Pitch = Camera.Pitch;
			}
			finally
			{
				_syncingCameraProperties = false;
			}
			CameraChanged?.Invoke(this, EventArgs.Empty);
		}

		private readonly record struct CameraState(WorldPoint Center, double Zoom, double Bearing, double Pitch);
	}
}
