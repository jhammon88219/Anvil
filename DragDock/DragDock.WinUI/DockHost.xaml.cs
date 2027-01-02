using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// The docked side of a <see cref="DockLayout"/> on screen (see the XAML header). The app sets <see cref="Layout"/>, the
	/// smallest sizes and, for colors of its own, its two brushes, hands it to <see cref="DockFloatingWindows.Attach"/>, and reads
	/// <see cref="BackgroundBounds"/> to keep its own controls clear of the sections.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE TREE DECIDES. This works nothing out itself: it asks <see cref="DockTree.Arrange"/> again whenever its size, the tree,
	/// or which items show has changed, and moves what is on screen.
	/// </para>
	/// <para>
	/// A VIEW IS BUILT THE FIRST TIME ITS ITEM SHOWS and kept while it is docked, also while the item is unavailable, behind
	/// another tab, or moved elsewhere. Floating or hiding it drops the docked view (<see cref="DockSlot"/>).
	/// </para>
	/// <para>
	/// IN A FLOATING WINDOW (<see cref="IsInWindow"/>) DragDock makes one itself, over that window's own tree. It is told when to look again
	/// (<see cref="ShowTree"/>) and keeps a view only while its item is in the window. One section alone fills the window: the title bar
	/// is its title.
	/// </para>
	/// <para>
	/// THE SECTION IN USE (<see cref="DockLayout.InUse"/>) is the last one pressed anywhere, or reached with the keyboard. A press on
	/// the app's background leaves none in use. A press elsewhere (a menu, a line) changes nothing. Presses are heard on the window's
	/// whole content, also those a control has already handled, and none is taken from it.
	/// </para>
	/// </remarks>
	public sealed partial class DockHost : UserControl
	{
		// A section's frame, logical px (DockHostCell.xaml): the title row with the room around it, which is all of a shut one; and the
		// tabs, which hang under the frame's foot. The gap between two frames is DockSplitter's, and at the window's edge EdgeGap.
		private const double TitleRowHeight = DockViewSize.TitleRoom;
		internal const double TabsHeight = 26;
		private const double EdgeGap = 4;

		/// <summary>The tabs on top of the center, in the title row's place. The frame's top runs along their last px.</summary>
		internal const double TopTabsHeight = 30;

		// What the grip of a strip or a column takes, from the frame's outside to the view.
		private const double GripRoom = DockViewSize.GripRoom;

		// Round the tabs of a section that is all of a floating window: clear of the window's round corners.
		private const double AloneTabsSide = 8;
		private const double AloneTabsFoot = 4;

		/// <summary>What such a section's tabs take.</summary>
		internal const double AloneTabsHeight = TabsHeight + AloneTabsFoot;

		// How far in from the window's edge a guide's middle sits, and the pitch of the five.
		private const double EdgeGuideInset = 42;
		internal const double GuidePitch = DockGuide.Size + 4;

		/// <summary>How far the five guides reach from their middle, with a little room round them.</summary>
		internal const double GuidesReach = 1.5 * GuidePitch;

		private readonly Dictionary<string, Rect> _lastBounds = new(StringComparer.Ordinal);
		private Rect? _backgroundRect;
		private DockLineDrag? _lineDrag;
		private DockCornerDrag? _cornerDrag;

		private readonly PointerEventHandler _onPressed;
		private UIElement? _pressedOn;

		/// <summary>Makes an empty host.</summary>
		public DockHost()
		{
			Words = new DockWords(); // one each: a property's default value would be shared by every host
			InitializeComponent();
			SizeChanged += (_, _) => Refresh();
			_onPressed = (_, e) => OnPressed(e.OriginalSource as DependencyObject, e.GetCurrentPoint(this).Position);
			Loaded += (_, _) => HearPresses(XamlRoot?.Content);
			Unloaded += (_, _) => HearPresses(null);
			GotFocus += OnGotFocus;
		}

		internal ObservableCollection<DockCellPlace> Cells { get; } = new();

		internal ObservableCollection<DockRoomPlace> Rooms { get; } = new();

		internal ObservableCollection<DockContentPlace> Contents { get; } = new();

		internal ObservableCollection<DockLinePlace> Lines { get; } = new();

		/// <summary>Everything was given its place again: the background's room may have changed.</summary>
		public event EventHandler? Arranged;

		/// <summary>An item's docked view was built and is on screen for the first time.</summary>
		public event EventHandler<DockItem>? ContentShown;

		/// <summary>The room no section covers, in this control's own coordinates. All of it when no section is docked, none when the
		/// tree has no background. While the background is a section (<see cref="DockLayout.BackgroundItem"/>): the room of its view, also
		/// while that is behind another tab. The app's own element is kept there (<see cref="BackgroundElement"/>), as what is around it is
		/// painted over.</summary>
		public Rect BackgroundBounds { get; private set; }

		/// <summary>The app's background is a section now, docked somewhere in this host.</summary>
		public bool IsBackgroundASection { get; private set; }

		// The room of the background's own section, while it has one.
		private Rect? _backgroundView;

		// That section's frame.
		private Rect? _backgroundFrame;

		// -- IN A FLOATING WINDOW --

		private DockTree? _windowTree;

		/// <summary>It shows a floating window's items, not the docked ones.</summary>
		internal bool IsInWindow => _windowTree is not null;

		// The only section of a floating window.
		private bool IsAlone => _windowTree?.Shown.Count <= 1;

		private DockTree? Tree => _windowTree ?? Layout?.Tree;

		/// <summary>Shows a floating window's tree as it is now. Called again after every change of it.</summary>
		internal void ShowTree(DockLayout layout, DockTree tree)
		{
			_windowTree = tree;
			if (!ReferenceEquals(Layout, layout)) Layout = layout; // refreshes
			else Refresh();
		}

		/// <summary>Its window has closed: empties it and lets go of what can live on, the layout, a floating window's tree, and the words, which
		/// know every host that shows them.</summary>
		internal void LetGo()
		{
			Layout = null;
			FollowPlace(false);
			_windowTree = null;
			Words = new DockWords();
		}

		// -- WHAT THE APP SETS --

		/// <summary>The items and where they are. Items can be added and removed later too.</summary>
		/// <remarks>Each item needs a DataTemplate named <c>DockItem&lt;id&gt;</c> in the application's resources (App.xaml, or a file merged
		/// there), not in the window's or a page's. Items can share one: see <see cref="DockTemplates"/>. A section without one says so in its place.</remarks>
		public DockLayout? Layout
		{
			get => (DockLayout?)GetValue(LayoutProperty);
			set => SetValue(LayoutProperty, value);
		}

		/// <summary>Identifies <see cref="Layout"/>.</summary>
		public static readonly DependencyProperty LayoutProperty =
			DependencyProperty.Register(nameof(Layout), typeof(DockLayout), typeof(DockHost), new PropertyMetadata(null, (d, e) => ((DockHost)d).OnLayoutChanged(e)));

		/// <summary>The narrowest a section may be.</summary>
		public double LeastWidth
		{
			get => (double)GetValue(LeastWidthProperty);
			set => SetValue(LeastWidthProperty, value);
		}

		/// <summary>Identifies <see cref="LeastWidth"/>.</summary>
		public static readonly DependencyProperty LeastWidthProperty = Refreshing(nameof(LeastWidth), typeof(double), 200d);

		/// <summary>The lowest an open section gets by itself, with its title row. The user can drag it lower.</summary>
		public double LeastHeight
		{
			get => (double)GetValue(LeastHeightProperty);
			set => SetValue(LeastHeightProperty, value);
		}

		/// <summary>Identifies <see cref="LeastHeight"/>.</summary>
		public static readonly DependencyProperty LeastHeightProperty = Refreshing(nameof(LeastHeight), typeof(double), 96d);

		/// <summary>The smallest the background's room may be, each way.</summary>
		public double BackgroundLeast
		{
			get => (double)GetValue(BackgroundLeastProperty);
			set => SetValue(BackgroundLeastProperty, value);
		}

		/// <summary>Identifies <see cref="BackgroundLeast"/>.</summary>
		public static readonly DependencyProperty BackgroundLeastProperty = Refreshing(nameof(BackgroundLeast), typeof(double), 100d);

		/// <summary>False = every docked section steps aside for now, and the background has it all. Floating windows stay. Nothing
		/// about the layout changes.</summary>
		public bool AreSectionsShown
		{
			get => (bool)GetValue(AreSectionsShownProperty);
			set => SetValue(AreSectionsShownProperty, value);
		}

		/// <summary>Identifies <see cref="AreSectionsShown"/>.</summary>
		public static readonly DependencyProperty AreSectionsShownProperty = Refreshing(nameof(AreSectionsShown), typeof(bool), true);

		/// <summary>The app's own element behind the sections (a document, a map). It gets the keyboard when the user leaves the sections with
		/// Esc. Null = Esc only leaves them. While the background is a section (<see cref="DockLayout.AddBackground"/>) it is kept in that
		/// section's room, by its Margin; its own Margin is back when it is the background again.</summary>
		/// <remarks>Leave its alignments at Stretch, in a Grid cell the host is over. What lies on it and has to go along says so with
		/// <see cref="BackgroundOfProperty"/>.</remarks>
		public UIElement? BackgroundElement
		{
			get => (UIElement?)GetValue(BackgroundElementProperty);
			set => SetValue(BackgroundElementProperty, value);
		}

		/// <summary>Identifies <see cref="BackgroundElement"/>.</summary>
		public static readonly DependencyProperty BackgroundElementProperty =
			DependencyProperty.Register(nameof(BackgroundElement), typeof(UIElement), typeof(DockHost), new PropertyMetadata(null, (d, e) =>
				((DockHost)d).OnBackgroundPartChanged(e.OldValue as FrameworkElement, e.NewValue as FrameworkElement)));

		/// <summary>For something of the app's that lies on its background (a loading screen, labels): it is kept where the
		/// <see cref="BackgroundElement"/> of this host is, in the same way.</summary>
		public static readonly DependencyProperty BackgroundOfProperty =
			DependencyProperty.RegisterAttached("BackgroundOf", typeof(DockHost), typeof(DockHost), new PropertyMetadata(null, (d, e) =>
			{
				if (d is not FrameworkElement part) return;
				(e.OldValue as DockHost)?.OnBackgroundPartChanged(part, null);
				(e.NewValue as DockHost)?.OnBackgroundPartChanged(null, part);
			}));

		/// <summary>Gets <see cref="BackgroundOfProperty"/>.</summary>
		public static DockHost? GetBackgroundOf(FrameworkElement element) => (DockHost?)element.GetValue(BackgroundOfProperty);

		/// <summary>Sets <see cref="BackgroundOfProperty"/>.</summary>
		public static void SetBackgroundOf(FrameworkElement element, DockHost? value) => element.SetValue(BackgroundOfProperty, value);

		/// <summary>What the app calls its background, for its row in the list of Ctrl+Tab ("Map", say). Empty = it has none.</summary>
		public string BackgroundTitle
		{
			get => (string)GetValue(BackgroundTitleProperty);
			set => SetValue(BackgroundTitleProperty, value);
		}

		/// <summary>Identifies <see cref="BackgroundTitle"/>.</summary>
		public static readonly DependencyProperty BackgroundTitleProperty =
			DependencyProperty.Register(nameof(BackgroundTitle), typeof(string), typeof(DockHost), new PropertyMetadata(""));

		/// <summary>With Ctrl+Alt, the key that makes the background a section and back (<see cref="DockLayout.BackgroundItem"/>), in the main window
		/// and the floating ones. None = there is no key.</summary>
		public Windows.System.VirtualKey BackgroundKey { get; set; }

		internal string BackgroundKeyText => BackgroundKey == Windows.System.VirtualKey.None ? "" : DockWords.Fill(Words.BackgroundKeys, BackgroundKey.ToString());

		/// <summary>The words DragDock itself shows, here and in the floating windows, menus and list: English until the app sets its own. Null
		/// = English again.</summary>
		public DockWords Words
		{
			get => (DockWords)GetValue(WordsProperty);
			set => SetValue(WordsProperty, value ?? new DockWords());
		}

		/// <summary>Identifies <see cref="Words"/>.</summary>
		public static readonly DependencyProperty WordsProperty =
			DependencyProperty.Register(nameof(Words), typeof(DockWords), typeof(DockHost), new PropertyMetadata(null));

		/// <summary>What the sections are painted on, docked and floating. Until the app sets it: WinUI's own window color, which follows
		/// the theme. The default comes from the host's Style, so an app that gives the host a Style of its own sets this there too.</summary>
		public Brush? SurfaceBrush
		{
			get => (Brush?)GetValue(SurfaceBrushProperty);
			set => SetValue(SurfaceBrushProperty, value);
		}

		/// <summary>Identifies <see cref="SurfaceBrush"/>.</summary>
		public static readonly DependencyProperty SurfaceBrushProperty =
			DependencyProperty.Register(nameof(SurfaceBrush), typeof(Brush), typeof(DockHost), new PropertyMetadata(null));

		/// <summary>The room around a section's view in a floating window: there is no title row or frame of its own there to keep it off the
		/// window's edges. Not for an item with a floating template (<see cref="DockTemplates.FloatingPrefix"/>), which sets its own. None
		/// until the app sets it.</summary>
		public Thickness FloatingPadding
		{
			get => (Thickness)GetValue(FloatingPaddingProperty);
			set => SetValue(FloatingPaddingProperty, value);
		}

		/// <summary>Identifies <see cref="FloatingPadding"/>.</summary>
		public static readonly DependencyProperty FloatingPaddingProperty =
			DependencyProperty.Register(nameof(FloatingPadding), typeof(Thickness), typeof(DockHost), new PropertyMetadata(default(Thickness)));

		/// <summary>The frame around each section that is not in use. The one in use has the live accent. Until the app sets it: the line
		/// WinUI has around its own dialogs, which follows the theme (<see cref="SurfaceBrush"/> has the note on Styles).</summary>
		public Brush? FrameBrush
		{
			get => (Brush?)GetValue(FrameBrushProperty);
			set => SetValue(FrameBrushProperty, value);
		}

		/// <summary>Identifies <see cref="FrameBrush"/>.</summary>
		public static readonly DependencyProperty FrameBrushProperty =
			DependencyProperty.Register(nameof(FrameBrush), typeof(Brush), typeof(DockHost), new PropertyMetadata(null));

		/// <summary>False = no section's edge shows its scrolling, docked or floating, and the views that asked for it
		/// (<see cref="SectionEdgeScroller.IsFollowedProperty"/>) have their own scrollbars.</summary>
		public bool UsesEdgeScrollers
		{
			get => (bool)GetValue(UsesEdgeScrollersProperty);
			set => SetValue(UsesEdgeScrollersProperty, value);
		}

		/// <summary>Identifies <see cref="UsesEdgeScrollers"/>.</summary>
		public static readonly DependencyProperty UsesEdgeScrollersProperty =
			DependencyProperty.Register(nameof(UsesEdgeScrollers), typeof(bool), typeof(DockHost), new PropertyMetadata(true));

		private static DependencyProperty Refreshing(string name, Type type, object value) =>
			DependencyProperty.Register(name, type, typeof(DockHost), new PropertyMetadata(value, (d, _) => ((DockHost)d).Refresh()));

		private void OnLayoutChanged(DependencyPropertyChangedEventArgs e)
		{
			if (e.OldValue is DockLayout old)
			{
				old.Tree.Changed -= OnChanged;
				old.InUseChanged -= OnInUseChanged;
				old.Arranged -= OnChanged;
				old.ItemAdded -= OnItemAdded;
				old.ItemRemoved -= OnItemRemoved;
				foreach (var item in old.Items) Unfollow(item);
				LetGoFrom(0);
				Cells.Clear();
				Rooms.Clear();
				foreach (var content in Contents.ToList()) Drop(content);
				Lines.Clear();
			}
			if (e.NewValue is DockLayout shown) shown.InUseChanged += OnInUseChanged;
			if (e.NewValue is DockLayout layout && !IsInWindow)
			{
				layout.Tree.Changed += OnChanged;
				layout.Arranged += OnChanged;
				layout.ItemAdded += OnItemAdded;
				layout.ItemRemoved += OnItemRemoved;
				foreach (var item in layout.Items) Follow(item);
			}
			Refresh();
		}

		private void Follow(DockItem item)
		{
			item.StateChanged += OnChanged;
			item.AvailabilityChanged += OnChanged;
			item.PropertyChanged += OnItemPropertyChanged;
		}

		private void Unfollow(DockItem item)
		{
			item.StateChanged -= OnChanged;
			item.AvailabilityChanged -= OnChanged;
			item.PropertyChanged -= OnItemPropertyChanged;
		}

		// Its texts follow by themselves. The room its tab needs, and which tabs have the same title, are worked out here.
		private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName is nameof(DockItem.Title) or nameof(DockItem.Group)) Refresh();
		}

		private void OnItemRemoved(object? sender, DockItem item)
		{
			Unfollow(item);
			if (Contents.FirstOrDefault(c => ReferenceEquals(c.Item, item)) is { } content) Drop(content);
			_lastBounds.Remove(item.Id);
			Refresh();
		}

		// Placed a moment later, not now: the app sets the item's own properties, and often its place, once it has it from Add.
		private void OnItemAdded(object? sender, DockItem item)
		{
			Follow(item);
			DispatcherQueue.TryEnqueue(Refresh);
		}

		private void OnChanged(object? sender, EventArgs e) => Refresh();

		// -- PLACING --

		private DockMetrics Metrics => new(LeastWidth, LeastHeight, TitleRowHeight, DockSplitter.Thickness, BackgroundLeast, BackgroundLeast) { TabsHeight = TabsHeight };

		// One alone goes right to the window's edges.
		private double Gap => IsAlone ? 0 : EdgeGap;

		// The room the tree shares out: all but Gap on every side.
		private double TreeWidth => Math.Max(0, ActualWidth - 2 * Gap);

		private double TreeHeight => Math.Max(0, ActualHeight - 2 * Gap);

		// A place of the tree's in this control, on whole px so that every gap is as wide as the next.
		private Rect ToHost(DockRect r)
		{
			double left = Math.Round(r.X), right = Math.Round(r.X + r.Width);
			double top = Math.Round(r.Y), bottom = Math.Round(r.Y + r.Height);
			return new Rect(left + Gap, top + Gap, Math.Max(0, right - left), Math.Max(0, bottom - top));
		}

		// The same, out to the window's edge wherever it is the last thing before it: no strip of the background shows there.
		private Rect ToHostEdge(DockRect r)
		{
			var at = ToHost(r);
			double left = r.X <= 0 ? 0 : at.X, right = r.X + r.Width >= TreeWidth - 0.01 ? ActualWidth : at.Right;
			double top = r.Y <= 0 ? 0 : at.Y, bottom = r.Y + r.Height >= TreeHeight - 0.01 ? ActualHeight : at.Bottom;
			return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
		}

		private void Refresh()
		{
			// Several items on the move: once, when they are all there (DockLayout.Arranged).
			if (Layout is not { IsArranging: false } layout || ActualWidth <= 0 || ActualHeight <= 0) return;

			var all = new Rect(0, 0, ActualWidth, ActualHeight);
			var arranged = AreSectionsShown ? Tree!.Arrange(TreeWidth, TreeHeight, Metrics) : new DockArrangement([], [], null);
			_backgroundRect = (arranged.Background ?? arranged.EmptyCenter) is { } b ? ToHostEdge(b) : arranged.Cells.Count == 0 ? all : null;
			_backgroundView = _backgroundFrame = null;

			LetGoFrom(arranged.Cells.Count);
			SetCount(Cells, arranged.Cells.Count, () => new DockCellPlace(this));
			var shown = new HashSet<string>(StringComparer.Ordinal);
			for (int i = 0; i < Cells.Count; i++) PlaceCell(layout, arranged.Cells[i], Cells[i], shown);
			foreach (var content in Contents) content.IsShown = shown.Contains(content.Item.Id);
			if (IsInWindow) DropGone(arranged);

			SetCount(Rooms, arranged.OpenRooms.Count, () => new DockRoomPlace(this));
			for (int i = 0; i < Rooms.Count; i++) PlaceRoom(arranged.OpenRooms[i], Rooms[i]);
			PlaceCorners();

			SetCount(Lines, arranged.Lines.Count, () => new DockLinePlace(this));
			for (int i = 0; i < Lines.Count; i++) PlaceLine(arranged.Lines[i], Lines[i]);
			IsBackgroundASection = _backgroundView is not null;
			BackgroundBounds = _backgroundView ?? _backgroundRect ?? default;
			ShowEmptyCenter(arranged.EmptyCenter);
			ShowInUse();
			FollowPlace(IsBackgroundASection);
			PlaceBackground(); // before Arranged: the app places what is on it then

			foreach (var list in new[] { DockHostRooms, DockHostCells, DockHostContents, DockHostLines }) list.ItemsPanelRoot?.InvalidateMeasure();
			Arranged?.Invoke(this, EventArgs.Empty);
			if (!IsInWindow && layout.Items.Any(IsLost)) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TellLost);
		}

		// -- THE APP'S OWN BACKGROUND: see BackgroundElement --

		// Each with the Margin the app gave it, which it has while it is the background.
		private readonly Dictionary<FrameworkElement, Thickness> _backgroundParts = new();
		private bool _isFollowingPlace;

		private void OnBackgroundPartChanged(FrameworkElement? old, FrameworkElement? now)
		{
			if (old is not null && _backgroundParts.Remove(old, out var own)) old.Margin = own;
			if (now is not null) _backgroundParts.TryAdd(now, now.Margin);
			PlaceBackground();
		}

		// This control can move without a change of size, and a part can show for the first time, while no section changes.
		private void FollowPlace(bool on)
		{
			if (on == _isFollowingPlace) return;
			_isFollowingPlace = on;
			if (on) LayoutUpdated += OnLayoutUpdated;
			else LayoutUpdated -= OnLayoutUpdated;
		}

		private void OnLayoutUpdated(object? sender, object e) => PlaceBackground();

		private void PlaceBackground()
		{
			foreach (var (part, own) in _backgroundParts)
			{
				if ((IsBackgroundASection ? MarginInSection(part) : own) is { } margin && part.Margin != margin) part.Margin = margin;
			}
		}

		// What keeps it in the section's room, or null while it is not on screen. Counted from the room its panel gives it, which its Margin
		// does not change.
		private Thickness? MarginInSection(FrameworkElement part)
		{
			if (XamlRoot is null || !ReferenceEquals(part.XamlRoot, XamlRoot) || VisualTreeHelper.GetParent(part) is not UIElement parent) return null;
			var given = LayoutInformation.GetLayoutSlot(part);
			if (given.Width <= 0 || given.Height <= 0) return null;
			var corner = TransformToVisual(parent).TransformPoint(new Point(BackgroundBounds.X, BackgroundBounds.Y));
			double left = corner.X - given.X, top = corner.Y - given.Y;
			return new Thickness(left, top, Math.Max(0, given.Width - left - BackgroundBounds.Width), Math.Max(0, given.Height - top - BackgroundBounds.Height));
		}

		// It should show, and has nowhere to.
		private bool IsLost(DockItem item) => item is { IsDocked: true, IsAvailable: true } && Layout?.HasPlace(item) == false;

		// A moment later: an app that has just added an item is about to dock it.
		private void TellLost()
		{
			foreach (var item in Layout?.Items.Where(IsLost) ?? []) DockProblems.Tell(DockProblems.NoPlace(item));
		}

		private void ShowEmptyCenter(DockRect? center)
		{
			DockHostEmptyCenter.Visibility = center is null ? Visibility.Collapsed : Visibility.Visible;
			if (center is not { } rect) return;
			Rect at = ToHostEdge(rect), frame = ToHost(rect);
			DockHostEmptyCenter.Margin = new Thickness(at.X, at.Y, 0, 0);
			DockHostEmptyCenter.Width = at.Width;
			DockHostEmptyCenter.Height = at.Height;
			DockHostEmptyCenterOutline.Margin = new Thickness(frame.X - at.X, frame.Y - at.Y, at.Right - frame.Right, at.Bottom - frame.Bottom);
		}

		private void PlaceRoom(DockOpenRoom room, DockRoomPlace place)
		{
			Rect at = place.Rect = ToHostEdge(room.Rect), frame = ToHost(room.Rect);
			place.Index = room.Index;
			place.FrameMargin = new Thickness(frame.X - at.X, frame.Y - at.Y, at.Right - frame.Right, at.Bottom - frame.Bottom);
		}

		private void PlaceCorners()
		{
			foreach (var corner in new[] { DockHostCornerTopLeft, DockHostCornerTopRight, DockHostCornerBottomLeft, DockHostCornerBottomRight })
			{
				corner.Visibility = _backgroundFrame is null ? Visibility.Collapsed : Visibility.Visible;
				if (_backgroundFrame is not { } frame) continue;
				const double reach = DockCornerGrip.Reach, inward = DockCornerGrip.Side - reach;
				corner.Margin = new Thickness(corner.IsRight ? frame.Right - inward : frame.X - reach, corner.IsBottom ? frame.Bottom - inward : frame.Y - reach, 0, 0);
			}
		}

		private void OnBringBackClick(object sender, RoutedEventArgs e)
		{
			if (Layout is { BackgroundItem: { } item } layout) layout.PutInCenter(item);
		}

		// A view goes with its item: the same item may show in another window next.
		private void DropGone(DockArrangement arranged)
		{
			var here = arranged.Cells.SelectMany(c => c.ItemIds).ToHashSet(StringComparer.Ordinal);
			// The second: removed from the layout, and another was added with its id.
			foreach (var gone in Contents.Where(c => !here.Contains(c.Item.Id) || !ReferenceEquals(Layout!.Find(c.Item.Id), c.Item)).ToList()) Drop(gone);
		}

		// Frames that go: XAML can keep one for good, and then it must not keep an item too.
		private void LetGoFrom(int count)
		{
			foreach (var cell in Cells.Skip(count))
			{
				cell.Item = null;
				cell.Tabs.LetGo();
			}
		}

		private void Drop(DockContentPlace content)
		{
			content.LetGo();
			Contents.Remove(content);
		}

		private void PlaceCell(DockLayout layout, DockCell cell, DockCellPlace place, HashSet<string> shown)
		{
			var frame = ToHost(cell.Rect);
			var item = layout.Find(cell.ActiveId)!;
			var rect = place.Rect = ToHostEdge(cell.Rect);
			// All of a floating window: the window's title bar is its title, whatever its size.
			var shape = place.Shape = IsAlone ? DockShape.Section : cell.Shape;
			// In the center the tabs take the title row's place.
			var isOnTop = place.HasTopTabs = place.Tabs.IsOnTop = cell.IsCenter && cell.ItemIds.Count > 1;
			place.HasTitle = !IsAlone && shape == DockShape.Section && !isOnTop;
			place.HasSwitchRoom = frame.Width >= DockStyleSwitch.LeastSectionWidth;
			// With tabs, a tab does what the grip does.
			place.HasGrip = shape != DockShape.Section && cell.ItemIds.Count == 1;
			var titleHeight = place.HasTitle ? TitleRowHeight : 0;
			// A section dragged too low for both keeps its title row.
			var hasTabs = isOnTop || (cell.ItemIds.Count > 1 && !cell.IsShut && frame.Height >= titleHeight + AloneTabsHeight);
			if (IsAlone && hasTabs) frame.Height -= AloneTabsFoot;
			place.TabsMargin = IsAlone ? new Thickness(AloneTabsSide, 0, AloneTabsSide, 0) : default;
			place.FrameMargin = new Thickness(frame.X - rect.X, frame.Y - rect.Y, rect.Right - frame.Right, rect.Bottom - frame.Bottom);
			place.Item = item;
			place.Tabs.Show(hasTabs ? cell.ItemIds.Select(id => layout.Find(id)!).ToList() : [], item);

			ShowFrame(place);

			// Inside the frame's own line, which the view would cover.
			var line = IsAlone ? 0 : DockViewSize.LineRoom;
			var left = frame.X + (place.HasGrip && shape == DockShape.Strip ? GripRoom : line);
			var top = frame.Y + (place.HasGrip && shape == DockShape.Column ? GripRoom : isOnTop ? TopTabsHeight : place.HasTitle ? titleHeight : line);
			var middle = new Rect(left, top, Math.Max(0, frame.Right - line - left), Math.Max(0, frame.Bottom - (hasTabs && !isOnTop ? TabsHeight : 0) - line - top));
			if (cell.ItemIds.Any(id => layout.Find(id) is { IsBackground: true })) (_backgroundView, _backgroundFrame) = (middle, frame);
			ShowOpenSurface(place, item.IsBackground ? new Rect(middle.X - rect.X, middle.Y - rect.Y, middle.Width, middle.Height) : null);
			// Where a floating window would open beside it, and how big (DockFloatingWindows). A strip or a column says nothing about that.
			_lastBounds[item.Id] = cell.IsShut ? frame
				: shape != DockShape.Section && item.Compact is { } compact ? new Rect(middle.X, middle.Y, compact.ViewWidth, compact.ViewHeight)
				: middle;
			if (cell.IsShut || item.IsBackground) return; // that one's view is the app's own, behind this

			var content = Contents.FirstOrDefault(c => ReferenceEquals(c.Item, item));
			if (content is null) Contents.Add(content = new DockContentPlace(this, item));
			content.Rect = middle;
			content.IsAlone = IsAlone;
			content.Shape = shape;
			shown.Add(item.Id);
		}

		// The section of the app's background: its surface has a hole for the view (in the cell's own coordinates). Null = any other.
		private static void ShowOpenSurface(DockCellPlace place, Rect? view)
		{
			if (view is not { } hole)
			{
				place.OpenSurfaceOf = null;
				place.OpenSurface = null;
				return;
			}
			// Under a title row its top corners are square. Under tabs on top they are the frame's, which has none over a first tab in front.
			var of = (new Size(place.Rect.Width, place.Rect.Height), hole, place.HasTopTabs, place.HasTopTabs && place.Tabs.Tabs.FirstOrDefault() is { IsActive: false });
			if (place.OpenSurfaceOf == of) return;
			place.OpenSurfaceOf = of;
			place.OpenSurface = DockFrame.Hole(of.Item1, of.Item2, of.Item3, of.Item4);
		}

		private void PlaceLine(DockLine line, DockLinePlace place)
		{
			var rect = ToHostEdge(line.Rect);
			const double reach = DockSplitter.Reach;
			place.Rect = line.IsUpright
				? new Rect(rect.X - reach, rect.Y, rect.Width + 2 * reach, rect.Height)
				: new Rect(rect.X, rect.Y - reach, rect.Width, rect.Height + 2 * reach);
			place.Line = line;
			place.IsUpright = line.IsUpright;
		}

		// Entries are reused in order, so a line being dragged keeps its element, and the pointer with it.
		private static void SetCount<T>(ObservableCollection<T> list, int count, Func<T> make)
		{
			while (list.Count > count) list.RemoveAt(list.Count - 1);
			while (list.Count < count) list.Add(make());
		}

		private void OnContentLoaded(object sender, RoutedEventArgs e)
		{
			if (sender is DockSlot { Item: { } item }) ContentShown?.Invoke(this, item);
		}

		// -- THE SECTION IN USE: see the remarks --

		private void HearPresses(UIElement? on)
		{
			if (ReferenceEquals(on, _pressedOn)) return;
			_pressedOn?.RemoveHandler(PointerPressedEvent, _onPressed);
			_pressedOn = on;
			_pressedOn?.AddHandler(PointerPressedEvent, _onPressed, handledEventsToo: true);
		}

		// The position is in this control.
		private void OnPressed(DependencyObject? source, Point position)
		{
			if (Layout is not { } layout) return;
			if (SectionAt(source, out var isInside) is { } item) layout.Use(item);
			else if (!IsInWindow && !isInside && BackgroundBounds.Contains(position)) layout.Use(IsBackgroundASection ? layout.BackgroundItem : null);
		}

		// Only the keyboard: focus also moves by itself, at start-up and when the window comes back to the front.
		private void OnGotFocus(object sender, RoutedEventArgs e)
		{
			RememberFocus(e.OriginalSource as DependencyObject);
			if (e.OriginalSource is UIElement { FocusState: FocusState.Keyboard } source && SectionAt(source, out _) is { } item) Layout?.Use(item);
		}

		// Which section an element of the window belongs to, or null; and whether it is part of this control at all. A tab that is not in
		// front has none: its press may become a click (which picks it) or a drag (whose window becomes the one in use).
		private DockItem? SectionAt(DependencyObject? element, out bool isInside)
		{
			isInside = true;
			for (var d = element; d is not null; d = VisualTreeHelper.GetParent(d))
			{
				switch (d)
				{
					case DockDragHandle { DataContext: DockTabPlace { IsActive: false } }: return null;
					case DockSlot slot: return slot.Item;
					case SectionEdgeScroller { DataContext: DockContentPlace place }: return place.Item;
					case DockHostCell cell: return cell.Cell?.Item;
					case DockList: return null; // over everything: a press on it is not on what lies under it
					case DockHost host when ReferenceEquals(host, this): return null;
				}
			}
			isInside = false;
			return null;
		}

		// What last had the keyboard in each view, to go back to. A control in a menu of the view's is not in it, and is not kept.
		private void RememberFocus(DependencyObject? focused)
		{
			for (var d = focused; d is not null && !ReferenceEquals(d, this); d = VisualTreeHelper.GetParent(d))
			{
				if (d is not DockSlot { Item: { } item }) continue;
				if (Contents.FirstOrDefault(c => ReferenceEquals(c.Item, item)) is { } place) place.LastFocus = new WeakReference<DependencyObject>(focused!);
				return;
			}
		}

		/// <summary>Puts the keyboard in the item's view: where it last was, or on the first thing there that takes it, or on the buttons of
		/// the title row.</summary>
		/// <returns>False if there is nothing to put it on.</returns>
		internal bool Focus(DockItem item)
		{
			if (item.IsBackground) return TryFocus(BackgroundElement);
			UpdateLayout(); // a tab that has just come to the front has no view yet
			if (Contents.FirstOrDefault(c => ReferenceEquals(c.Item, item)) is { IsShown: true } place && SlotOf(place) is { } slot)
			{
				if (place.LastFocus is { } last && last.TryGetTarget(out var before) && IsIn(before, slot) && TryFocus(before)) return true;
				if (TryFocus(FocusManager.FindFirstFocusableElement(slot))) return true;
			}
			return TitleOf(item) is { } title && TryFocus(FocusManager.FindFirstFocusableElement(title));
		}

		// Programmatic: no thick focus box, as none shows in Visual Studio. The section's outline says where the keyboard is.
		private static bool TryFocus(DependencyObject? on) => on is UIElement element && element.Focus(FocusState.Programmatic);

		private static bool IsIn(DependencyObject element, DependencyObject parent)
		{
			for (var d = element; d is not null; d = VisualTreeHelper.GetParent(d))
			{
				if (ReferenceEquals(d, parent)) return true;
			}
			return false;
		}

		private DockSlot? SlotOf(DockContentPlace place) => Find<DockSlot>(DockHostContents.ContainerFromItem(place));

		// The title row of the section, or its grip. Null when its window's title bar is its title, or a tab all it has.
		private DockDragHandle? TitleOf(DockItem item) => Cells.FirstOrDefault(c => ReferenceEquals(c.Item, item)) is { } place && (place.HasTitle || place.HasGrip || place.HasTopTabs)
			? FrameOf(place)?.Title : null;

		private DockHostCell? FrameOf(DockCellPlace place) => Find<DockHostCell>(DockHostCells.ContainerFromItem(place));

		private static T? Find<T>(DependencyObject? at) where T : DependencyObject
		{
			if (at is null or T) return at as T;
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
			{
				if (Find<T>(VisualTreeHelper.GetChild(at, i)) is { } found) return found;
			}
			return null;
		}

		/// <summary>Opens the menu of the section's title row, under it.</summary>
		/// <returns>False if its window's title bar is its title.</returns>
		internal bool ShowMenuOf(DockItem item)
		{
			if (!IsAlone && TitleOf(item) is null && Cells.FirstOrDefault(c => ReferenceEquals(c.Item, item)) is { } tabbed
				&& FrameOf(tabbed) is { Title.ContextFlyout: DockMenu ofTabs } frame)
			{
				// Too low for a title, with tabs: from the section's own corner.
				ofTabs.Group = item.Layout.GroupOf(item);
				ofTabs.ShowAt(frame, new Point(0, 0));
				return true;
			}
			if (TitleOf(item) is not { ContextFlyout: { } menu } title) return false;
			menu.ShowAt(title, new FlyoutShowOptions { Position = new Point(0, title.ActualHeight), Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft });
			return true;
		}

		/// <summary>Opens the list of Ctrl+Tab in the middle of this control. It takes no focus.</summary>
		internal DockList ShowList(IReadOnlyList<DockListRow> rows, int picked)
		{
			FindName(nameof(DockHostListPopup)); // x:Load: makes it the first time
			DockHostList.MaxHeight = Math.Max(0, ActualHeight - 2 * ListInset);
			DockHostList.Show(rows, picked);
			DockHostListPopup.IsOpen = true;
			DockHostList.UpdateLayout(); // its size, before it is seen
			DockHostList.BringPickedIntoView();
			DockHostListPopup.HorizontalOffset = Math.Round((ActualWidth - DockHostList.ActualWidth) / 2);
			DockHostListPopup.VerticalOffset = Math.Round((ActualHeight - DockHostList.ActualHeight) / 2);
			return DockHostList;
		}

		internal void HideList() => DockHostListPopup.IsOpen = false;

		// The least room above and below that list, logical px.
		private const double ListInset = 24;

		private void OnInUseChanged(object? sender, EventArgs e) => ShowInUse();

		private void ShowInUse()
		{
			foreach (var cell in Cells) cell.IsInUse = cell.Item is { } item && ReferenceEquals(item, Layout?.InUse);
		}

		/// <summary>Works out the section's frame, which runs down around its front tab. Called again when its tabs
		/// have been laid out in other places.</summary>
		internal void ShowFrame(DockCellPlace cell)
		{
			// The middle of a line of whole physical px, so it is sharp at every scale. Counted from the frame's own corner.
			var scale = XamlRoot?.RasterizationScale ?? 1;
			var thickness = DockFrame.ThicknessAt(scale);
			double Snap(double at) => Math.Round(at * scale) / scale;

			double left = cell.Rect.X + cell.FrameMargin.Left, top = cell.Rect.Y + cell.FrameMargin.Top;
			double width = Snap(cell.Rect.Right - cell.FrameMargin.Right) - Snap(left), height = Snap(cell.Rect.Bottom - cell.FrameMargin.Bottom) - Snap(top);
			if (width <= thickness || height <= thickness) return;
			var near = thickness / 2;
			if (IsAlone)
			{
				ShowLineRoundTab(cell, width, height, thickness, scale);
				return;
			}
			if (cell.HasTopTabs)
			{
				ShowFrameUnderTabs(cell, width, height, Snap(TopTabsHeight - 1), thickness, Snap);
				return;
			}
			var foot = cell.Tabs.HasTabs ? Snap(height - TabsHeight) : height;
			Rect body = new(new Point(near, near), new Point(width - near, foot - near));
			Rect? around = null;
			if (cell.Tabs is { HasTabs: true, Front: { Rect.Width: > 0 } tab })
			{
				around = new Rect(new Point(Snap(tab.Rect.X) + near, foot - near), new Point(Math.Min(Snap(tab.Rect.Right), width) - near, height - near));
			}

			if (cell.FrameOf == (body, around)) return;
			cell.FrameOf = (body, around);
			cell.FrameThickness = thickness;
			cell.Frame = DockFrame.Around(body, around);
		}

		// The center's frame, which runs up around its front tab.
		private static void ShowFrameUnderTabs(DockCellPlace cell, double width, double height, double head, double thickness, Func<double, double> snap)
		{
			var near = thickness / 2;
			if (height <= head + thickness) return;
			Rect body = new(new Point(near, head + near), new Point(width - near, height - near));
			Rect? around = cell.Tabs.Front is { Rect.Width: > 0 } tab
				? new Rect(new Point(snap(tab.Rect.X) + near, near), new Point(Math.Min(snap(tab.Rect.Right), width) - near, head + near))
				: null;
			if (cell.FrameOf == (body, around)) return;
			cell.FrameOf = (body, around);
			cell.FrameThickness = thickness;
			cell.Frame = DockFrame.Around(body, around, isOnTop: true);
		}

		// All there is of a frame for a section that is all of a floating window: a line above its tabs, down around the front one.
		private static void ShowLineRoundTab(DockCellPlace cell, double width, double height, double thickness, double scale)
		{
			if (cell.Tabs is not { HasTabs: true, Front: { Rect.Width: > 0 } tab })
			{
				cell.FrameOf = null;
				cell.Frame = null;
				return;
			}
			var foot = height - TabsHeight;
			var at = new Rect(tab.Rect.X + cell.TabsMargin.Left, foot, tab.Rect.Width, TabsHeight);
			var body = new Rect(0, foot, width, 0);
			if (cell.FrameOf == (body, at)) return;
			cell.FrameOf = (body, at);
			cell.FrameThickness = thickness;
			cell.Frame = DockFrame.Under(width, at, scale);
		}

		// -- DRAGGING A LINE --

		private void OnLineDragStarted(object? sender, EventArgs e) =>
			_lineDrag = (sender as FrameworkElement)?.DataContext is DockLinePlace { Line: { } line } ? Tree?.BeginDrag(line) : null;

		// The tree raises Changed, which places everything again. Ctrl held = no snapping, as it means no guides in the other drags.
		private void OnLineDragDelta(object? sender, double distance) =>
			_lineDrag?.MoveTo(distance, snaps: !NativeMethods.IsDown(NativeMethods.VK_CONTROL));

		private void OnLineDragEnded(object? sender, EventArgs e)
		{
			var drag = _lineDrag;
			_lineDrag = null;
			drag?.End();
		}

		// -- DRAGGING A CORNER OF THE BACKGROUND'S OWN SECTION --

		private void OnCornerDragStarted(object? sender, EventArgs e) =>
			_cornerDrag = sender is DockCornerGrip corner && Layout?.BackgroundItem is { } item
				? Tree?.BeginCornerDrag(item.Id, corner.IsRight, corner.IsBottom, TreeWidth, TreeHeight, Metrics) : null;

		private void OnCornerDragDelta(object? sender, Point moved) => _cornerDrag?.MoveTo(moved.X, moved.Y);

		private void OnCornerDragEnded(object? sender, EventArgs e)
		{
			var drag = _cornerDrag;
			_cornerDrag = null;
			drag?.End();
		}

		private void OnCornerFillRequested(object? sender, EventArgs e)
		{
			if (Layout?.BackgroundItem is { } item) Tree?.TakeRoomBeside(item.Id, TreeWidth, TreeHeight, Metrics);
		}

		// -- FOR THE FLOATING WINDOWS --

		/// <summary>Where the item's view was when it last showed here, in the window's client area.</summary>
		internal bool TryGetLastBounds(string itemId, out Rect bounds, out double scale)
		{
			bounds = default;
			scale = XamlRoot?.RasterizationScale ?? 1;
			if (XamlRoot is null || !_lastBounds.TryGetValue(itemId, out var last)) return false;
			bounds = TransformToVisual(null).TransformBounds(last);
			return true;
		}

		/// <summary>Every place the group could be dropped with the pointer here (this control's coordinates), each with the middle of its
		/// guide: the window's four edges, and up to five round the middle of what the pointer is over. A section that is all of a floating
		/// window has only the five: the edges would say the same.</summary>
		internal List<DockGuidePlace> GuidesAt(DockGroup group, Point pointer)
		{
			var guides = new List<DockGuidePlace>();
			var ids = group.Items.Select(i => i.Id).ToList();
			if (Tree is not { } tree || !AreSectionsShown || !new Rect(0, 0, ActualWidth, ActualHeight).Contains(pointer)) return guides;

			// The first five guides: the ones round the middle.
			Rect? over = null;
			Func<DockSide, DockTarget> target = DockTarget.Background;
			if (Cells.FirstOrDefault(c => c.Rect.Contains(pointer)) is { Item: { } against } cell)
			{
				over = cell.Rect;
				// One that gets thin starts just high enough for its title, not at half, so that it takes no more of a stack than it needs.
				double? part = null;
				if (group is { Arrangement: null, Items: [{ Compact: { } compact }] } && cell.Rect.Height - DockSplitter.Thickness is > 0 and var room)
				{
					part = Math.Min(0.5, (compact.TitleFromHeight + 2) / room);
				}
				// Beside the center, not in it, an item gets what it gets beside the background: a side of the window, not half of the center.
				target = side => tree.IsInCenter(against.Id) ? DockTarget.Background(side)
					: DockTarget.Item(against.Id, side) with { Part = side is DockSide.Top or DockSide.Bottom ? part : null };
			}
			else if (Rooms.FirstOrDefault(r => r.Rect.Contains(pointer)) is { } room)
			{
				over = room.Rect;
				target = side => DockTarget.Room(room.Index, side);
			}
			else if (_backgroundRect is { } open && open.Contains(pointer))
			{
				over = open;
			}
			if (over is { } at)
			{
				// The middle of it, moved in where a short or narrow one at the window's edge would push some of the five outside.
				var middle = new Point(
					KeptIn(at.X + at.Width / 2, GuidesReach, ActualWidth), KeptIn(at.Y + at.Height / 2, GuidesReach, ActualHeight));
				foreach (var side in Enum.GetValues<DockSide>())
				{
					Add((int)side, target(side), new Point(middle.X + AcrossOf(side) * GuidePitch, middle.Y + DownOf(side) * GuidePitch));
				}
			}

			if (IsAlone) return guides;

			// The window's edges. One that would sit on one of the five gives way to it.
			var five = guides.Count;
			foreach (var side in new[] { DockSide.Left, DockSide.Top, DockSide.Right, DockSide.Bottom })
			{
				var middle = new Point(
					ActualWidth / 2 + AcrossOf(side) * (ActualWidth / 2 - EdgeGuideInset),
					ActualHeight / 2 + DownOf(side) * (ActualHeight / 2 - EdgeGuideInset));
				if (guides.Take(five).Any(g => Math.Abs(g.Middle.X - middle.X) < GuidePitch && Math.Abs(g.Middle.Y - middle.Y) < GuidePitch)) continue;
				Add(DockGuides.FirstEdge + (int)side, DockTarget.Window(side), middle);
			}
			return guides;

			void Add(int index, DockTarget to, Point middle)
			{
				if (tree.CanDock(ids, to, group.Arrangement)) guides.Add(new DockGuidePlace(index, to, middle));
			}
		}

		/// <summary>What letting go here does with no guide under the pointer: an open room asks to be filled, so anywhere in it does that.
		/// Null = nothing.</summary>
		internal DockTarget? RoomAt(DockGroup group, Point pointer) =>
			AreSectionsShown && Rooms.FirstOrDefault(r => r.Rect.Contains(pointer)) is { } room && DockTarget.Room(room.Index, DockSide.Center) is var target
				&& Tree?.CanDock(group.Items.Select(i => i.Id).ToList(), target, group.Arrangement) == true ? target : null;

		private static double KeptIn(double middle, double reach, double room) =>
			room < 2 * reach ? room / 2 : Math.Clamp(middle, reach, room - reach);

		private static int AcrossOf(DockSide side) => side switch { DockSide.Left => -1, DockSide.Right => 1, _ => 0 };

		private static int DownOf(DockSide side) => side switch { DockSide.Top => -1, DockSide.Bottom => 1, _ => 0 };

		/// <summary>Shows where the group would land, or nothing for null.</summary>
		internal void ShowPreview(DockGroup group, DockTarget? target)
		{
			if (target is not { } to || Tree?.Preview(group.Items.Select(i => i.Id).ToList(), to, TreeWidth, TreeHeight, Metrics, group.Arrangement) is not { } landing)
			{
				HidePreview();
				return;
			}
			var rect = ToHost(landing);
			DockHostPreview.Margin = new Thickness(rect.X, rect.Y, 0, 0);
			DockHostPreview.Width = rect.Width;
			DockHostPreview.Height = rect.Height;
			DockHostPreview.Visibility = Visibility.Visible;
		}

		internal void HidePreview() => DockHostPreview.Visibility = Visibility.Collapsed;
	}

	/// <summary>One dock guide to show: which of the nine, what it stands for, and where its middle goes in the host.</summary>
	internal readonly record struct DockGuidePlace(int Index, DockTarget Target, Point Middle);
}
