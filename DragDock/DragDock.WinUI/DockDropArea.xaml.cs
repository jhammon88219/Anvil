using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// The area of a window where a floating item can be dragged back in (see the XAML header). While the item's window is
	/// dragged over it, <see cref="DockFloatingWindows"/> shows the item's dock guide in the middle of the landing spot, and
	/// this area shows the spot itself while the pointer is on the guide.
	/// </summary>
	/// <remarks>
	/// THE LANDING SPOT is the app's <see cref="LandingTarget"/> (for the warning cards, the row holding their heading and
	/// slot), measured whenever it has a size and remembered while it is collapsed, which is exactly while the item floats.
	/// A target that stays in the layout with no height while its item is away (it collapses only what is inside it) keeps
	/// showing where it is, so the spot follows whatever moved above it since.
	/// Before it has ever been measured (the item was already floating at launch) the spot is the top of this area.
	/// </remarks>
	public sealed partial class DockDropArea : UserControl
	{
		// Every drop area that is in a live tree, for DockFloatingWindows to look through during a drag.
		private static readonly List<DockDropArea> s_loaded = new();

		// No measure yet: the top of the area this tall, logical px.
		private const double FallbackLandingHeight = 200;

		private Rect? _landing; // the target's last spot, in this area's coordinates

		/// <summary>Makes an empty drop area.</summary>
		public DockDropArea()
		{
			InitializeComponent();
			Loaded += (_, _) => { if (!s_loaded.Contains(this)) s_loaded.Add(this); Measure(); };
			Unloaded += (_, _) => s_loaded.Remove(this);
			SizeChanged += (_, _) => Measure();
		}

		/// <summary>The item that docks here.</summary>
		public DockItem? Item
		{
			get => (DockItem?)GetValue(ItemProperty);
			set => SetValue(ItemProperty, value);
		}

		/// <summary>Identifies <see cref="Item"/>.</summary>
		public static readonly DependencyProperty ItemProperty =
			DependencyProperty.Register(nameof(Item), typeof(DockItem), typeof(DockDropArea), new PropertyMetadata(null));

		/// <summary>The element that holds the item while it is docked (its slot, with any heading row around it).</summary>
		public FrameworkElement? LandingTarget
		{
			get => (FrameworkElement?)GetValue(LandingTargetProperty);
			set => SetValue(LandingTargetProperty, value);
		}

		/// <summary>Identifies <see cref="LandingTarget"/>.</summary>
		public static readonly DependencyProperty LandingTargetProperty =
			DependencyProperty.Register(nameof(LandingTarget), typeof(FrameworkElement), typeof(DockDropArea),
				new PropertyMetadata(null, (d, e) =>
				{
					var area = (DockDropArea)d;
					if (e.OldValue is FrameworkElement oldTarget) oldTarget.SizeChanged -= area.OnTargetSizeChanged;
					if (e.NewValue is FrameworkElement newTarget) newTarget.SizeChanged += area.OnTargetSizeChanged;
					area.Measure();
				}));

		private void OnTargetSizeChanged(object sender, SizeChangedEventArgs e) => Measure();

		// Kept only while the target has a size: once it collapses (the item floats) the last spot stands.
		private void Measure()
		{
			if (LandingTarget is not { ActualWidth: > 0, ActualHeight: > 0 } target || XamlRoot is null || !IsLoaded) return;
			try
			{
				_landing = target.TransformToVisual(this).TransformBounds(new Rect(0, 0, target.ActualWidth, target.ActualHeight));
			}
			catch (ArgumentException)
			{
				// Not in the same tree (yet): keep what we had.
			}
		}

		/// <summary>The landing spot in this area's coordinates (logical px).</summary>
		internal Rect Landing
		{
			get
			{
				var height = _landing?.Height ?? Math.Min(ActualHeight, FallbackLandingHeight);
				if (LandingTarget is { Visibility: Visibility.Visible, IsLoaded: true, ActualWidth: > 0, ActualHeight: 0 } target)
				{
					var spot = target.TransformToVisual(this).TransformPoint(default);
					return new Rect(spot.X, spot.Y, target.ActualWidth, Math.Min(height, Math.Max(0, ActualHeight - spot.Y)));
				}
				return _landing ?? new Rect(0, 0, ActualWidth, height);
			}
		}

		/// <summary>True while the area is on screen and can take a drop.</summary>
		internal bool IsLive => IsLoaded && XamlRoot is not null && ActualWidth > 0 && ActualHeight > 0 && IsShown();

		// Collapsing a parent (the app hides the whole pane) leaves this area loaded, sized and Visible itself, so every
		// parent has to be asked too.
		private bool IsShown()
		{
			for (DependencyObject? d = this; d is not null; d = VisualTreeHelper.GetParent(d))
			{
				if (d is UIElement { Visibility: Visibility.Collapsed }) return false;
			}
			return true;
		}

		/// <summary>This area's rectangle in its window's client area (logical px).</summary>
		internal Rect BoundsInWindow => TransformToVisual(null).TransformBounds(new Rect(0, 0, ActualWidth, ActualHeight));

		/// <summary>The landing spot in its window's client area (logical px).</summary>
		internal Rect LandingInWindow => TransformToVisual(null).TransformBounds(Landing);

		/// <summary>Shows or hides the landing preview.</summary>
		internal void ShowPreview(bool show)
		{
			if (show)
			{
				var spot = Landing;
				Canvas.SetLeft(DockDropAreaPreview, spot.X);
				Canvas.SetTop(DockDropAreaPreview, spot.Y);
				DockDropAreaPreview.Width = spot.Width;
				DockDropAreaPreview.Height = spot.Height;
			}
			VisualStateManager.GoToState(this, show ? "DockDropAreaPreviewShown" : "DockDropAreaPreviewHidden", false);
		}

		/// <summary>The live drop area for an item, or null.</summary>
		internal static DockDropArea? For(DockItem item)
		{
			foreach (var area in s_loaded)
			{
				if (ReferenceEquals(area.Item, item) && area.IsLive) return area;
			}
			return null;
		}
	}
}
