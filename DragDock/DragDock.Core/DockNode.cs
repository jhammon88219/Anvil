using System.Collections.Generic;

namespace DragDock
{
	/// <summary>One part of a <see cref="DockTree"/>: a split, a set of tabs, or the background. Only the tree changes them.</summary>
	public abstract class DockNode
	{
		/// <summary>The split it is in, or null for the tree's root.</summary>
		public DockSplitNode? Parent { get; internal set; }

		/// <summary>How much of its split it takes, against the shares of the others that show. Only the proportions matter: 1 and 3
		/// are a quarter and three quarters.</summary>
		public double Share { get; internal set; } = 1;
	}

	/// <summary>A place cut into parts, side by side or one above the other.</summary>
	public sealed class DockSplitNode : DockNode
	{
		internal DockSplitNode(bool isRow) => IsRow = isRow;

		/// <summary>True = side by side, left to right. False = one above the other.</summary>
		public bool IsRow { get; }

		/// <summary>The parts, in order.</summary>
		public IReadOnlyList<DockNode> Children => ChildList;

		internal List<DockNode> ChildList { get; } = new();

		/// <summary>While an arrangement is put back: the room of the parts it left out (<see cref="DockNodeState.LeftOutShare"/>) that no
		/// item has taken yet. 0 at any other time.</summary>
		internal double LeftOut { get; set; }

		internal void Insert(int index, DockNode child)
		{
			child.Parent = this;
			ChildList.Insert(index, child);
		}
	}

	/// <summary>One or more items in the same place, one showing at a time. A single item is a set of one, with no tabs to show.</summary>
	public class DockTabs : DockNode
	{
		internal DockTabs()
		{
		}

		/// <summary>The items' ids, in tab order. Items that are floating, hidden or unavailable keep their place here.</summary>
		public IReadOnlyList<string> ItemIds => Ids;

		internal List<string> Ids { get; } = new();

		/// <summary>The tab the user picked. If that item does not show, the first one that does stands in for it.</summary>
		public string ActiveId { get; internal set; } = "";

		/// <summary>Shut to its title row. Only counts in a stack (a split that is not a row).</summary>
		public bool IsShut { get; internal set; }

		/// <summary>The user dragged it under the least height, so that no longer holds for it: it may be as low as its title row. Only
		/// counts in a stack.</summary>
		public bool IsSmall { get; internal set; }

		/// <summary>This place was opened by making the section beside it smaller (<see cref="DockCornerDrag"/>). While none of its items
		/// shows it is OPEN: it keeps its room, with nothing in it, until the user puts an item in it or pulls a neighbor over it. Only while
		/// the app's background is a section (<see cref="DockTree.IsCenterOpen"/>).</summary>
		public bool IsRoom { get; internal set; }
	}

	/// <summary>The center: the part of the window the others are docked around, and it is always there. The app's own background shows
	/// in it (a map, a document).</summary>
	/// <remarks>
	/// While the app's background is a section instead (<see cref="DockLayout.BackgroundItem"/> is docked) the center is OPEN: it holds
	/// items like any set of tabs, or none. While the background is the background, its items keep their places here and WAIT
	/// (<see cref="DockTree.IsWaiting"/>). It never shuts to a title row.
	/// </remarks>
	public sealed class DockBackground : DockTabs
	{
		internal DockBackground()
		{
		}
	}
}
