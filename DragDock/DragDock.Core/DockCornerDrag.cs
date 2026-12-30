using System;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// One drag of a section's corner, from the press to the release. Made by <see cref="DockTree.BeginCornerDrag"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// ONLY THIS SECTION CHANGES. Dragged inward it gives up room, which stays OPEN (<see cref="DockTabs.IsRoom"/>) for any item. Dragged
	/// outward it takes open room back, and stops where that ends. The corner across from it holds still.
	/// </para>
	/// <para>
	/// EVERY MOVE COUNTS FROM THE START of the drag, so going back undoes it exactly.
	/// </para>
	/// </remarks>
	public sealed class DockCornerDrag
	{
		private readonly DockTree _tree;
		private readonly string _itemId;
		private readonly bool _isRight, _isBottom;
		private readonly double _width, _height;
		private readonly DockMetrics _metrics;
		private readonly DockNodeState _start;

		internal DockCornerDrag(DockTree tree, string itemId, bool isRight, bool isBottom, double width, double height, DockMetrics metrics)
		{
			(_tree, _itemId, _isRight, _isBottom, _width, _height, _metrics) = (tree, itemId, isRight, isBottom, width, height, metrics);
			_start = tree.Save()!;
		}

		/// <summary>Moves the corner. Arrange the tree again to see the result.</summary>
		/// <param name="right">How far right the pointer is from where the drag began.</param>
		/// <param name="down">How far down.</param>
		public void MoveTo(double right, double down)
		{
			_tree.PutBack(_start);
			Trade(isRow: true, _isRight, _isRight ? -right : right);
			Trade(isRow: false, _isBottom, _isBottom ? -down : down);
			_tree.RaiseChanged();
		}

		/// <summary>Puts everything back as it was when the drag began.</summary>
		public void Cancel() => MoveTo(0, 0);

		/// <summary>The drag is over.</summary>
		public void End()
		{
			_tree.TidyUp();
			_tree.RaiseChanged();
		}

		// One side of the section moves this far inward (or outward, below 0), against the open room there.
		private void Trade(bool isRow, bool isAfter, double inward)
		{
			if (inward == 0 || _tree.TabsOf(_itemId) is not { } tabs) return;
			var block = _tree.BlockOf(tabs, isRow);
			var before = Arranged();
			double LengthOf(DockNode part) => isRow ? before.Places[part].Width : before.Places[part].Height;
			var length = LengthOf(block);
			var gap = _metrics.LineThickness;
			var room = _tree.RoomBeside(block, isRow, isAfter);
			double left; // of the room
			if (inward > 0)
			{
				var given = Math.Min(inward, Math.Max(0, length - DockArranger.Least(_tree, block, isRow, _metrics)));
				if (room is not null)
				{
					left = LengthOf(room) + given;
				}
				else
				{
					left = given - gap;
					if (left < DockTree.LeastRoom) return;
					room = _tree.OpenRoomBeside(block, isRow, isAfter);
				}
				length -= given;
			}
			else
			{
				if (room is null) return;
				var all = LengthOf(room);
				left = all + inward;
				if (left >= DockTree.LeastRoom)
				{
					length -= inward;
				}
				else
				{
					length += all + gap;
					_tree.TakeOutRoom(room);
				}
			}

			if (block.Parent is not { } split || !Arranged().Strips.TryGetValue(split, out var strip)) return;
			_tree.SetLengths(split, strip.Parts, strip.Parts.Select(p => p == block ? length : p == room ? left : LengthOf(p)).ToArray(), strip.Leasts);
		}

		private DockArrangement Arranged() => _tree.Arrange(_width, _height, _metrics);
	}
}
