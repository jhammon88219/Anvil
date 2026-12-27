using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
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
		private double _titleTop;
		private bool _hasTabs;

		public DockCellPlace(DockHost host) => Host = host;

		public DockHost Host { get; }

		/// <summary>The item in front, which the title row names and drags.</summary>
		public DockItem? Item { get => _item; set => Set(ref _item, value); }

		/// <summary>The room above the title row.</summary>
		public double TitleTop { get => _titleTop; set => Set(ref _titleTop, value); }

		/// <summary>The tab strip shows.</summary>
		public bool HasTabs { get => _hasTabs; set => Set(ref _hasTabs, value); }

		/// <summary>Some tabs have no place in the strip: the button that lists them shows.</summary>
		public bool HasMoreTabs { get => _hasMoreTabs; set => Set(ref _hasMoreTabs, value); }

		/// <summary>The section in front is the one in use (<see cref="DockLayout.InUse"/>), and the outline is around it.</summary>
		public bool IsInUse
		{
			get => _isInUse;
			set
			{
				Set(ref _isInUse, value);
				foreach (var tab in Tabs) tab.IsInUse = value;
			}
		}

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
		private bool _isInUse;
		private bool _hasPlace = true;

		public DockTabPlace(DockCellPlace cell) => Cell = cell;

		public DockCellPlace Cell { get; }

		public DockItem? Item { get => _item; set => Set(ref _item, value); }

		/// <summary>It is the one in front.</summary>
		public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

		/// <summary>Its section has the outline.</summary>
		public bool IsInUse { get => _isInUse; set => Set(ref _isInUse, value); }

		/// <summary>There is room for it. False = it is only in the menu at the end of the strip.</summary>
		public bool HasPlace { get => _hasPlace; set => Set(ref _hasPlace, value); }

		/// <summary>Another tab beside it has the same title, so only its group tells them apart.</summary>
		public bool KeepsGroup { get; set; }

		/// <summary>What its group takes, gap included. <see cref="DockTabLabel"/> measures it.</summary>
		public double GroupWidth { get; set; }

		// -- x:Bind helpers --

		// In front but not in use: filled. In use, the outline shows which is in front.
		public Visibility FillShown(bool isActive, bool isInUse) => isActive && !isInUse ? Visibility.Visible : Visibility.Collapsed;

		public double TextOpacity(bool isActive) => isActive ? 1 : 0.75;

		public double PlaceOpacity(bool hasPlace) => hasPlace ? 1 : 0;

		public string FullName(DockItem? item) => item is null ? "" : string.IsNullOrEmpty(item.Group) ? item.Title : $"{item.Group}: {item.Title}";
	}

	/// <summary>One item's own view. Kept for as long as the host lives, so moving a section around never builds it again.</summary>
	internal sealed partial class DockContentPlace : DockPlace
	{
		private bool _isShown;

		public DockContentPlace(DockItem item) => Item = item;

		public DockItem Item { get; }

		public bool IsShown { get => _isShown; set => Set(ref _isShown, value); }

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
	}

	/// <summary>One line between two parts.</summary>
	internal sealed partial class DockLinePlace : DockPlace
	{
		private bool _isUpright;
		private bool _isMirrored;
		private bool _isOpenBeyond;
		private double _startGap;
		private double _endGap;

		public DockLinePlace(DockHost host) => Host = host;

		public DockHost Host { get; }

		/// <summary>The line of the arrangement on screen now, for a drag to begin on.</summary>
		public DockLine? Line { get; set; }

		public bool IsUpright { get => _isUpright; set => Set(ref _isUpright, value); }

		/// <summary>Its tab points left or up, because the background is on that side.</summary>
		public bool IsMirrored { get => _isMirrored; set => Set(ref _isMirrored, value); }

		/// <summary>The background runs along the whole of its far side, and shows through the room past the lines.</summary>
		public bool IsOpenBeyond { get => _isOpenBeyond; set => Set(ref _isOpenBeyond, value); }

		public double StartGap { get => _startGap; set => Set(ref _startGap, value); }

		public double EndGap { get => _endGap; set => Set(ref _endGap, value); }
	}
}
