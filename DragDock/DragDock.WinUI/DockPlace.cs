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

		public ObservableCollection<DockTabPlace> Tabs { get; } = new();
	}

	/// <summary>One tab of a cell.</summary>
	internal sealed partial class DockTabPlace : DockPlace
	{
		private DockItem? _item;
		private bool _isActive;

		public DockItem? Item { get => _item; set => Set(ref _item, value); }

		/// <summary>It is the one in front.</summary>
		public bool IsActive { get => _isActive; set => Set(ref _isActive, value); }

		public Visibility ShownWhen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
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
