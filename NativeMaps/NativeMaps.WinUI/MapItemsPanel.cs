using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NativeMaps.Core.Cameras;
using Windows.Foundation;

namespace NativeMaps.WinUI
{
	/// <summary>
	/// A panel that keeps each child on a map place: markers, pins, buttons. Give each child (or, in an ItemsControl, the
	/// root of its item template) a <see cref="LongitudeProperty"/> and <see cref="LatitudeProperty"/>, and optionally an
	/// <see cref="AnchorProperty"/> saying which point of the child sits on the place. Place the panel inside a
	/// <see cref="MapView"/>'s <see cref="MapView.Overlay"/>; it finds the view itself and follows it as it moves.
	/// </summary>
	/// <remarks>
	/// <para>
	/// In XAML, as the panel of an ItemsControl:
	/// <code>
	/// &lt;nativemaps:MapView.Overlay&gt;
	///   &lt;ItemsControl ItemsSource="{x:Bind Sites}"&gt;
	///     &lt;ItemsControl.ItemsPanel&gt;&lt;ItemsPanelTemplate&gt;&lt;nativemaps:MapItemsPanel/&gt;&lt;/ItemsPanelTemplate&gt;&lt;/ItemsControl.ItemsPanel&gt;
	///     &lt;ItemsControl.ItemTemplate&gt;&lt;DataTemplate x:DataType="local:Site"&gt;
	///       &lt;Button nativemaps:MapItemsPanel.Longitude="{x:Bind Longitude}" nativemaps:MapItemsPanel.Latitude="{x:Bind Latitude}"
	///               Content="{x:Bind Name}"/&gt;
	///     &lt;/DataTemplate&gt;&lt;/ItemsControl.ItemTemplate&gt;
	///   &lt;/ItemsControl&gt;
	/// &lt;/nativemaps:MapView.Overlay&gt;
	/// </code>
	/// </para>
	/// <para>
	/// Children are moved after each drawn frame in which the camera changed, so while the map moves they trail it by about
	/// a frame. A child whose place is behind the camera (far below a tilted view) or that has no place is moved out of
	/// sight; Collapsed children cost nothing.
	/// </para>
	/// </remarks>
	public sealed partial class MapItemsPanel : Panel
	{
		// Where a child with no place, or a place out of sight, is put: far off the view, so it neither shows nor takes clicks.
		private const double Away = -100_000;

		public static readonly DependencyProperty LongitudeProperty = DependencyProperty.RegisterAttached(
			"Longitude", typeof(double), typeof(MapItemsPanel), new PropertyMetadata(double.NaN, OnPlaceChanged));

		public static readonly DependencyProperty LatitudeProperty = DependencyProperty.RegisterAttached(
			"Latitude", typeof(double), typeof(MapItemsPanel), new PropertyMetadata(double.NaN, OnPlaceChanged));

		public static readonly DependencyProperty AnchorProperty = DependencyProperty.RegisterAttached(
			"Anchor", typeof(Point), typeof(MapItemsPanel), new PropertyMetadata(new Point(0.5, 0.5), OnPlaceChanged));

		private MapView? _view;

		public MapItemsPanel()
		{
			Loaded += (_, _) => Attach(FindView());
			Unloaded += (_, _) => Attach(null);
		}

		/// <summary>The longitude of the place a child sits on, in degrees east. NaN (the default) for none.</summary>
		public static double GetLongitude(DependencyObject element) => (double)element.GetValue(LongitudeProperty);

		public static void SetLongitude(DependencyObject element, double value) => element.SetValue(LongitudeProperty, value);

		/// <summary>The latitude of the place a child sits on, in degrees north. NaN (the default) for none.</summary>
		public static double GetLatitude(DependencyObject element) => (double)element.GetValue(LatitudeProperty);

		public static void SetLatitude(DependencyObject element, double value) => element.SetValue(LatitudeProperty, value);

		/// <summary>
		/// Which point of the child sits on its place, as fractions of its size: (0.5, 0.5), the default, centres it;
		/// (0.5, 1) stands it on the place, as a pin's tip.
		/// </summary>
		public static Point GetAnchor(DependencyObject element) => (Point)element.GetValue(AnchorProperty);

		public static void SetAnchor(DependencyObject element, Point value) => element.SetValue(AnchorProperty, value);

		/// <summary>The map view the panel follows, once it is in one's overlay.</summary>
		public MapView? View => _view;

		protected override Size MeasureOverride(Size availableSize)
		{
			var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
			foreach (var child in Children)
				child.Measure(unbounded);
			// The panel covers the overlay (the view's primary pane); its children are placed anywhere on it.
			return new Size(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width,
				double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			foreach (var child in Children)
			{
				var size = child.DesiredSize;
				var place = PlaceOf(child);
				if (_view is { } view && place is { } p
					&& !double.IsNaN(p.Longitude) && !double.IsNaN(p.Latitude)
					&& view.TryLocationToPanePoint(new GeoPoint(p.Longitude, p.Latitude), out var at))
				{
					var x = Math.Round(at.X - p.Anchor.X * size.Width);
					var y = Math.Round(at.Y - p.Anchor.Y * size.Height);
					child.Arrange(new Rect(x, y, size.Width, size.Height));
				}
				else
				{
					child.Arrange(new Rect(Away, Away, size.Width, size.Height));
				}
			}
			return finalSize;
		}

		// A child's place: its own attached values, or, for an ItemsControl's item container, those of its template's root.
		private static (double Longitude, double Latitude, Point Anchor)? PlaceOf(UIElement child)
		{
			DependencyObject element = child;
			if (double.IsNaN(GetLongitude(child)) && child is ContentPresenter presenter && VisualTreeHelper.GetChildrenCount(presenter) > 0)
				element = VisualTreeHelper.GetChild(presenter, 0);
			return (GetLongitude(element), GetLatitude(element), GetAnchor(element));
		}

		// A place changed on a child (or on a template root inside one): arrange again.
		private static void OnPlaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			for (var parent = d; parent != null; parent = VisualTreeHelper.GetParent(parent))
			{
				if (parent is MapItemsPanel panel)
				{
					panel.InvalidateArrange();
					return;
				}
			}
		}

		private MapView? FindView()
		{
			for (var parent = VisualTreeHelper.GetParent(this); parent != null; parent = VisualTreeHelper.GetParent(parent))
			{
				if (parent is MapView view)
					return view;
			}
			return null;
		}

		private void Attach(MapView? view)
		{
			if (ReferenceEquals(view, _view))
				return;
			if (_view != null)
				_view.CameraChanged -= OnCameraChanged;
			_view = view;
			if (_view != null)
				_view.CameraChanged += OnCameraChanged;
			InvalidateArrange();
		}

		private void OnCameraChanged(object? sender, EventArgs e) => InvalidateArrange();
	}
}
