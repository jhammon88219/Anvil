using System.Collections.ObjectModel;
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
		private bool _hasTabs;

		public DockCellPlace(DockHost host) => Host = host;

		public DockHost Host { get; }

		/// <summary>The item in front, which the title row names and drags.</summary>
		public DockItem? Item { get => _item; set => Set(ref _item, value); }

		/// <summary>The room around the frame, at the window's edges.</summary>
		public Thickness FrameMargin { get => _frameMargin; set => Set(ref _frameMargin, value); }

		/// <summary>The frame's line (<see cref="DockFrame"/>).</summary>
		public Geometry? Frame { get => _frame; set => Set(ref _frame, value); }

		/// <summary>One px or more, whole on the screen.</summary>
		public double FrameThickness { get => _frameThickness; set => Set(ref _frameThickness, value); }

		/// <summary>What <see cref="Frame"/> was made from, so the same one is not made again.</summary>
		public (Rect Body, Rect? Tab)? FrameOf { get; set; }

		/// <summary>The tab strip shows.</summary>
		public bool HasTabs { get => _hasTabs; set => Set(ref _hasTabs, value); }

		/// <summary>Some tabs have no place in the strip: the button that lists them shows.</summary>
		public bool HasMoreTabs { get => _hasMoreTabs; set => Set(ref _hasMoreTabs, value); }

		/// <summary>The section in front is the one in use (<see cref="DockLayout.InUse"/>), so its frame has the accent.</summary>
		public bool IsInUse { get => _isInUse; set => Set(ref _isInUse, value); }

		public ObservableCollection<DockTabPlace> Tabs { get; } = new();

		/// <summary>The panel its tabs are in, once they have been laid out. The host asks it to share the room out again.</summary>
		public DockTabsPanel? TabsPanel { get; set; }

		private bool _hasMoreTabs;
		private bool _isInUse;
	}

	/// <summary>One tab of a cell. Its Rect is in the tab strip, and the strip's panel writes it.</summary>
	internal sealed partial class DockTabPlace : DockPlace
	{
		private DockItem? _item;
		private bool _isActive;
		private bool _hasPlace = true;

		public DockTabPlace(DockCellPlace cell) => Cell = cell;

		public DockCellPlace Cell { get; }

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

		public double PlaceOpacity(bool hasPlace) => hasPlace ? 1 : 0;

		public string FullName(DockItem? item) => item is null ? "" : string.IsNullOrEmpty(item.Group) ? item.Title : $"{item.Group}: {item.Title}";
	}

	/// <summary>One item's own view. Kept for as long as the host lives, so moving a section around never builds it again.</summary>
	internal sealed partial class DockContentPlace : DockPlace
	{
		private bool _isShown;

		public DockContentPlace(DockHost host, DockItem item)
		{
			Host = host;
			Item = item;
		}

		public DockHost Host { get; }

		public DockItem Item { get; }

		public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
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
