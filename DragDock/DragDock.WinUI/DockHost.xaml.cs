using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>
	/// The docked side of a <see cref="DockLayout"/> on screen (see the XAML header). The app sets <see cref="Layout"/>, the
	/// smallest sizes and its two brushes, hands it to <see cref="DockFloatingWindows.Attach"/>, and reads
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
	/// THE SECTION IN USE (<see cref="DockLayout.InUse"/>) is the last one pressed anywhere, or reached with the keyboard. A press on
	/// the app's background leaves none in use. A press elsewhere (a menu, a line) changes nothing. Presses are heard on the window's
	/// whole content, also those a control has already handled, and none is taken from it.
	/// </para>
	/// </remarks>
	public sealed partial class DockHost : UserControl
	{
		// A cell's parts, logical px (DockHostCell.xaml). The line's is DockSplitter's.
		private const double TitleHeight = 24;
		private const double TitleGap = 4;
		private const double TabsHeight = 26;

		// How far in from the window's edge a guide's middle sits, and the pitch of the five.
		private const double EdgeGuideInset = 42;
		internal const double GuidePitch = DockGuide.Size + 4;

		/// <summary>How far the five guides reach from their middle, with a little room round them.</summary>
		internal const double GuidesReach = 1.5 * GuidePitch;

		private readonly Dictionary<string, Rect> _lastBounds = new(StringComparer.Ordinal);
		private Rect? _backgroundRect;
		private DockLineDrag? _lineDrag;

		// How far in from a section's edges its outline runs, clear of the lines between sections and of a scroll bar at the right.
		// Above the title row it goes into the empty foot of the line there. DockHostCell.xaml's tabs start at the same left.
		private const double OutlineLeft = 4;
		private const double OutlineRight = 1;
		private const double OutlineAbove = 2;
		private const double OutlineBelow = 1;

		private readonly PointerEventHandler _onPressed;
		private UIElement? _pressedOn;
		private (Rect Body, Rect? Tab, double Scale)? _outline;

		/// <summary>Makes an empty host.</summary>
		public DockHost()
		{
			InitializeComponent();
			SizeChanged += (_, _) => Refresh();
			_onPressed = (_, e) => OnPressed(e.OriginalSource as DependencyObject, e.GetCurrentPoint(this).Position);
			Loaded += (_, _) => HearPresses(XamlRoot?.Content);
			Unloaded += (_, _) => HearPresses(null);
			GotFocus += OnGotFocus;
		}

		internal ObservableCollection<DockCellPlace> Cells { get; } = new();

		internal ObservableCollection<DockContentPlace> Contents { get; } = new();

		internal ObservableCollection<DockLinePlace> Lines { get; } = new();

		/// <summary>Everything was given its place again: the background's room may have changed.</summary>
		public event EventHandler? Arranged;

		/// <summary>An item's docked view was built and is on screen for the first time.</summary>
		public event EventHandler<DockItem>? ContentShown;

		/// <summary>The room no section covers, in this control's own coordinates. All of it when no section is docked, none when the
		/// tree has no background.</summary>
		public Rect BackgroundBounds { get; private set; }

		// -- WHAT THE APP SETS --

		/// <summary>The items and where they are. Set once, after every item is added.</summary>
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
		public static readonly DependencyProperty LeastHeightProperty = Refreshing(nameof(LeastHeight), typeof(double), 88d);

		/// <summary>The smallest the background's room may be, each way.</summary>
		public double BackgroundLeast
		{
			get => (double)GetValue(BackgroundLeastProperty);
			set => SetValue(BackgroundLeastProperty, value);
		}

		/// <summary>Identifies <see cref="BackgroundLeast"/>.</summary>
		public static readonly DependencyProperty BackgroundLeastProperty = Refreshing(nameof(BackgroundLeast), typeof(double), 100d);

		/// <summary>Extra room above the title rows along the top edge.</summary>
		public double TopInset
		{
			get => (double)GetValue(TopInsetProperty);
			set => SetValue(TopInsetProperty, value);
		}

		/// <summary>Identifies <see cref="TopInset"/>.</summary>
		public static readonly DependencyProperty TopInsetProperty = Refreshing(nameof(TopInset), typeof(double), 10d);

		/// <summary>How far short of the top and bottom edge an upright line beside the background stops, for an app that draws its
		/// own rounded corner there. 0 = it runs to the edge.</summary>
		public double LineEndGap
		{
			get => (double)GetValue(LineEndGapProperty);
			set => SetValue(LineEndGapProperty, value);
		}

		/// <summary>Identifies <see cref="LineEndGap"/>.</summary>
		public static readonly DependencyProperty LineEndGapProperty = Refreshing(nameof(LineEndGap), typeof(double), 0d);

		/// <summary>False = every docked section steps aside for now, and the background has it all. Floating windows stay. Nothing
		/// about the layout changes.</summary>
		public bool AreSectionsShown
		{
			get => (bool)GetValue(AreSectionsShownProperty);
			set => SetValue(AreSectionsShownProperty, value);
		}

		/// <summary>Identifies <see cref="AreSectionsShown"/>.</summary>
		public static readonly DependencyProperty AreSectionsShownProperty = Refreshing(nameof(AreSectionsShown), typeof(bool), true);

		/// <summary>What the sections are painted on.</summary>
		public Brush? SurfaceBrush
		{
			get => (Brush?)GetValue(SurfaceBrushProperty);
			set => SetValue(SurfaceBrushProperty, value);
		}

		/// <summary>Identifies <see cref="SurfaceBrush"/>.</summary>
		public static readonly DependencyProperty SurfaceBrushProperty =
			DependencyProperty.Register(nameof(SurfaceBrush), typeof(Brush), typeof(DockHost), new PropertyMetadata(null));

		/// <summary>The lines between sections, at rest.</summary>
		public Brush? LineBrush
		{
			get => (Brush?)GetValue(LineBrushProperty);
			set => SetValue(LineBrushProperty, value);
		}

		/// <summary>Identifies <see cref="LineBrush"/>.</summary>
		public static readonly DependencyProperty LineBrushProperty =
			DependencyProperty.Register(nameof(LineBrush), typeof(Brush), typeof(DockHost), new PropertyMetadata(null));

		/// <summary>The lines' tooltip.</summary>
		public string LineHint
		{
			get => (string)GetValue(LineHintProperty);
			set => SetValue(LineHintProperty, value);
		}

		/// <summary>Identifies <see cref="LineHint"/>.</summary>
		public static readonly DependencyProperty LineHintProperty =
			DependencyProperty.Register(nameof(LineHint), typeof(string), typeof(DockHost), new PropertyMetadata("Drag to resize"));

		/// <summary>The Hide button's tooltip: the app can say where to bring a section back.</summary>
		public string HideHint
		{
			get => (string)GetValue(HideHintProperty);
			set => SetValue(HideHintProperty, value);
		}

		/// <summary>Identifies <see cref="HideHint"/>.</summary>
		public static readonly DependencyProperty HideHintProperty =
			DependencyProperty.Register(nameof(HideHint), typeof(string), typeof(DockHost), new PropertyMetadata("Hide"));

		private static DependencyProperty Refreshing(string name, Type type, object value) =>
			DependencyProperty.Register(name, type, typeof(DockHost), new PropertyMetadata(value, (d, _) => ((DockHost)d).Refresh()));

		private void OnLayoutChanged(DependencyPropertyChangedEventArgs e)
		{
			if (e.OldValue is DockLayout old)
			{
				old.Tree.Changed -= OnChanged;
				old.InUseChanged -= OnInUseChanged;
				foreach (var item in old.Items)
				{
					item.StateChanged -= OnChanged;
					item.AvailabilityChanged -= OnChanged;
				}
				Cells.Clear();
				Contents.Clear();
				Lines.Clear();
			}
			if (e.NewValue is DockLayout layout)
			{
				layout.Tree.Changed += OnChanged;
				layout.InUseChanged += OnInUseChanged;
				foreach (var item in layout.Items)
				{
					item.StateChanged += OnChanged;
					item.AvailabilityChanged += OnChanged;
				}
			}
			Refresh();
		}

		private void OnChanged(object? sender, EventArgs e) => Refresh();

		// -- PLACING --

		private DockMetrics Metrics => new(LeastWidth, LeastHeight, TitleHeight, DockSplitter.Thickness, BackgroundLeast, BackgroundLeast);

		// The room the tree shares out: all but TopInset, which every part along the top edge gets on top of its own.
		private double TreeHeight => Math.Max(0, ActualHeight - TopInset);

		// A place of the tree's in this control, on whole px so that neighbors meet without a seam.
		private Rect ToHost(DockRect r)
		{
			double left = Math.Round(r.X), right = Math.Round(r.X + r.Width);
			double top = r.Y <= 0 ? 0 : Math.Round(r.Y + TopInset), bottom = Math.Round(r.Y + r.Height + TopInset);
			return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
		}

		private void Refresh()
		{
			if (Layout is not { } layout || ActualWidth <= 0 || ActualHeight <= 0) return;

			var all = new Rect(0, 0, ActualWidth, ActualHeight);
			var arranged = AreSectionsShown ? layout.Tree.Arrange(ActualWidth, TreeHeight, Metrics) : new DockArrangement([], [], null);
			DockLineTrace.Arranged(arranged); // line trace (temporary)
			_backgroundRect = arranged.Background is { } b ? ToHost(b) : arranged.Cells.Count == 0 ? all : null;

			SetCount(Cells, arranged.Cells.Count, () => new DockCellPlace(this));
			var shown = new HashSet<string>(StringComparer.Ordinal);
			for (int i = 0; i < Cells.Count; i++) PlaceCell(layout, arranged.Cells[i], Cells[i], shown);
			foreach (var content in Contents) content.IsShown = shown.Contains(content.Item.Id);

			SetCount(Lines, arranged.Lines.Count, () => new DockLinePlace(this));
			var background = _backgroundRect;
			for (int i = 0; i < Lines.Count; i++) PlaceLine(arranged.Lines[i], Lines[i], ref background);
			BackgroundBounds = background ?? default;
			ShowInUse();

			foreach (var list in new[] { DockHostCells, DockHostContents, DockHostLines }) list.ItemsPanelRoot?.InvalidateMeasure();
			Arranged?.Invoke(this, EventArgs.Empty);
		}

		private void PlaceCell(DockLayout layout, DockCell cell, DockCellPlace place, HashSet<string> shown)
		{
			var rect = ToHost(cell.Rect);
			var item = layout.Find(cell.ActiveId)!;
			place.Rect = rect;
			place.TitleTop = rect.Y <= 0 ? TopInset : 0;
			// A section dragged too low for both keeps its title row.
			var hasTabs = cell.ItemIds.Count > 1 && !cell.IsShut && rect.Height >= place.TitleTop + TitleHeight + TabsHeight;
			place.HasTabs = hasTabs;
			place.Item = item;
			SetCount(place.Tabs, hasTabs ? cell.ItemIds.Count : 0, () => new DockTabPlace(place));
			for (int i = 0; i < place.Tabs.Count; i++)
			{
				place.Tabs[i].Item = layout.Find(cell.ItemIds[i]);
				place.Tabs[i].IsActive = cell.ItemIds[i] == cell.ActiveId;
			}
			foreach (var tab in place.Tabs) tab.KeepsGroup = place.Tabs.Count(t => t.Item?.Title == tab.Item?.Title) > 1;
			if (!hasTabs) place.HasMoreTabs = false; // no strip is laid out to say so
			place.TabsPanel?.InvalidateMeasure(); // which is in front can change who has a place, and no size changes with it

			var top = rect.Y + place.TitleTop + TitleHeight + TitleGap;
			var middle = new Rect(rect.X, top, rect.Width, Math.Max(0, rect.Bottom - (hasTabs ? TabsHeight : 0) - top));
			// Where a floating window would open beside it (DockFloatingWindows).
			_lastBounds[item.Id] = cell.IsShut ? rect : middle;
			if (cell.IsShut) return;

			var content = Contents.FirstOrDefault(c => ReferenceEquals(c.Item, item));
			if (content is null) Contents.Add(content = new DockContentPlace(item));
			content.Rect = middle;
			shown.Add(item.Id);
		}

		// A line, and what it leaves of the background: past its far hairline the background shows through.
		private void PlaceLine(DockLine line, DockLinePlace place, ref Rect? background)
		{
			var rect = ToHost(line.Rect);
			place.Rect = rect;
			place.Line = line;
			place.IsUpright = line.IsUpright;

			bool after = false, before = false, startsAtEdge = false, endsAtEdge = false;
			if (_backgroundRect is { } room)
			{
				if (line.IsUpright)
				{
					bool along = room.Y <= rect.Y && room.Bottom >= rect.Bottom;
					after = along && room.X == rect.Right;
					before = along && room.Right == rect.X;
					startsAtEdge = room.Y <= 0;
					endsAtEdge = room.Bottom >= Math.Round(ActualHeight);
				}
				else
				{
					bool along = room.X <= rect.X && room.Right >= rect.Right;
					after = along && room.Y == rect.Bottom;
					before = along && room.Bottom == rect.Y;
				}
			}
			place.IsMirrored = before;
			place.IsOpenBeyond = after || before;
			place.StartGap = (after || before) && startsAtEdge ? LineEndGap : 0;
			place.EndGap = (after || before) && endsAtEdge ? LineEndGap : 0;

			if (!place.IsOpenBeyond || background is not { } left) return;
			const double beyond = DockSplitter.Thickness - DockSplitter.GroundThickness;
			background = (line.IsUpright, after) switch
			{
				(true, true) => new Rect(left.X - beyond, left.Y, left.Width + beyond, left.Height),
				(true, false) => new Rect(left.X, left.Y, left.Width + beyond, left.Height),
				(false, true) => new Rect(left.X, left.Y - beyond, left.Width, left.Height + beyond),
				_ => new Rect(left.X, left.Y, left.Width, left.Height + beyond),
			};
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
			else if (!isInside && BackgroundBounds.Contains(position)) layout.Use(null);
		}

		// Only the keyboard: focus also moves by itself, at start-up and when the window comes back to the front.
		private void OnGotFocus(object sender, RoutedEventArgs e)
		{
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
					case DockHostCell cell: return cell.Cell?.Item;
					case DockHost host when ReferenceEquals(host, this): return null;
				}
			}
			isInside = false;
			return null;
		}

		private void OnInUseChanged(object? sender, EventArgs e) => ShowInUse();

		private void ShowInUse()
		{
			foreach (var cell in Cells) cell.IsInUse = cell.Item is { } item && ReferenceEquals(item, Layout?.InUse);
			ShowOutline();
		}

		/// <summary>Draws the outline around the section in use, or none. <see cref="DockTabsPanel"/> calls it when tabs have moved.</summary>
		internal void ShowOutline()
		{
			if (Cells.FirstOrDefault(c => c.IsInUse) is not { } cell)
			{
				DockHostOutline.Visibility = Visibility.Collapsed;
				return;
			}

			// The middle of a line of whole physical px, so it is sharp at every scale.
			var scale = XamlRoot?.RasterizationScale ?? 1;
			var thickness = Math.Max(1, Math.Round(scale)) / scale;
			double Snap(double at) => Math.Round(at * scale) / scale + thickness / 2;

			var at = cell.Rect;
			double left = Snap(at.X + OutlineLeft), right = Snap(at.Right - OutlineRight - thickness);
			double top = Snap(at.Y + cell.TitleTop - OutlineAbove), bottom = Snap(at.Bottom - OutlineBelow - thickness);
			Rect body = new(new Point(left, top), new Point(right, bottom));
			Rect? around = null;
			if (cell.HasTabs)
			{
				var foot = Snap(at.Bottom - TabsHeight);
				body = new Rect(new Point(left, top), new Point(right, foot));
				if (cell.Tabs.FirstOrDefault(t => t.IsActive) is { Rect.Width: > 0 } tab)
				{
					var start = at.X + OutlineLeft;
					around = new Rect(new Point(Snap(start + tab.Rect.X), foot), new Point(Snap(start + tab.Rect.Right - thickness), bottom));
				}
			}

			DockHostOutline.Visibility = Visibility.Visible;
			if (_outline == (body, around, scale)) return;
			_outline = (body, around, scale);
			DockHostOutline.StrokeThickness = thickness;
			DockHostOutline.Data = DockOutline.Around(body, around);
		}

		// -- DRAGGING A LINE --

		private void OnLineDragStarted(object? sender, EventArgs e) =>
			_lineDrag = (sender as FrameworkElement)?.DataContext is DockLinePlace { Line: { } line } ? Layout?.Tree.BeginDrag(line) : null;

		// The tree raises Changed, which places everything again. Ctrl held = no snapping, as it means no guides in the other drags.
		private void OnLineDragDelta(object? sender, double distance) =>
			_lineDrag?.MoveTo(distance, snaps: !NativeMethods.IsDown(NativeMethods.VK_CONTROL));

		private void OnLineDragEnded(object? sender, EventArgs e) => _lineDrag = null;

		// -- FOR THE FLOATING WINDOWS --

		/// <summary>Where the item's view was when it was last docked here, in the window's client area.</summary>
		internal bool TryGetLastBounds(string itemId, out Rect bounds, out double scale)
		{
			bounds = default;
			scale = XamlRoot?.RasterizationScale ?? 1;
			if (XamlRoot is null || !_lastBounds.TryGetValue(itemId, out var last)) return false;
			bounds = TransformToVisual(null).TransformBounds(last);
			return true;
		}

		/// <summary>Every place the item could be dropped with the pointer here (this control's coordinates), each with the middle of its
		/// guide: the window's four edges, and up to five round the middle of what the pointer is over.</summary>
		internal List<DockGuidePlace> GuidesAt(DockItem item, Point pointer)
		{
			var guides = new List<DockGuidePlace>();
			if (Layout is not { } layout || !AreSectionsShown || !new Rect(0, 0, ActualWidth, ActualHeight).Contains(pointer)) return guides;

			// The first five guides: the ones round the middle.
			Rect? over = null;
			Func<DockSide, DockTarget> target = DockTarget.Background;
			if (Cells.FirstOrDefault(c => c.Rect.Contains(pointer)) is { Item: { } against } cell)
			{
				over = cell.Rect;
				target = side => DockTarget.Item(against.Id, side);
			}
			else if (_backgroundRect is { } room && room.Contains(pointer))
			{
				over = room;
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
				if (layout.Tree.CanDock(item.Id, to)) guides.Add(new DockGuidePlace(index, to, middle));
			}
		}

		private static double KeptIn(double middle, double reach, double room) =>
			room < 2 * reach ? room / 2 : Math.Clamp(middle, reach, room - reach);

		private static int AcrossOf(DockSide side) => side switch { DockSide.Left => -1, DockSide.Right => 1, _ => 0 };

		private static int DownOf(DockSide side) => side switch { DockSide.Top => -1, DockSide.Bottom => 1, _ => 0 };

		/// <summary>Shows where the item would land, or nothing for null.</summary>
		internal void ShowPreview(DockItem item, DockTarget? target)
		{
			if (target is not { } to || Layout?.Tree.Preview(item.Id, to, ActualWidth, TreeHeight, Metrics) is not { } landing)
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
