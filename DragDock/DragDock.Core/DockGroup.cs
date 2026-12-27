using System.Collections.Generic;

namespace DragDock
{
	/// <summary>What one move takes along: a single item, or everything tabbed together. A title moves its whole group, a tab only
	/// its own item (Visual Studio's rule). <see cref="DockLayout.GroupOf"/> makes the first, <see cref="Only"/> the second.</summary>
	/// <param name="Items">The items, in tab order.</param>
	/// <param name="Front">The one in front, now and where they land.</param>
	public sealed record DockGroup(IReadOnlyList<DockItem> Items, DockItem Front)
	{
		/// <summary>This item without the ones it is tabbed with.</summary>
		public static DockGroup Only(DockItem item) => new([item], item);
	}
}
