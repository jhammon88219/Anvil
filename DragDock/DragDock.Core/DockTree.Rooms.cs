using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	// OPEN ROOM: places with nothing in them, left by a section that was made smaller from its corner.
	public sealed partial class DockTree
	{
		/// <summary>The smallest an open room gets, each way, in the app's units. Less than this is no use, so the part beside it keeps it.</summary>
		internal const double LeastRoom = 12;

		/// <summary>True if it is an open room now: kept open, with nothing in it that shows, and the background is a section.</summary>
		internal bool IsOpenRoom(DockNode part) => part is DockTabs { IsRoom: true } room and not DockBackground && IsCenterOpen && !ShownIn(room).Any();

		// Which leaf of the tree it is. Counted among all of them, so that an item on the move, which may count as showing, changes no number.
		internal int IndexOf(DockTabs leaf) => Leaves(Root).ToList().IndexOf(leaf);

		private DockTabs? RoomAt(int index) => Leaves(Root).ElementAtOrDefault(index) as DockTabs;

		/// <summary>Every part there is, splits too.</summary>
		internal IEnumerable<DockNode> AllParts()
		{
			return Root is null ? [] : In(Root);

			static IEnumerable<DockNode> In(DockNode node) => node is DockSplitNode split ? split.ChildList.SelectMany(In).Prepend(node) : [node];
		}

		/// <summary>Starts dragging a corner of the section the item is in, in the window as it is arranged now. Null if it has no place or
		/// does not show, or the background is not a section, as only then is there open room.</summary>
		/// <param name="itemId">An item of the section.</param>
		/// <param name="isRight">A corner on the right, not the left.</param>
		/// <param name="isBottom">A corner at the bottom, not the top.</param>
		/// <param name="width">The window's, as given to <see cref="Arrange"/>.</param>
		/// <param name="height">The same.</param>
		/// <param name="metrics">The same.</param>
		public DockCornerDrag? BeginCornerDrag(string itemId, bool isRight, bool isBottom, double width, double height, DockMetrics metrics) =>
			IsCenterOpen && TabsOf(itemId) is { } tabs && ShownIn(tabs).Any() ? new(this, itemId, isRight, isBottom, width, height, metrics) : null;

		/// <summary>Gives the section the item is in all the open room beside it. No other section changes.</summary>
		/// <param name="itemId">An item of the section.</param>
		/// <param name="width">The window's, as given to <see cref="Arrange"/>.</param>
		/// <param name="height">The same.</param>
		/// <param name="metrics">The same.</param>
		/// <returns>False if there was none.</returns>
		public bool TakeRoomBeside(string itemId, double width, double height, DockMetrics metrics)
		{
			// Two corners dragged as far outward as they go, again while that helps: one room can lie behind another.
			var hasTaken = false;
			for (int left = CountRooms(), was = left + 1; left > 0 && left < was;)
			{
				foreach (var isAfter in new[] { true, false })
				{
					if (BeginCornerDrag(itemId, isAfter, isAfter, width, height, metrics) is not { } drag) return hasTaken;
					var far = isAfter ? width + height : -width - height;
					drag.MoveTo(far, far);
					drag.End();
				}
				(was, left) = (left, CountRooms());
				hasTaken |= left < was;
			}
			return hasTaken;

			int CountRooms() => Leaves(Root).Count(IsOpenRoom);
		}

		// The same by the shares alone, for a move that knows no window. The gaps' few px go to everything beside it.
		private void TakeRoomBeside(DockTabs tabs)
		{
			for (var goesOn = true; goesOn;)
			{
				goesOn = false;
				foreach (var (isRow, isAfter) in new[] { (true, true), (true, false), (false, true), (false, false) })
				{
					var block = BlockOf(tabs, isRow);
					if (RoomBeside(block, isRow, isAfter) is not { } room) continue;
					if (room.Ids.Count == 0) block.Share += room.Share;
					TakeOutRoom(room);
					goesOn = true;
				}
			}
		}

		/// <summary>What has the section's own size one way: the section, with the open rooms that lie along it the other way. Those are
		/// all that changes with it.</summary>
		internal DockNode BlockOf(DockNode part, bool isRow)
		{
			while (part.Parent is { } split)
			{
				var others = ShownParts(split).Where(p => p != part);
				if (split.IsRow == isRow ? others.Any() : !others.All(IsOpenRoom)) break;
				part = split;
			}
			return part;
		}

		/// <summary>The open room next to a part on this side, or null.</summary>
		internal DockTabs? RoomBeside(DockNode part, bool isRow, bool isAfter)
		{
			if (part.Parent is not { } split || split.IsRow != isRow) return null;
			var parts = ShownParts(split);
			return parts.ElementAtOrDefault(parts.IndexOf(part) + (isAfter ? 1 : -1)) is DockTabs beside && IsOpenRoom(beside) ? beside : null;
		}

		/// <summary>Opens a room beside a part, inside the room that one had.</summary>
		internal DockTabs OpenRoomBeside(DockNode part, bool isRow, bool isAfter)
		{
			var room = new DockTabs { IsRoom = true };
			PutBeside(part, room, (isRow, isAfter) switch
			{
				(true, true) => DockSide.Right,
				(true, false) => DockSide.Left,
				(false, true) => DockSide.Bottom,
				_ => DockSide.Top,
			}, 0.5, 0.5);
			return room;
		}

		/// <summary>Ends a room. Items that have their place in it, but do not show, keep it as they would anywhere. Not tidied.</summary>
		internal void TakeOutRoom(DockTabs room)
		{
			room.IsRoom = false;
			if (room.Ids.Count == 0) room.Parent?.ChildList.Remove(room);
		}

		internal void DropRooms(IEnumerable<DockTabs> rooms)
		{
			foreach (var room in rooms) TakeOutRoom(room);
			Tidy();
			Changed?.Invoke(this, EventArgs.Empty);
		}

		/// <summary>Puts back a <see cref="Save"/> of this tree just as it was. Raises nothing.</summary>
		internal void PutBack(DockNodeState state) => Root = Build(state, new(), new());

		internal void TidyUp() => Tidy();

		// Nothing in it and not kept open.
		private static bool IsNothing(DockNode node) => node is DockTabs { Ids.Count: 0, IsRoom: false } and not DockBackground;

		// Rooms side by side that no item has a place in are one.
		private static void JoinRooms(DockSplitNode split)
		{
			for (int i = split.ChildList.Count - 1; i > 0; i--)
			{
				if (!IsFree(split.ChildList[i]) || !IsFree(split.ChildList[i - 1])) continue;
				split.ChildList[i - 1].Share += split.ChildList[i].Share;
				split.ChildList.RemoveAt(i);
			}

			static bool IsFree(DockNode node) => node is DockTabs { Ids.Count: 0, IsRoom: true };
		}

		/// <summary>Lengths back to shares, for the parts of a split that show. The open ones split between them the shares they had
		/// together, so parts that do not show now (or are shut) keep theirs in proportion.</summary>
		internal void SetLengths(DockSplitNode split, IReadOnlyList<DockNode> parts, double[] lengths, double[] leasts)
		{
			var open = Enumerable.Range(0, lengths.Length).Where(i => !IsShutIn(split, parts[i])).ToList();
			// A compact part that is as thin as it gets stays so in a window of any size: it takes its least, and no share of the rest.
			foreach (var i in open)
			{
				if (CompactOf(parts[i])?.GetsThin(split.IsRow) == true && lengths[i] <= leasts[i] + 0.01) lengths[i] = 0;
			}
			var length = open.Sum(i => lengths[i]);
			if (length <= 0) return;
			var shares = open.Sum(i => ShareNow(split, parts[i]));
			foreach (var i in open)
			{
				var part = parts[i];
				var lent = ShareNow(split, part) - part.Share;
				var share = Math.Max(lengths[i] / length, LeastShare) * shares;
				if (lent > share / 2)
				{
					// Dragged down to less than the absent ones had: they come back smaller.
					foreach (var absent in AbsentIn(split)) absent.Share *= share / 2 / lent;
					lent = share / 2;
				}
				part.Share = share - lent;
			}
		}
	}
}
