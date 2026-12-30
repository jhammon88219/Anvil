using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// One drag of a <see cref="DockLine"/>, from the press to the release. Made by <see cref="DockTree.BeginDrag"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// THE RULES: the part before the line grows by what the ones after it give up, the nearest first, each down to its least
	/// size. Dragged the other way it shrinks, and the first open part after it takes the room; in a row the ones before it give
	/// next. In a stack the part before the line can be dragged to any height, and SHUTS only once it is dragged all the way down to
	/// its title row. It opens again the same way.
	/// </para>
	/// <para>
	/// THE LAST PART OF A STACK has no line under it, so the one above it does the same for it, once everything else has given.
	/// A line shuts no other part.
	/// </para>
	/// <para>
	/// A COMPACT PART (<see cref="DockItem.Compact"/>) stops at its thickness and never shuts. Dragged down to it, it stays that thin when the
	/// window's size changes.
	/// </para>
	/// <para>
	/// OPEN ROOM (<see cref="DockTabs.IsRoom"/>) touching the line, also inside a part, gives and takes before anything else does: the line trades it with the part
	/// across it, no other part changes, and the drag stops where the room ends. A room left with nothing is gone at the <see cref="End"/>.
	/// </para>
	/// <para>
	/// EVERY MOVE COUNTS FROM THE START of the drag, so going back undoes it exactly, whatever was squeezed on the way.
	/// </para>
	/// </remarks>
	public sealed class DockLineDrag
	{
		private readonly DockTree _tree;
		private readonly DockStrip _strip;
		private readonly int _before;
		private readonly List<(DockNode Part, double Share)> _shares;
		private readonly bool[] _shut;
		private readonly bool[] _small;
		private readonly IReadOnlyDictionary<DockSplitNode, DockStrip> _strips;
		// The open room touching the line on each side. Null = none does.
		private readonly double? _roomBefore;
		private readonly double? _roomAfter;
		// The rooms the drag has left with nothing.
		private readonly List<DockTabs> _used = new();

		internal DockLineDrag(DockTree tree, DockLine line)
		{
			_tree = tree;
			_strip = line.Strip;
			_before = line.Before;
			_shares = tree.AllParts().Select(p => (p, p.Share)).ToList();
			_strips = line.Strips;
			_roomBefore = RoomIn(_strip.Parts[_before], _strip.Lengths[_before], atEnd: true);
			_roomAfter = RoomIn(_strip.Parts[_before + 1], _strip.Lengths[_before + 1], atEnd: false);
			_shut = _strip.Parts.Select(p => tree.IsShutIn(_strip.Split, p)).ToArray();
			_small = _strip.Parts.Select(p => p is DockTabs { IsSmall: true }).ToArray();
		}

		/// <summary>Moves the line. Arrange the tree again to see the result.</summary>
		/// <param name="distance">How far the pointer is from where the drag began: right or down is positive.</param>
		/// <param name="snaps">Whether the line is held at the sizes in <see cref="DockSnaps"/> when it comes near one.</param>
		public void MoveTo(double distance, bool snaps = true)
		{
			Restore();
			if (snaps && distance != 0) distance = Snapped(distance);
			distance = WithinRoom(distance, snaps);
			if (distance != 0)
			{
				if (_strip.Split.IsRow) MoveInRow(distance);
				else MoveInStack(distance);
			}
			_tree.RaiseChanged();
		}

		/// <summary>Puts everything back as it was when the drag began, as Esc does.</summary>
		public void Cancel() => MoveTo(0);

		/// <summary>The drag is over: takes out the open rooms it left with nothing.</summary>
		public void End()
		{
			if (_used.Count == 0) return;
			_tree.DropRooms(_used);
			_used.Clear();
		}

		private bool TradesRoom => _roomBefore is not null || _roomAfter is not null;

		// No further than the open room on the side that gets smaller. What would be left of one too small to use goes too.
		private double WithinRoom(double distance, bool snaps)
		{
			if ((distance > 0 ? _roomAfter : _roomBefore) is not { } room) return distance;
			var length = Math.Abs(distance);
			return Math.Sign(distance) * (length > room || snaps && room - length < DockTree.LeastRoom ? room : length);
		}

		// The open room at one end of a part, along the way the line moves. Null = something else is there.
		private double? RoomIn(DockNode part, double length, bool atEnd)
		{
			if (_tree.IsOpenRoom(part)) return length;
			if (part is not DockSplitNode split) return null;
			var parts = _tree.ShownParts(split);
			if (parts.Count == 1) return RoomIn(parts[0], length, atEnd);
			if (split.IsRow != _strip.Split.IsRow) return parts.Min(p => RoomIn(p, length, atEnd)); // Min leaves out null
			var at = atEnd ? parts.Count - 1 : 0;
			return RoomIn(parts[at], _strips[split].Lengths[at], atEnd);
		}

		// Inside a part that has another length now, only the open room at the line gives or takes, so what is beside it keeps its size.
		private void Hold(DockNode part, double was, double now, bool atEnd)
		{
			if (RoomIn(part, was, atEnd) is null) return;
			if (_tree.IsOpenRoom(part))
			{
				if (now < 0.5) _used.Add((DockTabs)part);
				return;
			}
			var split = (DockSplitNode)part;
			var parts = _tree.ShownParts(split);
			if (parts.Count == 1 || split.IsRow != _strip.Split.IsRow)
			{
				foreach (var inner in parts) Hold(inner, was, now, atEnd);
				return;
			}
			var strip = _strips[split];
			var at = atEnd ? parts.Count - 1 : 0;
			var lengths = (double[])strip.Lengths.Clone();
			lengths[at] = Math.Max(0, lengths[at] + now - was);
			_tree.SetLengths(split, parts, lengths, strip.Leasts);
			Hold(parts[at], strip.Lengths[at], lengths[at], atEnd);
		}

		// The distance that gives the part on either side of the line the nearest of its own sizes, if one is near enough.
		private double Snapped(double distance)
		{
			var (nearest, off) = (distance, double.PositiveInfinity);
			Try(_before, 1);
			if (!_shut[_before + 1]) Try(_before + 1, -1);
			return nearest;

			// way: 1 = the part grows as the line moves on, -1 = it shrinks.
			void Try(int part, int way)
			{
				var length = _strip.Lengths[part];
				// Down to its title row it shuts, whatever size is near.
				var canShut = CanShut(part);
				if (canShut && length + way * distance <= _strip.TitleHeight) return;
				foreach (var snaps in _tree.SnapsIn(_strip.Parts[part]))
				{
					foreach (var size in _strip.Split.IsRow ? snaps.Widths : snaps.Heights)
					{
						var to = size.In(_strip.Window);
						if (!double.IsFinite(to) || to <= (canShut ? _strip.TitleHeight : 0)) continue;
						var at = way * (to - length);
						if (Math.Abs(at - distance) > snaps.Distance || Math.Abs(at - distance) >= off) continue;
						(nearest, off) = (at, Math.Abs(at - distance));
					}
				}
			}
		}

		private void MoveInRow(double distance)
		{
			var lengths = (double[])_strip.Lengths.Clone();
			var after = Enumerable.Range(_before + 1, lengths.Length - _before - 1);
			var before = Enumerable.Range(0, _before + 1).Reverse();
			if (TradesRoom) (after, before) = ([_before + 1], [_before]);
			if (distance > 0) lengths[_before] += Take(lengths, after, distance);
			else lengths[_before + 1] += Take(lengths, before, -distance);
			Keep(lengths);
		}

		private void MoveInStack(double distance)
		{
			var lengths = (double[])_strip.Lengths.Clone();
			var title = _strip.TitleHeight;
			var openAfter = Enumerable.Range(_before + 1, lengths.Length - _before - 1).Where(i => !_shut[i]).ToList();
			if (TradesRoom) openAfter.RemoveAll(i => i != _before + 1);
			// The last part, if this is the line above it. It has none of its own.
			int? last = _before + 1 == lengths.Length - 1 && _strip.Parts[_before + 1] is DockTabs and not DockBackground && !_tree.IsOpenRoom(_strip.Parts[_before + 1]) ? _before + 1 : null;
			var wanted = lengths[_before] + distance;

			// Only tabs have a title row to go down to. The center, a part that is itself split, a compact one and one with a least size of
			// its own stop at their least.
			bool canShut = CanShut(_before);
			bool shuts = canShut && wanted <= title;
			SetShut(_before, shuts);
			if (shuts)
			{
				Give(lengths, openAfter, last, lengths[_before] - title);
				lengths[_before] = title;
			}
			else
			{
				var floor = canShut ? title : Math.Min(_strip.Floors[_before], lengths[_before]);
				var change = Math.Max(wanted, floor) - lengths[_before];
				if (change > 0)
				{
					var taken = Take(lengths, openAfter, change);
					if (last is { } l && !_shut[l]) taken += TakeFromLast(lengths, l, change - taken);
					lengths[_before] += taken;
				}
				else if (Give(lengths, openAfter, last, -change))
				{
					lengths[_before] += change;
				}
			}
			SetSmall(_before, lengths);
			if (last is { } under) SetSmall(under, lengths);
			Keep(lengths);
		}

		// The first open part after the line gets this much more. With only the last one there, and it shut, that opens. False = none
		// can take it.
		private bool Give(double[] lengths, List<int> openAfter, int? last, double room)
		{
			if (room <= 0) return false;
			int to;
			if (openAfter.Count > 0) to = openAfter[0];
			else if (last is { } l) SetShut(to = l, false);
			else return false;
			lengths[to] += room;
			return true;
		}

		// The last part goes under its least too, and shuts once only its title row is left. Returns how much there was.
		private double TakeFromLast(double[] lengths, int last, double wanted)
		{
			var give = Math.Clamp(wanted, 0, Math.Max(0, lengths[last] - _strip.Floors[last]));
			lengths[last] -= give;
			if (give > 0 && CanShut(last) && lengths[last] <= _strip.TitleHeight) SetShut(last, true);
			return give;
		}

		private bool CanShut(int part) => _tree.CanShutIn(_strip.Split, _strip.Parts[part]);

		// Under the least height because the user put it there. A shut one opens at its least again, so that it can be seen.
		private void SetSmall(int part, double[] lengths)
		{
			if (_strip.Parts[part] is DockTabs tabs and not DockBackground && !_tree.IsOpenRoom(tabs)) tabs.IsSmall = !tabs.IsShut && lengths[part] < _strip.Leasts[part] - 1e-6;
		}

		// Takes up to this much from these parts, in order, none under its least. Returns how much there was.
		private double Take(double[] lengths, IEnumerable<int> from, double wanted)
		{
			double taken = 0;
			foreach (var i in from)
			{
				if (_shut[i] && i != _before) continue;
				var give = Math.Min(wanted - taken, Math.Max(0, lengths[i] - _strip.Leasts[i]));
				lengths[i] -= give;
				taken += give;
			}
			return taken;
		}

		private void Keep(double[] lengths)
		{
			var now = (double[])lengths.Clone();
			_tree.SetLengths(_strip.Split, _strip.Parts, lengths, _strip.Leasts);
			Hold(_strip.Parts[_before], _strip.Lengths[_before], now[_before], atEnd: true);
			Hold(_strip.Parts[_before + 1], _strip.Lengths[_before + 1], now[_before + 1], atEnd: false);
		}

		private void SetShut(int part, bool isShut)
		{
			if (_strip.Parts[part] is DockTabs tabs) tabs.IsShut = isShut;
		}

		private void Restore()
		{
			_used.Clear();
			foreach (var (part, share) in _shares) part.Share = share;
			for (int i = 0; i < _strip.Parts.Count; i++)
			{
				if (_strip.Split.IsRow || _strip.Parts[i] is not DockTabs tabs) continue;
				(tabs.IsShut, tabs.IsSmall) = (_shut[i], _small[i]);
			}
		}
	}
}
