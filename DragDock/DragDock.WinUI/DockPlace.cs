using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DragDock.WinUI
{
	/// <summary>One thing a <see cref="DockHost"/> shows, and where in it. The host changes these; the XAML follows.</summary>
	internal abstract partial class DockPlace : INotifyPropertyChanged
	{
		/// <summary>Where it goes, in the host. Not bound: <see cref="DockPlacePanel"/> reads it when it lays out.</summary>
		public Rect Rect { get; set; }

		public event PropertyChangedEventHandler? PropertyChanged;

		protected void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
		{
			if (EqualityComparer<T>.Default.Equals(field, value)) return;
			field = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}
	}

	/// <summary>The frame of one set of tabs that shows: its title row, and its tabs when it has more than one item.</summary>
	internal sealed partial class DockCellPlace : DockPlace
	{
		private DockItem? _item;
		private Thickness _frameMargin;
		private Geometry? _frame;
		private double _frameThickness = 1;

		public DockCellPlace(DockHost host)
		{
			Host = host;
			Tabs = new DockTabsPlace(() => host.ShowFrame(this));
		}

		public DockHost Host { get; }

		/// <summary>The item in front, which the title row names and drags.</summary>
		public DockItem? Item { get => _item; set => Set(ref _item, value); }

		/// <summary>The room around the frame, at the window's edges.</summary>
		public Thickness FrameMargin { get => _frameMargin; set => Set(ref _frameMargin, value); }

		/// <summary>It has a title row of its own. Not when it is all of a floating window, whose title bar is its title.</summary>
		public bool HasTitle { get => _hasTitle; set => Set(ref _hasTitle, value); }

		private bool _hasTitle = true;

		/// <summary>It is wide enough for a <see cref="DockStyleSwitch"/> beside its title.</summary>
		public bool HasSwitchRoom { get => _hasSwitchRoom; set => Set(ref _hasSwitchRoom, value); }

		private bool _hasSwitchRoom = true;

		/// <summary>Its tabs are on top, in the title row's place: only in the center, as in Visual Studio (<see cref="DockCell.IsCenter"/>).</summary>
		public bool HasTopTabs { get => _hasTopTabs; set => Set(ref _hasTopTabs, value); }

		private bool _hasTopTabs;

		/// <summary>Its surface with a hole where its view goes, for the app's own element to show through and take the pointer
		/// (<see cref="DockItem.IsBackground"/>). Null = an ordinary section, all surface.</summary>
		public Geometry? OpenSurface
		{
			get => _openSurface;
			set
			{
				Set(ref _openSurface, value);
				IsOpen = value is not null;
			}
		}

		private Geometry? _openSurface;

		/// <summary>It has an <see cref="OpenSurface"/>. For x:Bind, which does not call a function again when an object given to it becomes
		/// null: this frame would stay clear when it is reused for an ordinary section.</summary>
		public bool IsOpen { get => _isOpen; private set => Set(ref _isOpen, value); }

		private bool _isOpen;

		/// <summary>What <see cref="OpenSurface"/> was made from.</summary>
		public (Size Size, Rect View, bool IsTopRound, bool IsTopLeftRound)? OpenSurfaceOf { get; set; }

		/// <summary>It has a grip in the title row's place, at the left end of a strip or on top of a column (<see cref="DockCompact"/>).</summary>
		public bool HasGrip { get => _hasGrip; set => Set(ref _hasGrip, value); }

		private bool _hasGrip;

		/// <summary>The form it has at its size now.</summary>
		public DockShape Shape { get => _shape; set => Set(ref _shape, value); }

		private DockShape _shape;

		/// <summary>The room at both ends of its tabs: clear of a window's round corners.</summary>
		public Thickness TabsMargin { get => _tabsMargin; set => Set(ref _tabsMargin, value); }

		private Thickness _tabsMargin;

		/// <summary>The frame's line (<see cref="DockFrame"/>).</summary>
		public Geometry? Frame { get => _frame; set => Set(ref _frame, value); }

		/// <summary>One px or more, whole on the screen.</summary>
		public double FrameThickness { get => _frameThickness; set => Set(ref _frameThickness, value); }

		/// <summary>What <see cref="Frame"/> was made from, so the same one is not made again.</summary>
		public (Rect Body, Rect? Tab)? FrameOf { get; set; }

		/// <summary>Its tabs, when it has more than one item.</summary>
		public DockTabsPlace Tabs { get; }

		/// <summary>The section in front is the one in use (<see cref="DockLayout.InUse"/>), so its frame has the accent.</summary>
		public bool IsInUse { get => _isInUse; set => Set(ref _isInUse, value); }

		private bool _isInUse;
	}

	/// <summary>One tab. Its Rect is in the tab strip, and the strip's panel writes it.</summary>
	internal sealed partial class DockTabPlace : DockPlace
	{
		private DockItem? _item;
		private bool _isActive;
		private bool _hasPlace = true;

		public DockTabPlace(DockTabsPlace tabs) => Tabs = tabs;

		/// <summary>The tabs it is one of.</summary>
		public DockTabsPlace Tabs { get; }

		public DockItem? Item { get => _item; set => Set(ref _item, value); }

		/// <summary>It is the one in front.</summary>
		public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

		/// <summary>There is room for it. False = it is only in the menu at the end of the strip.</summary>
		public bool HasPlace { get => _hasPlace; set => Set(ref _hasPlace, value); }

		/// <summary>Another tab beside it has the same title, so only its group tells them apart.</summary>
		public bool KeepsGroup { get; set; }

		/// <summary>What its group takes, gap included. <see cref="DockTabLabel"/> measures it.</summary>
		public double GroupWidth { get; set; }

		// -- x:Bind helpers --

		public double TextOpacity(bool isActive) => isActive ? 1 : 0.75;

		// On top (DockTabsPlace.IsOnTop) they are a little larger, as they stand in for the title row.
		public double HeightWhen(bool isOnTop) => isOnTop ? DockHost.TopTabsHeight : DockHost.TabsHeight;

		public Thickness PaddingWhen(bool isOnTop) => isOnTop ? new(14, 0, 14, 0) : new(10, 0, 10, 0);

		public CornerRadius CornersWhen(bool isOnTop) => isOnTop ? new(6, 6, 0, 0) : new(0, 0, 6, 6);

		public Windows.UI.Text.FontWeight WeightWhen(bool isOnTop, bool isActive) =>
			isOnTop && isActive ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;

		public double PlaceOpacity(bool hasPlace) => hasPlace ? 1 : 0;

		public string FullName(string? group, string? title) => string.IsNullOrEmpty(group) ? title ?? "" : $"{group}: {title}";
	}

	/// <summary>One item's own view. Kept for as long as the host lives (in a floating window: while
	/// its item is there), so moving a section around never builds it again.</summary>
	internal sealed partial class DockContentPlace : DockPlace
	{
		private bool _isShown;

		public DockContentPlace(DockHost host, DockItem item)
		{
			Host = host;
			Item = item;
			_slotItem = item;
			if ((host.IsInWindow ? DockTemplates.ForFloating(item) : DockTemplates.ForSlot(item)) is not null) return;
			Problem = DockProblems.NoTemplate(item);
			DockProblems.Tell(Problem);
		}

		public DockHost Host { get; }

		public DockItem Item { get; }

		/// <summary><see cref="Item"/>, for its <see cref="DockSlot"/>, until <see cref="LetGo"/>.</summary>
		public DockItem? SlotItem { get => _slotItem; private set => Set(ref _slotItem, value); }

		private DockItem? _slotItem;

		/// <summary>Its view goes. The slot listens to the item and holds it, and unless it stops, neither they nor the view ever leave memory.</summary>
		public void LetGo() => SlotItem = null;

		/// <summary>Why there is no view, shown where it would be. Empty = there is one.</summary>
		public string Problem { get; } = "";

		/// <summary>What last had the keyboard in the view (<see cref="DockHost"/>).</summary>
		public WeakReference<DependencyObject>? LastFocus { get; set; }

		public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }

		/// <summary>It is all of a floating window: it has no frame of ours around it.</summary>
		public bool IsAlone { get => _isAlone; set => Set(ref _isAlone, value); }

		private bool _isAlone;

		/// <summary>The form the section has at its size now, which its view may follow.</summary>
		public DockShape Shape { get => _shape; set => Set(ref _shape, value); }

		private DockShape _shape;

		// -- x:Bind helpers --

		public Thickness SlotPadding(Thickness floating) => Host.IsInWindow && !DockTemplates.HasFloating(Item) ? floating : default;

		// On the frame itself, which is 1 px outside the view's room. Alone in a window, Windows draws the edge: just inside that.
		public Thickness ScrollerMargin(bool isAlone) => new(0, 0, isAlone ? 1 : -1, 0);

		// What hides the frame under the thumb, where there is one.
		public Brush? ScrollerSurface(bool isAlone, Brush? surface) => isAlone ? null : surface;

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
	}

	/// <summary>A place with nothing in it, kept open for any item (<see cref="DockOpenRoom"/>).</summary>
	internal sealed partial class DockRoomPlace : DockPlace
	{
		private Thickness _frameMargin;

		public DockRoomPlace(DockHost host) => Host = host;

		public DockHost Host { get; }

		/// <summary>Which one, for <see cref="DockTarget.Room"/>.</summary>
		public int Index { get; set; }

		/// <summary>The room around its outline, at the window's edges.</summary>
		public Thickness FrameMargin { get => _frameMargin; set => Set(ref _frameMargin, value); }
	}

	/// <summary>The gap between two parts.</summary>
	internal sealed partial class DockLinePlace : DockPlace
	{
		private bool _isUpright;

		public DockLinePlace(DockHost host) => Host = host;

		public DockHost Host { get; }

		/// <summary>The line of the arrangement on screen now, for a drag to begin on.</summary>
		public DockLine? Line { get; set; }

		public bool IsUpright { get => _isUpright; set => Set(ref _isUpright, value); }
	}
}
