using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DragDock.WinUI
{
	/// <summary>
	/// A scrollbar that takes no room: a lit part of the section's own frame that moves as the section scrolls (see the XAML header).
	/// The app opts a section in by setting <c>SectionEdgeScroller.IsFollowed="True"</c> on the ScrollViewer in its view, one a section.
	/// </summary>
	/// <remarks>
	/// <para>
	/// SETTINGS: DragDock makes these controls, so an app changes their look with a Style in its Application.Resources, which reaches
	/// docked and floating sections alike: TargetType <c>SectionEdgeScroller</c>, with setters for <see cref="ThumbThickness"/>,
	/// <see cref="ThumbHoverThickness"/>, <see cref="ThumbLeastLength"/> and <see cref="ThumbBrush"/>.
	/// </para>
	/// <para>
	/// COST: a scroll moves one transform, which asks for no layout. The thumb is not tied to the scrolling in the compositor, because
	/// the part that takes the pointer has to be where the thumb is drawn, and the pointer is matched against XAML's own places.
	/// </para>
	/// </remarks>
	public sealed partial class SectionEdgeScroller : UserControl
	{
		private ScrollViewer? _viewer;
		private ScrollBarVisibility _viewerBar; // what it had before it was followed
		private long _contentToken;
		private XamlRoot? _root;

		private SectionEdgeThumb _thumb;
		private double _thickness = double.NaN; // the thumb's, now or where it is growing to
		private bool _hovered;

		private bool _held;
		private double _pressAt;
		private NativeMethods.POINT? _pressCursor;
		private double _pressOffset;

		/// <summary>Makes one that follows nothing yet.</summary>
		public SectionEdgeScroller()
		{
			InitializeComponent();
			Loaded += (_, _) =>
			{
				HearScale(XamlRoot);
				ShowThickness();
			};
			Unloaded += (_, _) => HearScale(null);
		}

		// -- WHAT THE APP SETS --

		/// <summary>True on a ScrollViewer: the edge of the section it is in shows where it is, and its own bar is hidden. Outside a
		/// section it does nothing.</summary>
		public static readonly DependencyProperty IsFollowedProperty =
			DependencyProperty.RegisterAttached("IsFollowed", typeof(bool), typeof(SectionEdgeScroller), new PropertyMetadata(false, OnIsFollowedChanged));

		/// <summary>Reads <see cref="IsFollowedProperty"/>.</summary>
		public static bool GetIsFollowed(ScrollViewer viewer) => (bool)viewer.GetValue(IsFollowedProperty);

		/// <summary>Sets <see cref="IsFollowedProperty"/>.</summary>
		public static void SetIsFollowed(ScrollViewer viewer, bool value) => viewer.SetValue(IsFollowedProperty, value);

		/// <summary>How thick the thumb is at rest, px. NaN, the default, = as thick as the frame.</summary>
		public double ThumbThickness
		{
			get => (double)GetValue(ThumbThicknessProperty);
			set => SetValue(ThumbThicknessProperty, value);
		}

		/// <summary>Identifies <see cref="ThumbThickness"/>.</summary>
		public static readonly DependencyProperty ThumbThicknessProperty = Showing(nameof(ThumbThickness), double.NaN);

		/// <summary>How thick the thumb is under the pointer and while it is held, px.</summary>
		public double ThumbHoverThickness
		{
			get => (double)GetValue(ThumbHoverThicknessProperty);
			set => SetValue(ThumbHoverThicknessProperty, value);
		}

		/// <summary>Identifies <see cref="ThumbHoverThickness"/>.</summary>
		public static readonly DependencyProperty ThumbHoverThicknessProperty = Showing(nameof(ThumbHoverThickness), 6d);

		/// <summary>The thumb gets no shorter than this, px, however long the content is.</summary>
		public double ThumbLeastLength
		{
			get => (double)GetValue(ThumbLeastLengthProperty);
			set => SetValue(ThumbLeastLengthProperty, value);
		}

		/// <summary>Identifies <see cref="ThumbLeastLength"/>.</summary>
		public static readonly DependencyProperty ThumbLeastLengthProperty = Showing(nameof(ThumbLeastLength), 32d);

		/// <summary>The thumb's color, except while it is held. Null, the default, = the theme's secondary text color.</summary>
		public Brush? ThumbBrush
		{
			get => (Brush?)GetValue(ThumbBrushProperty);
			set => SetValue(ThumbBrushProperty, value);
		}

		/// <summary>Identifies <see cref="ThumbBrush"/>.</summary>
		public static readonly DependencyProperty ThumbBrushProperty =
			DependencyProperty.Register(nameof(ThumbBrush), typeof(Brush), typeof(SectionEdgeScroller), new PropertyMetadata(null));

		private static DependencyProperty Showing(string name, double value) =>
			DependencyProperty.Register(name, typeof(double), typeof(SectionEdgeScroller), new PropertyMetadata(value, (d, _) =>
			{
				((SectionEdgeScroller)d).ShowThumb();
				((SectionEdgeScroller)d).ShowThickness();
			}));

		// -- WHAT DRAGDOCK SETS -- (public only because XAML cannot set an internal property)

		/// <summary>What the section is painted on, to break the frame with. Null = there is no frame to break.</summary>
		public Brush? SurfaceBrush
		{
			get => (Brush?)GetValue(SurfaceBrushProperty);
			set => SetValue(SurfaceBrushProperty, value);
		}

		/// <summary>Identifies <see cref="SurfaceBrush"/>.</summary>
		public static readonly DependencyProperty SurfaceBrushProperty =
			DependencyProperty.Register(nameof(SurfaceBrush), typeof(Brush), typeof(SectionEdgeScroller), new PropertyMetadata(null));

		/// <summary>False = it shows nothing and the ScrollViewer has its own bar (<see cref="DockHost.UsesEdgeScrollers"/>).</summary>
		public bool IsOn
		{
			get => (bool)GetValue(IsOnProperty);
			set => SetValue(IsOnProperty, value);
		}

		/// <summary>Identifies <see cref="IsOn"/>.</summary>
		public static readonly DependencyProperty IsOnProperty =
			DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(SectionEdgeScroller), new PropertyMetadata(true, (d, _) => ((SectionEdgeScroller)d).ShowOn()));

		// -- FOLLOWING A VIEW --

		private static void OnIsFollowedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
		{
			if (d is not ScrollViewer viewer) return;
			viewer.Loaded -= OnFollowedLoaded;
			if ((bool)e.NewValue)
			{
				viewer.Loaded += OnFollowedLoaded;
				if (viewer.IsLoaded) Nearest(viewer)?.Follow(viewer);
			}
			else if (Nearest(viewer) is { } scroller && ReferenceEquals(scroller._viewer, viewer))
			{
				scroller.Unfollow();
			}
		}

		// A view is built afresh each time its section docks or floats, so each finds its own section's edge as it appears.
		private static void OnFollowedLoaded(object sender, RoutedEventArgs e)
		{
			if (sender is ScrollViewer viewer) Nearest(viewer)?.Follow(viewer);
		}

		// The section's: it stands beside the section's view, in the first panel up the tree that has one.
		private static SectionEdgeScroller? Nearest(DependencyObject view)
		{
			for (var d = VisualTreeHelper.GetParent(view); d is not null; d = VisualTreeHelper.GetParent(d))
			{
				if (d is Panel panel && panel.Children.OfType<SectionEdgeScroller>().FirstOrDefault() is { } scroller) return scroller;
			}
			return null;
		}

		private void Follow(ScrollViewer viewer)
		{
			if (ReferenceEquals(viewer, _viewer)) return;
			Unfollow();
			_viewer = viewer;
			_viewerBar = viewer.VerticalScrollBarVisibility;
			viewer.ViewChanged += OnViewChanged;
			viewer.SizeChanged += OnViewSizeChanged;
			viewer.Unloaded += OnViewUnloaded;
			// The content can grow or shrink with no scroll and no new size of the view.
			_contentToken = viewer.RegisterPropertyChangedCallback(ScrollViewer.ExtentHeightProperty, (_, _) => ShowThumb());
			ShowOn();
		}

		private void Unfollow()
		{
			if (_viewer is not { } viewer) return;
			EndHold();
			_viewer = null;
			viewer.ViewChanged -= OnViewChanged;
			viewer.SizeChanged -= OnViewSizeChanged;
			viewer.Unloaded -= OnViewUnloaded;
			viewer.UnregisterPropertyChangedCallback(ScrollViewer.ExtentHeightProperty, _contentToken);
			viewer.VerticalScrollBarVisibility = _viewerBar;
			ShowThumb();
		}

		private void OnViewUnloaded(object sender, RoutedEventArgs e)
		{
			// Moved within the tree, it can be loaded again by the time this comes.
			if (sender is ScrollViewer { IsLoaded: false } viewer && ReferenceEquals(viewer, _viewer)) Unfollow();
		}

		private void ShowOn()
		{
			// Hidden, not Disabled: the wheel, a finger and the keyboard still scroll it.
			if (_viewer is { } viewer) viewer.VerticalScrollBarVisibility = IsOn ? ScrollBarVisibility.Hidden : _viewerBar;
			ShowThumb();
		}

		// -- THE THUMB'S PLACE --

		private void OnViewChanged(object? sender, ScrollViewerViewChangedEventArgs e) => ShowThumb();

		private void OnViewSizeChanged(object sender, SizeChangedEventArgs e) => ShowThumb();

		private void OnTrackSizeChanged(object sender, SizeChangedEventArgs e) => ShowThumb();

		private void ShowThumb()
		{
			_thumb = IsOn && _viewer is { } viewer
				? SectionEdgeThumb.For(SectionEdgeScrollerTrack.ActualHeight, viewer.ViewportHeight, viewer.ExtentHeight, viewer.VerticalOffset, ThumbLeastLength)
				: default;
			SectionEdgeScrollerThumbReach.Visibility = _thumb.Shows ? Visibility.Visible : Visibility.Collapsed;
			if (!_thumb.Shows)
			{
				// Gone from under the pointer, it is never told that the pointer left.
				_hovered = false;
				ShowState();
				return;
			}
			SectionEdgeScrollerThumbReach.Height = _thumb.Length;
			SectionEdgeScrollerThumbPlace.Y = _thumb.Start;
		}

		// -- ITS LOOK --

		private void ShowState()
		{
			VisualStateManager.GoToState(this, _held ? "SectionEdgeScrollerHeld" : _hovered ? "SectionEdgeScrollerHovered" : "SectionEdgeScrollerAtRest", false);
			ShowThickness();
		}

		private void ShowThickness()
		{
			var frame = DockFrame.ThicknessAt(XamlRoot?.RasterizationScale ?? 1);
			SectionEdgeScrollerThumbBreak.Width = frame;
			var thickness = _held || _hovered ? ThumbHoverThickness : double.IsNaN(ThumbThickness) ? frame : ThumbThickness;
			if (!IsLoaded || thickness == _thickness) return;
			_thickness = thickness;
			SectionEdgeScrollerThumb.RadiusX = SectionEdgeScrollerThumb.RadiusY = thickness / 2;
			SectionEdgeScrollerGrowWidth.To = thickness;
			SectionEdgeScrollerGrow.Begin();
		}

		// The frame is a whole number of the screen's own px, so it changes with the scale.
		private void HearScale(XamlRoot? root)
		{
			if (ReferenceEquals(root, _root)) return;
			if (_root is not null) _root.Changed -= OnRootChanged;
			_root = root;
			if (_root is not null) _root.Changed += OnRootChanged;
		}

		private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => ShowThickness();

		// -- THE POINTER --

		private void OnReachEntered(object sender, PointerRoutedEventArgs e)
		{
			_hovered = true;
			ShowState();
		}

		private void OnReachExited(object sender, PointerRoutedEventArgs e)
		{
			_hovered = false;
			ShowState();
		}

		private void OnReachPressed(object sender, PointerRoutedEventArgs e)
		{
			if (_viewer is null || !e.GetCurrentPoint(null).Properties.IsLeftButtonPressed || !SectionEdgeScrollerThumbReach.CapturePointer(e.Pointer)) return;
			_held = true;
			// In the window's own coordinates: the reach moves with the drag, so it can't be its own ruler.
			_pressAt = e.GetCurrentPoint(null).Position.Y;
			_pressCursor = DockSplitter.Cursor(e);
			_pressOffset = _viewer.VerticalOffset;
			ShowState();
			e.Handled = true;
		}

		private void OnReachMoved(object sender, PointerRoutedEventArgs e)
		{
			if (!_held || _viewer is null) return;
			_viewer.ChangeView(null, _thumb.OffsetAfter(_pressOffset, Moved(e)), null, disableAnimation: true);
			e.Handled = true;
		}

		private void OnReachReleased(object sender, PointerRoutedEventArgs e)
		{
			if (!_held) return;
			EndHold();
			SectionEdgeScrollerThumbReach.ReleasePointerCapture(e.Pointer);
			e.Handled = true;
		}

		private void OnReachCaptureLost(object sender, PointerRoutedEventArgs e) => EndHold();

		private void EndHold()
		{
			if (!_held) return;
			_held = false;
			ShowState();
		}

		// The reach lies over the section's view, beside it in the tree, so the wheel would stop here.
		private void OnReachWheelChanged(object sender, PointerRoutedEventArgs e)
		{
			var wheel = e.GetCurrentPoint(null).Properties;
			if (_viewer is null || wheel.IsHorizontalMouseWheel) return;
			_viewer.ChangeView(null, _viewer.VerticalOffset - wheel.MouseWheelDelta, null);
			e.Handled = true;
		}

		// How far down the pointer has gone since the press. A mouse is read from the real cursor: see DockSplitter.Moved.
		private double Moved(PointerRoutedEventArgs e) =>
			_pressCursor is { } from && DockSplitter.Cursor(e) is { } now
				? (now.Y - from.Y) / (XamlRoot?.RasterizationScale ?? 1)
				: e.GetCurrentPoint(null).Position.Y - _pressAt;

		// -- x:Bind helpers --

		private Brush? BrushOr(Brush? own, object? otherwise) => own ?? otherwise as Brush;
	}
}
