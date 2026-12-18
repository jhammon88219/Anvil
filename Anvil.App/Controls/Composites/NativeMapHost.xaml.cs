using System;
using System.Collections.Generic;
using System.Linq;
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

		// Where the user dropped the card (its top left on this control), or null while it sits on its feature; where it was when
		// the drag began; and the outline its line runs to (null = the clicked point itself).
		private global::Windows.Foundation.Point? _popupMovedTo;
		private global::Windows.Foundation.Point _popupDragStart;
		private IReadOnlyList<IReadOnlyList<GeoPoint>>? _popupOutline;

		// True from a card's opening until the map moves or the user takes hold of it: while it is, the card chooses again between
		// its feature and beside it when its size or the room changes (PastCast's text arrives after the card opened).
		private bool _popupAutoPlace;

		// The line to a dot stops outside its selected ring (MapOverlayStormReports).
		private const double PopupDotClearance = 10;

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

		// -- The panes --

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

		// -- The markers (reticle, search pin) --

		/// <summary>What the markers show: the page's marker state, mirrored (MapService.Markers).</summary>
		public MapMarkersMirror? Markers
		{
			get => (MapMarkersMirror?)GetValue(MarkersProperty);
			set => SetValue(MarkersProperty, value);
		}

		public static readonly DependencyProperty MarkersProperty =
			DependencyProperty.Register(nameof(Markers), typeof(MapMarkersMirror), typeof(NativeMapHost), new PropertyMetadata(null));

		/// <summary>The range-ring handle's and range ruler's handles and chip (MapOverlayScope sets them).</summary>
		public NativeScopeOverlay? Scope
		{
			get => (NativeScopeOverlay?)GetValue(ScopeProperty);
			set => SetValue(ScopeProperty, value);
		}

		public static readonly DependencyProperty ScopeProperty =
			DependencyProperty.Register(nameof(Scope), typeof(NativeScopeOverlay), typeof(NativeMapHost), new PropertyMetadata(null));

		/// <summary>The radar Inspect readouts, one per pane (MapOverlayRadar.Inspect.cs sets them).</summary>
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

		/// <summary>A radar site began to load: its key gets a ring that fills over <paramref name="seconds"/>.</summary>
		public void StartSiteKeyLoading(RadarSiteKey key, double seconds)
		{
			if (MapSiteKeyLoadingRing is not { } ring) return; // the view is not built
			MapItemsPanel.SetLongitude(ring, key.Longitude);
			MapItemsPanel.SetLatitude(ring, key.Latitude);
			ring.Start(key, seconds);
		}

		/// <summary>The load ended, with its picture up (<paramref name="isShown"/>) or without one.</summary>
		public void StopSiteKeyLoading(bool isShown) => MapSiteKeyLoadingRing?.Stop(isShown);

		/// <summary>A new frame is about to show for the loaded site: a beam turns on its key.</summary>
		public void StartSiteKeySweep(RadarSiteKey key)
		{
			if (MapSiteKeyFrameSweep is not { } sweep) return; // the view is not built
			MapItemsPanel.SetLongitude(sweep, key.Longitude);
			MapItemsPanel.SetLatitude(sweep, key.Latitude);
			sweep.Start(key);
		}

		/// <summary>The wait ended, with the new frame on the map (<paramref name="isShown"/>) or without one.</summary>
		public void StopSiteKeySweep(bool isShown) => MapSiteKeyFrameSweep?.Stop(isShown);

		/// <summary>The reticle was dropped somewhere new by a drag.</summary>
		public event EventHandler<GeoPoint>? UserLocationDragged;

		/// <summary>A marker was clicked: "user" for the reticle, "place" for the search pin (MarkersViewModel's ids).</summary>
		public event EventHandler<string>? MarkerClicked;

		// x:Bind helpers for a marker's place and words. Not whether it SHOWS: x:Bind never calls a function whose argument
		// became null, so a removed marker would stay up. Visibility binds to the mirror's HasPlace / HasUserLocation.
		public double PlaceLongitude(MapMarkerPoint? point) => point?.Longitude ?? double.NaN;

		public double PlaceLatitude(MapMarkerPoint? point) => point?.Latitude ?? double.NaN;

		public Visibility HasLabel(MapMarkerPoint? point) => point is { HasLabel: true } ? Visibility.Visible : Visibility.Collapsed;

		public string PointLabel(MapMarkerPoint? point) => point?.Label ?? string.Empty;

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

		/// <summary>Where the open popup's tip points (meaningful while <see cref="OpenPopup"/> is not null).</summary>
		public GeoPoint OpenPopupAt => _popupAt;

		/// <summary>The map pane the open popup is in (0 unless the map is split).</summary>
		public int OpenPopupPane => _popupPane;

		/// <summary>
		/// Opens the popup card on <paramref name="at"/>, replacing any card already open, as MapLibre's single popup does.
		/// It follows the map as it pans and zooms, and hides while its point is out of view. Nothing while no view is built.
		/// With the map split, it opens in <paramref name="pane"/> (the one clicked; pane 0 by default).
		/// </summary>
		/// <param name="keepPlace">The same card says more now (its text arrived): where the user dragged it, it stays. Otherwise
		/// it opens on its feature, or beside it when part of the card would be cut off there.</param>
		/// <param name="isFlying">The map is flying to the feature: the card waits on it, whatever room there is now.</param>
		public void ShowPopup(GeoPoint at, MapPopup popup, int pane = 0, bool keepPlace = false, bool isFlying = false)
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
			if (!keepPlace)
			{
				ForgetPopupMove();
				_popupAutoPlace = !isFlying;
			}
			PopupCard.Popup = popup;
			PopupCard.Visibility = Visibility.Visible;
			// First the overlays, which select what the card is about: its outline is what the card goes beside. Then a layout, for
			// the card's size.
			PopupChanged?.Invoke(this, EventArgs.Empty);
			PopupCard.UpdateLayout();
			PlacePopupAgain();
		}

		/// <summary><see cref="OpenPopup"/> changed: a card opened, says something else, or closed.</summary>
		public event EventHandler? PopupChanged;

		/// <summary>Closes the popup card, if one is open.</summary>
		public void ClosePopup()
		{
			if (_popupView is not { } view) return;
			view.CameraChanged -= OnPopupViewCameraChanged;
			_popupView = null;
			ForgetPopupMove();
			PlacePopupLine();
			PopupCard.Visibility = Visibility.Collapsed;
			PopupCard.Popup = null;
			PopupChanged?.Invoke(this, EventArgs.Empty);
		}

		private void OnNativeMapViewLoaded(object sender, RoutedEventArgs e) => MapViewLoaded?.Invoke(sender, e);

		private void OnNativeMapViewUnloaded(object sender, RoutedEventArgs e)
		{
			ClosePopup();
			MapViewUnloaded?.Invoke(sender, e);
		}

		private void OnPopupCloseRequested(object? sender, EventArgs e)
		{
			var popup = OpenPopup;
			ClosePopup();
			if (popup is not null) PopupDismissed?.Invoke(this, popup);
		}

		/// <summary>The USER closed the card (its X, its action, or its bottom edge dragged all the way up): what it said.</summary>
		public event EventHandler<MapPopup>? PopupDismissed;

		/// <summary>The open card's Map | Pane switch was pressed: the <c>DetailsPlace</c> token the text should move to.</summary>
		public event EventHandler<string>? PopupPlaceRequested;

		private void OnPopupPlaceRequested(object? sender, string place) => PopupPlaceRequested?.Invoke(this, place);

		private void OnPopupViewCameraChanged(object? sender, EventArgs e)
		{
			_popupAutoPlace = false;
			PlacePopup();
		}

		// The card's height is only known after layout, and it changes with what it says.
		private void OnPopupCardSizeChanged(object sender, SizeChangedEventArgs e) => PlacePopupAgain();

		// -- The card's size (the drag itself is the card's) --

		/// <summary>How much of a card's text shows (a <see cref="DetailsHeight"/> size): one for every card.</summary>
		public double PopupSize
		{
			get => PopupCard.DetailsSize;
			set => PopupCard.DetailsSize = value;
		}

		/// <summary>The user dragged the open card to a new <see cref="PopupSize"/>.</summary>
		public event EventHandler? PopupResized;

		private void OnPopupResized(object? sender, EventArgs e) => PopupResized?.Invoke(this, EventArgs.Empty);

		// A card on its feature hangs by its bottom, the very edge being dragged: it comes off, so that its top stays put.
		private void OnPopupResizeStarted(object? sender, EventArgs e) => TakePopupOff(PopupTopLeft);

		// -- The card dragged off its feature (see the XAML header) --

		/// <summary>The outline of what the open card is about, for its line: null when it is about a point, empty while it is not
		/// on the map. Asked when a drag starts and on <see cref="RefreshPopupOutline"/>; MapOverlayStack sets it.</summary>
		public Func<IReadOnlyList<IReadOnlyList<GeoPoint>>?>? PopupOutline { get; set; }

		/// <summary>The overlays changed (a new frame, an updated warning): the moved card's line runs to the outline as it is
		/// now. Nothing while the card sits on its feature.</summary>
		public void RefreshPopupOutline()
		{
			if (_popupMovedTo is null) return;
			_popupOutline = PopupOutline?.Invoke();
			PlacePopupLine();
		}

		private Thickness _popupInsets;

		/// <summary>What covers the map's edges (the top bar, the temporal panes, the time strip): a moved card stays clear of
		/// them, or its header could be lost underneath.</summary>
		public Thickness PopupInsets
		{
			get => _popupInsets;
			set
			{
				if (_popupInsets == value) return;
				_popupInsets = value;
				OnOpenMapChanged();
			}
		}

		private void OnPopupLayerSizeChanged(object sender, SizeChangedEventArgs e) => OnOpenMapChanged();

		// The part of the map nothing covers.
		private ScreenBox OpenMap => new(PopupInsets.Left, PopupInsets.Top,
			PopupLayer.ActualWidth - PopupInsets.Right, PopupLayer.ActualHeight - PopupInsets.Bottom);

		private void OnOpenMapChanged()
		{
			PopupCard.MostHeight = Math.Max(0, OpenMap.Bottom - OpenMap.Top);
			PlacePopupAgain();
		}

		private global::Windows.Foundation.Point PopupTopLeft => new(Canvas.GetLeft(PopupCard), Canvas.GetTop(PopupCard));

		// Off its feature, with the line, by the user's hand.
		private void TakePopupOff(global::Windows.Foundation.Point topLeft)
		{
			_popupAutoPlace = false;
			SetPopupAside(topLeft);
		}

		private void SetPopupAside(global::Windows.Foundation.Point topLeft)
		{
			_popupMovedTo = topLeft;
			_popupOutline = PopupOutline?.Invoke();
			PopupCard.IsMoved = true;
		}

		private void OnPopupDragStarted(object? sender, EventArgs e)
		{
			_popupDragStart = PopupTopLeft;
			TakePopupOff(_popupDragStart);
		}

		private void OnPopupDragged(object? sender, global::Windows.Foundation.Point by)
		{
			if (_popupMovedTo is null) return;
			_popupMovedTo = OnOpenMap(new global::Windows.Foundation.Point(_popupDragStart.X + by.X, _popupDragStart.Y + by.Y));
			PlacePopup();
		}

		private void OnPopupPutBackRequested(object? sender, EventArgs e)
		{
			ForgetPopupMove();
			_popupAutoPlace = true;
			PlacePopupAgain();
		}

		private void ForgetPopupMove()
		{
			PopupCard.EndDrag();
			_popupAutoPlace = false;
			PutPopupOn();
		}

		private void PutPopupOn()
		{
			PopupCard.IsMoved = false;
			_popupMovedTo = null;
			_popupOutline = null;
		}

		// The nearest place where the whole card is on the uncovered map. A card too big for it keeps its header in reach.
		private global::Windows.Foundation.Point OnOpenMap(global::Windows.Foundation.Point topLeft)
		{
			var map = OpenMap;
			return new global::Windows.Foundation.Point(
				Math.Round(Math.Max(map.Left, Math.Min(topLeft.X, map.Right - PopupCard.ActualWidth))),
				Math.Round(Math.Max(map.Top, Math.Min(topLeft.Y, map.Bottom - PopupCard.BoxHeight))));
		}

		// The moved card's line, or none (MapPopupLeader says where). In code because its ends are computed from the map's camera;
		// the lines themselves are in the XAML.
		private void PlacePopupLine()
		{
			var line = FindPopupLine();
			var visibility = line is null ? Visibility.Collapsed : Visibility.Visible;
			PopupLine.Visibility = visibility;
			PopupLineCasing.Visibility = visibility;
			if (line is not var (from, to)) return;
			PopupLine.X1 = PopupLineCasing.X1 = from.X;
			PopupLine.Y1 = PopupLineCasing.Y1 = from.Y;
			PopupLine.X2 = PopupLineCasing.X2 = to.X;
			PopupLine.Y2 = PopupLineCasing.Y2 = to.Y;
		}

		private ((double X, double Y) From, (double X, double Y) To)? FindPopupLine()
		{
			if (_popupMovedTo is null || _popupView is not { } view || !view.TryLocationToPoint(_popupAt, _popupPane, out var spot)) return null;
			var left = Canvas.GetLeft(PopupCard);
			var top = Canvas.GetTop(PopupCard);
			var card = new ScreenBox(left, top, left + PopupCard.ActualWidth, top + PopupCard.BoxHeight);
			var bounds = view.GetPaneBounds(_popupPane);
			var pane = new ScreenBox(bounds.X, bounds.Y, bounds.X + bounds.Width, bounds.Y + bounds.Height);
			return _popupOutline is { } outline
				? MapPopupLeader.ToOutline(card, (spot.X, spot.Y), outline.Select(ring => OnView(view, ring)).ToList(), pane)
				: MapPopupLeader.ToPoint(card, (spot.X, spot.Y), PopupDotClearance, pane);
		}

		// A corner behind a tilted camera has no place on the view and is left out.
		private IReadOnlyList<(double X, double Y)> OnView(MapView view, IReadOnlyList<GeoPoint> ring)
		{
			var points = new List<(double X, double Y)>(ring.Count);
			foreach (var corner in ring)
			{
				if (view.TryLocationToPoint(corner, _popupPane, out var point)) points.Add((point.X, point.Y));
			}
			return points;
		}

		// The card's size, or the room for it, changed. Until the map or the user moves anything, it chooses its place afresh: on
		// its feature if the whole card shows there, else beside it with the line (MapPopupPlace).
		private void PlacePopupAgain()
		{
			if (_popupAutoPlace && _popupView is { } view && PopupCard.ActualWidth > 0
				&& view.TryLocationToPoint(_popupAt, _popupPane, out var spot))
			{
				var left = spot.X - PopupCard.ActualWidth / 2;
				var top = spot.Y - PopupCard.ActualHeight - TipClearance;
				var onFeature = new ScreenBox(left, top, left + PopupCard.ActualWidth, top + PopupCard.BoxHeight);
				if (MapPopupPlace.Fits(onFeature, OpenMap)) PutPopupOn();
				else
				{
					var points = PopupOutline?.Invoke()?.SelectMany(ring => OnView(view, ring)).ToList();
					ScreenBox? outline = points is { Count: > 0 }
						? new ScreenBox(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y))
						: null;
					var place = MapPopupPlace.Beside(outline, (spot.X, spot.Y), PopupCard.ActualWidth, PopupCard.BoxHeight, OpenMap);
					SetPopupAside(new global::Windows.Foundation.Point(place.Left, place.Top));
				}
			}
			PlacePopup();
		}

		// The card's bottom centre (its tip) on the point, or out of sight while the point is off its pane. Once moved: where it
		// was dropped, whatever the map does, kept clear of whatever covers the map's edges now.
		private void PlacePopup()
		{
			if (_popupView is not { } view) return;
			if (_popupMovedTo is { } movedTo)
			{
				var place = OnOpenMap(movedTo);
				Canvas.SetLeft(PopupCard, place.X);
				Canvas.SetTop(PopupCard, place.Y);
				PopupCard.Opacity = 1;
				PopupCard.IsHitTestVisible = true;
				PlacePopupLine();
				return;
			}
			PlacePopupLine();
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
