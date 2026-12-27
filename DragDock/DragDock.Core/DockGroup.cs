using System.Collections.Generic;

namespace DragDock
{
	/// <summary>What one move takes along: a single item, everything tabbed together, or all of a floating window. A section's title
	/// moves its tabs, a tab only its own item (Visual Studio's rule), a window's title bar all it holds. <see cref="DockLayout.GroupOf"/>,
	/// <see cref="Only"/> and <see cref="DockLayout.AllIn"/> make them.</summary>
	/// <param name="Items">The items, in tab order.</param>
	/// <param name="Front">The one in front, now and where they land.</param>
	public sealed record DockGroup(IReadOnlyList<DockItem> Items, DockItem Front)
	{
		/// <summary>How the items sit beside each other, which they keep where they land. Null = they are one set of tabs.</summary>
		public DockNodeState? Arrangement { get; init; }

		/// <summary>This item without the ones it is tabbed with.</summary>
		public static DockGroup Only(DockItem item) => new([item], item);
	}
}
