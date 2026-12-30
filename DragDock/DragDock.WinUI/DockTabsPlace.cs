using System.Collections.ObjectModel;

namespace DragDock.WinUI
{
	/// <summary>The tabs of one section, docked or floating: what <see cref="DockTabStrip"/> shows.</summary>
	/// <param name="moved">Called when tabs have been laid out in other places, for the line around the front one.</param>
	internal sealed partial class DockTabsPlace(Action moved) : DockPlace
	{
		private bool _hasTabs;
		private bool _hasMoreTabs;

		/// <summary>The tab strip shows.</summary>
		public bool HasTabs { get => _hasTabs; private set => Set(ref _hasTabs, value); }

		/// <summary>The strip is along the section's top, not its foot.</summary>
		public bool IsOnTop { get => _isOnTop; set => Set(ref _isOnTop, value); }

		private bool _isOnTop;

		/// <summary>Some tabs have no place in the strip: the button that lists them shows.</summary>
		public bool HasMoreTabs { get => _hasMoreTabs; set => Set(ref _hasMoreTabs, value); }

		public ObservableCollection<DockTabPlace> Tabs { get; } = new();

		/// <summary>The one in front, or null with no tabs.</summary>
		public DockTabPlace? Front => Tabs.FirstOrDefault(t => t.IsActive);

		/// <summary>The panel the tabs are in, once they have been laid out.</summary>
		public DockTabsPanel? Panel { get; set; }

		public void TellMoved() => moved();

		/// <summary>Shows these as tabs. None = no strip.</summary>
		public void Show(IReadOnlyList<DockItem> items, DockItem front)
		{
			HasTabs = items.Count > 0;
			// Reused in order, so a tab being dragged along keeps its element, and the pointer with it.
			while (Tabs.Count > items.Count) RemoveLast();
			while (Tabs.Count < items.Count) Tabs.Add(new DockTabPlace(this));
			for (int i = 0; i < items.Count; i++)
			{
				Tabs[i].Item = items[i];
				Tabs[i].IsActive = ReferenceEquals(items[i], front);
				Tabs[i].KeepsGroup = items.Count(other => other.Title == items[i].Title) > 1;
			}
			if (!HasTabs) HasMoreTabs = false; // no strip is laid out to say so
			Panel?.InvalidateMeasure(); // which is in front can change who has a place, and no size changes with it
		}

		/// <summary>The strip goes: it keeps no item in memory.</summary>
		public void LetGo()
		{
			while (Tabs.Count > 0) RemoveLast();
		}

		private void RemoveLast()
		{
			// First: its element's bindings listen to these tabs for as long as they are there, and would keep the item in memory.
			Tabs[^1].Item = null;
			Tabs.RemoveAt(Tabs.Count - 1);
		}

		public static void BringToFront(DockItem item)
		{
			item.Layout.BringToFront(item);
			item.Layout.Use(item);
		}

		/// <summary>An item's tab is being dragged and the pointer is here in the strip: moves it there, in front.</summary>
		public void DragTo(DockItem item, double x)
		{
			BringToFront(item);
			Panel?.UpdateLayout(); // the places must be those of the order now
			var dragged = Tabs.ToList().FindIndex(t => ReferenceEquals(t.Item, item));
			if (dragged < 0) return;
			var place = DockTabOrder.PlaceAt(Tabs.Select(t => t.Rect.Width).ToList(), dragged, x);
			if (place != dragged && Tabs[place].Item is { } there) item.Layout.MoveTab(item, there);
		}
	}
}
