using System;
using Anvil.Models;
using Anvil.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NativeMaps.Core.Cameras;
using NativeMaps.WinUI;

namespace Anvil.Controls.Composites
{
	/// <summary>NATIVE-MAP (bolt-on): the NativeMaps view's slot over the WebView map (see the XAML header). Builds the view
	/// while <see cref="IsActive"/> and drops it otherwise; the hand-over work is MainWindow's. Also shows the map's one
	/// popup card over the view, kept on its feature as the map moves.</summary>
	public sealed partial class NativeMapHost : UserControl
	{
		// How far above the feature's point the tip ends, so it touches a dot's edge rather than covering its centre.
		private const double TipClearance = 4;

		// Where the open card points, in which pane, and the view it follows (null while closed).
		private GeoPoint _popupAt;
		private int _popupPane;
		private MapView? _popupView;

		public NativeMapHost()
		{
			InitializeComponent();
		}

		/// <summary>True while NativeMaps is the picked engine: x:Load builds the view.</summary>
		public bool IsActive
		{
			get => (bool)GetValue(IsActiveProperty);
			set => SetValue(IsActiveProperty, value);
		}

		public static readonly DependencyProperty IsActiveProperty =
			DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(NativeMapHost), new PropertyMetadata(false));

		/// <summary>The NativeMaps view while it is built, otherwise null.</summary>
		public MapView? View => NativeMapView;

		// ── The panes ──

		/// <summary>How the map is split into panes (the radar view model's layout).</summary>
		public PaneLayout PaneLayout
		{
			get => (PaneLayout)GetValue(PaneLayoutProperty);
			set => SetValue(PaneLayoutProperty, value);
		}

		public static readonly DependencyProperty PaneLayoutProperty =
			DependencyProperty.Register(nameof(PaneLayout), typeof(PaneLayout), typeof(NativeMapHost), new PropertyMetadata(PaneLayout.Single));

		/// <summary>The theme's ground ("#RRGGBB", AppTheme.GroundColor): the grooves between panes.</summary>
		public string GroundColor
		{
			get => (string)GetValue(GroundColorProperty);
			set => SetValue(GroundColorProperty, value);
		}

		public static readonly DependencyProperty GroundColorProperty =
			DependencyProperty.Register(nameof(GroundColor), typeof(string), typeof(NativeMapHost), new PropertyMetadata("#0A0A0A"));

		// x:Bind helpers: the layout as NativeMaps panes (pane 0 bottom left, as map.js paneRects), and the grooves.
		public MapPanes NativePanes(PaneLayout layout) =>
			new(layout.Columns(), layout.Rows(), PaneLayoutInfo.GutterPx, BottomRowFirst: true);

		public GridLength GrooveAcross(PaneLayout layout) => new(layout.Columns() > 1 ? PaneLayoutInfo.GutterPx : 0);

		public GridLength GrooveDown(PaneLayout layout) => new(layout.Rows() > 1 ? PaneLayoutInfo.GutterPx : 0);

		public Visibility HasGrooveAcross(PaneLayout layout) => layout.Columns() > 1 ? Visibility.Visible : Visibility.Collapsed;

		public Visibility HasGrooveDown(PaneLayout layout) => layout.Rows() > 1 ? Visibility.Visible : Visibility.Collapsed;

		/// <summary>The view was built and loaded. Sender is the <see cref="MapView"/>.</summary>
		public event RoutedEventHandler? MapViewLoaded;

		/// <summary>The view is being dropped. Sender is the <see cref="MapView"/>.</summary>
		public event RoutedEventHandler? MapViewUnloaded;

		// ── The markers (radar-site keys, reticle, search pin) ──

		/// <summary>What the markers show: the page's marker state, mirrored (MapService.Markers).</summary>
		public MapMarkersMirror? Markers
		{
			get => (MapMarkersMirror?)GetValue(MarkersProperty);
			set => SetValue(MarkersProperty, value);
		}

		public static readonly DependencyProperty MarkersProperty =
			DependencyProperty.Register(nameof(Markers), typeof(MapMarkersMirror), typeof(NativeMapHost), new PropertyMetadata(null));

		/// <summary>The range-ring handle's and range ruler's handles and chip (MainWindow.NativeMapScope.cs sets them).</summary>
		public NativeScopeOverlay? Scope
		{
			get => (NativeScopeOverlay?)GetValue(ScopeProperty);
			set => SetValue(ScopeProperty, value);
		}

		public static readonly DependencyProperty ScopeProperty =
			DependencyProperty.Register(nameof(Scope), typeof(NativeScopeOverlay), typeof(NativeMapHost), new PropertyMetadata(null));

		/// <summary>The radar Inspect readouts, one per pane (MainWindow.NativeMapInspect.cs sets them).</summary>
		public NativeInspectOverlay? Inspect
		{
			get => (NativeInspectOverlay?)GetValue(InspectProperty);
			set => SetValue(InspectProperty, value);
		}

		public static readonly DependencyProperty InspectProperty =
			DependencyProperty.Register(nameof(Inspect), typeof(NativeInspectOverlay), typeof(NativeMapHost), new PropertyMetadata(null));

		// The box's size is needed to flip it at a pane's edge; the mark places it again with it.
		private void OnInspectBoxSizeChanged(object sender, SizeChangedEventArgs e)
		{
			if (sender is FrameworkElement { DataContext: NativeInspectMark mark })
				mark.BoxSize = e.NewSize;
		}

		/// <summary>
		/// A range-tool handle is being dragged: "handle" (the distance labels'), "knob" or "bead" (the ruler's), the map
		/// place under the pointer, and whether the drag just ended. The handle itself is moved by whoever listens (each
		/// keeps to its own track: the ring, or the spoke).
		/// </summary>
		public event EventHandler<(string Handle, GeoPoint At, bool Finished)>? ScopeHandleDragged;

		private string? _scopeDragging;

		private void OnScopeHandlePointerPressed(object sender, PointerRoutedEventArgs e)
		{
			if (sender is not FrameworkElement { Tag: string handle } element || View is null) return;
			e.Handled = true;
			_scopeDragging = handle;
			element.CapturePointer(e.Pointer);
		}

		private void OnScopeHandlePointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (_scopeDragging is not { } handle || View is not { } view) return;
			e.Handled = true;
			if (view.TryPointToLocation(e.GetCurrentPoint(view).Position, 0, out var at))
				ScopeHandleDragged?.Invoke(this, (handle, at, false));
		}

		private void OnScopeHandlePointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (_scopeDragging is not { } handle || View is not { } view) return;
			e.Handled = true;
			_scopeDragging = null;
			(sender as UIElement)?.ReleasePointerCapture(e.Pointer);
			if (view.TryPointToLocation(e.GetCurrentPoint(view).Position, 0, out var at))
				ScopeHandleDragged?.Invoke(this, (handle, at, true));
		}

		private void OnScopeHandlePointerCaptureLost(object sender, PointerRoutedEventArgs e) => _scopeDragging = null;

		/// <summary>SPC's sentence for an outlook with no risk areas, shown across CONUS; null for none.</summary>
		public string? OutlookNote
		{
			get => (string?)GetValue(OutlookNoteProperty);
			set => SetValue(OutlookNoteProperty, value);
		}

		public static readonly DependencyProperty OutlookNoteProperty =
			DependencyProperty.Register(nameof(OutlookNote), typeof(string), typeof(NativeMapHost), new PropertyMetadata(null));

		public Visibility HasText(string? text) => string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;

		/// <summary>A site key's name (or glyph) was clicked: load that site. The argument is its id.</summary>
		public event EventHandler<string>? SiteKeyLoadRequested;

		/// <summary>A site key's chevron was clicked: open the site menu under it. The element is the key.</summary>
		public event EventHandler<(string Id, FrameworkElement Key)>? SiteKeyMenuRequested;

		/// <summary>The reticle was dropped somewhere new by a drag.</summary>
		public event EventHandler<GeoPoint>? UserLocationDragged;

		/// <summary>A marker was clicked: "user" for the reticle, "place" for the search pin (MarkersViewModel's ids).</summary>
		public event EventHandler<string>? MarkerClicked;

		// x:Bind helpers for a marker that may be absent: where it is (NaN = nowhere), whether it shows, its words.
		public double PlaceLongitude(MapMarkerPoint? point) => point?.Longitude ?? double.NaN;

		public double PlaceLatitude(MapMarkerPoint? point) => point?.Latitude ?? double.NaN;

		public Visibility HasPoint(MapMarkerPoint? point) => point is null ? Visibility.Collapsed : Visibility.Visible;

		public Visibility HasLabel(MapMarkerPoint? point) => point is { HasLabel: true } ? Visibility.Visible : Visibility.Collapsed;

		public string PointLabel(MapMarkerPoint? point) => point?.Label ?? string.Empty;

		private void OnSiteKeyLoadClick(object sender, RoutedEventArgs e)
		{
			if (sender is FrameworkElement { Tag: string id }) SiteKeyLoadRequested?.Invoke(this, id);
		}

		private void OnSiteKeyMenuClick(object sender, RoutedEventArgs e)
		{
			// The menu opens under the whole key, as on the page: the key is the template's root, just inside its item container.
			if (sender is not FrameworkElement { Tag: string id } button) return;
			FrameworkElement key = button;
			while (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(key) is FrameworkElement parent and not ContentPresenter)
				key = parent;
			SiteKeyMenuRequested?.Invoke(this, (id, key));
		}

		// The search pin: its own press, so the map does not start a pan under it; a release on it is a click.
		private void OnPlacePinPointerPressed(object sender, PointerRoutedEventArgs e) => e.Handled = true;

		private void OnPlacePinPointerReleased(object sender, PointerRoutedEventArgs e)
		{
			e.Handled = true;
			MarkerClicked?.Invoke(this, "place");
		}

		// The reticle: press captures, a move beyond a few pixels drags it (it follows the pointer), the release drops it
		// there, or, without a drag, is a click.
		private const double ReticleDragSlop = 4;
		private global::Windows.Foundation.Point? _reticleFrom;
		private bool _reticleDragging;

		private void OnReticlePointerPressed(object sender, PointerRoutedEventArgs e)
		{
			if (View is not { } view) return;
			e.Handled = true;
			_reticleFrom = e.GetCurrentPoint(view).Position;
			_reticleDragging = false;
			UserReticle.CapturePointer(e.Pointer);
		}

		private void OnReticlePointerMoved(object sender, PointerRoutedEventArgs e)
		{
			if (_reticleFrom is not { } from || View is not { } view) return;
			e.Handled = true;
			var at = e.GetCurrentPoint(view).Position;
			if (!_reticleDragging && Math.Abs(at.X - from.X) + Math.Abs(at.Y - from.Y) < ReticleDragSlop) return;
			_reticleDragging = true;
			if (view.TryPointToLocation(at, 0, out var location))
			{
				// Moves the element itself while dragging; the drop sets the marker, which the binding then follows.
				MapItemsPanel.SetLongitude(UserReticle, location.Longitude);
				MapItemsPanel.SetLatitude(UserReticle, location.Latitude);
			}
		}

		private void OnReticlePointerReleased(object sender, PointerRoutedEventArgs e)
		{
			if (_reticleFrom is null) return;
			e.Handled = true;
			var dragged = _reticleDragging;
			EndReticleDrag();
			UserReticle.ReleasePointerCapture(e.Pointer);
			if (!dragged)
			{
				MarkerClicked?.Invoke(this, "user");
				return;
			}
			var dropped = new GeoPoint(MapItemsPanel.GetLongitude(UserReticle), MapItemsPanel.GetLatitude(UserReticle));
			if (!double.IsNaN(dropped.Longitude) && !double.IsNaN(dropped.Latitude))
				UserLocationDragged?.Invoke(this, dropped);
		}

		private void OnReticlePointerCaptureLost(object sender, PointerRoutedEventArgs e) => EndReticleDrag();

		private void EndReticleDrag()
		{
			_reticleFrom = null;
			_reticleDragging = false;
		}

		/// <summary>The popup that is open, or null.</summary>
		public MapPopup? OpenPopup => _popupView is null ? null : PopupCard.Popup;

		/// <summary>
		/// Opens the popup card on <paramref name="at"/>, replacing any card already open, as MapLibre's single popup does.
		/// It follows the map as it pans and zooms, and hides while its point is out of view. Nothing while no view is built.
		/// With the map split, it opens in <paramref name="pane"/> (the one clicked; pane 0 by default).
		/// </summary>
		public void ShowPopup(GeoPoint at, MapPopup popup, int pane = 0)
		{
			if (View is not { } view) return;
			if (!ReferenceEquals(_popupView, view))
			{
				ClosePopup();
				view.CameraChanged += OnPopupViewCameraChanged;
				_popupView = view;
			}
			_popupAt = at;
			_popupPane = pane;
			PopupCard.Popup = popup;
			PopupCard.Visibility = Visibility.Visible;
			PlacePopup();
		}

		/// <summary>Closes the popup card, if one is open.</summary>
		public void ClosePopup()
		{
			if (_popupView is { } view) view.CameraChanged -= OnPopupViewCameraChanged;
			_popupView = null;
			PopupCard.Visibility = Visibility.Collapsed;
			PopupCard.Popup = null;
		}

		private void OnNativeMapViewLoaded(object sender, RoutedEventArgs e) => MapViewLoaded?.Invoke(sender, e);

		private void OnNativeMapViewUnloaded(object sender, RoutedEventArgs e)
		{
			ClosePopup();
			MapViewUnloaded?.Invoke(sender, e);
		}

		private void OnPopupCloseRequested(object? sender, EventArgs e) => ClosePopup();

		private void OnPopupViewCameraChanged(object? sender, EventArgs e) => PlacePopup();

		// The card's height is only known after layout, and it changes with what it says.
		private void OnPopupCardSizeChanged(object sender, SizeChangedEventArgs e) => PlacePopup();

		// The card's bottom centre (its tip) on the point, or out of sight while the point is off its pane.
		private void PlacePopup()
		{
			if (_popupView is not { } view) return;
			var onView = view.TryLocationToPoint(_popupAt, _popupPane, out var point)
				&& view.GetPaneBounds(_popupPane).Contains(point.X, point.Y);
			PopupCard.Opacity = onView ? 1 : 0;
			PopupCard.IsHitTestVisible = onView;
			if (!onView) return;
			Canvas.SetLeft(PopupCard, Math.Round(point.X - PopupCard.ActualWidth / 2));
			Canvas.SetTop(PopupCard, Math.Round(point.Y - PopupCard.ActualHeight - TipClearance));
		}
	}
}
