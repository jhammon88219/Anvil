namespace DragDock
{
	/// <summary>Which side of a target an item docks on. Center = as a tab with what is there.</summary>
	public enum DockSide
	{
		Left,
		Top,
		Right,
		Bottom,
		Center,
	}

	/// <summary>What an item can be docked against.</summary>
	public enum DockTargetKind
	{
		/// <summary>Another docked item, and whatever is tabbed with it.</summary>
		Item,

		/// <summary>The app's background (<see cref="DockBackground"/>).</summary>
		Background,

		/// <summary>The whole window, for a place along one of its edges.</summary>
		Window,

		/// <summary>An open room (<see cref="DockOpenRoom"/>).</summary>
		Room,
	}

	/// <summary>One place an item can be docked: what one arrow of a dock guide stands for.</summary>
	/// <param name="Kind">What it docks against.</param>
	/// <param name="ItemId">The item docked against. Empty for the other kinds.</param>
	/// <param name="Side">Which side. Center works on an item, an open room, and on the background while its center is open.</param>
	public readonly record struct DockTarget(DockTargetKind Kind, string ItemId, DockSide Side)
	{
		/// <summary>How much of the room of the item docked against it takes, as a part of 1. Null = half. Only for a side of an item
		/// or an open room.</summary>
		public double? Part { get; init; }

		/// <summary>Which open room: its <see cref="DockOpenRoom.Index"/>. Only for that kind.</summary>
		public int RoomIndex { get; init; }

		/// <summary>A side of a docked item, or its Center for a tab.</summary>
		public static DockTarget Item(string itemId, DockSide side) => new(DockTargetKind.Item, itemId, side);

		/// <summary>A side of the center, or its Center for a place in it (<see cref="DockTree.IsCenterOpen"/>).</summary>
		public static DockTarget Background(DockSide side) => new(DockTargetKind.Background, "", side);

		/// <summary>An open room: its Center fills it, a side takes half and leaves the rest open.</summary>
		public static DockTarget Room(int index, DockSide side) => new(DockTargetKind.Room, "", side) { RoomIndex = index };

		/// <summary>An edge of the window, along its whole length.</summary>
		public static DockTarget Window(DockSide side) => new(DockTargetKind.Window, "", side);
	}
}
