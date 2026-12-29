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
	/// EVERY MOVE COUNTS FROM THE START of the drag, so going back undoes it exactly, whatever was squeezed on the way.
	/// </para>
	/// </remarks>
	public sealed class DockLineDrag
	{
		private readonly DockTree _tree;
		private readonly DockStrip _strip;
		private readonly int _before;
		private readonly double[] _shares;
		private readonly bool[] _shut;
		private readonly bool[] _small;
		// The parts whose room the background has for now, with their shares.
		private readonly List<(DockNode Part, double Share)> _absent;

		internal DockLineDrag(DockTree tree, DockLine line)
		{
			_tree = tree;
			_strip = line.Strip;
			_before = line.Before;
			_shares = _strip.Parts.Select(p => p.Share).ToArray();
			_absent = tree.AbsentIn(_strip.Split).Select(p => (p, p.Share)).ToList();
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
			if (distance != 0)
			{
				if (_strip.Split.IsRow) MoveInRow(distance);
				else MoveInStack(distance);
			}
			_tree.RaiseChanged();
		}

		/// <summary>Puts everything back as it was when the drag began, as Esc does.</summary>
		public void Cancel() => MoveTo(0);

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
			if (distance > 0) lengths[_before] += Take(lengths, after, distance);
			else lengths[_before + 1] += Take(lengths, before, -distance);
			Keep(lengths);
		}

		private void MoveInStack(double distance)
		{
			var lengths = (double[])_strip.Lengths.Clone();
			var title = _strip.TitleHeight;
			var openAfter = Enumerable.Range(_before + 1, lengths.Length - _before - 1).Where(i => !_shut[i]).ToList();
			// The last part, if this is the line above it. It has none of its own.
			int? last = _before + 1 == lengths.Length - 1 && _strip.Parts[_before + 1] is DockTabs and not DockBackground ? _before + 1 : null;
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
			if (_strip.Parts[part] is DockTabs tabs and not DockBackground) tabs.IsSmall = !tabs.IsShut && lengths[part] < _strip.Leasts[part] - 1e-6;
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

		// Lengths back to shares. The open parts split between them the shares they had together, so parts that do not show now (or
		// are shut) keep theirs in proportion.
		private void Keep(double[] lengths)
		{
			var open = Enumerable.Range(0, lengths.Length).Where(i => !_tree.IsShutIn(_strip.Split, _strip.Parts[i])).ToList();
			// A compact part that is as thin as it gets stays so in a window of any size: it takes its least, and no share of the rest.
			foreach (var i in open)
			{
				if (_tree.CompactOf(_strip.Parts[i])?.GetsThin(_strip.Split.IsRow) == true && lengths[i] <= _strip.Leasts[i] + 0.01) lengths[i] = 0;
			}
			var length = open.Sum(i => lengths[i]);
			if (length <= 0) return;
			var shares = open.Sum(i => _tree.ShareNow(_strip.Split, _strip.Parts[i]));
			foreach (var i in open)
			{
				var part = _strip.Parts[i];
				var lent = _tree.ShareNow(_strip.Split, part) - part.Share;
				var share = Math.Max(lengths[i] / length, DockTree.LeastShare) * shares;
				if (lent > share / 2)
				{
					// Dragged down to less than the absent ones had: they come back smaller.
					foreach (var (absent, was) in _absent) absent.Share = was * share / 2 / lent;
					lent = share / 2;
				}
				part.Share = share - lent;
			}
		}

		private void SetShut(int part, bool isShut)
		{
			if (_strip.Parts[part] is DockTabs tabs) tabs.IsShut = isShut;
		}

		private void Restore()
		{
			foreach (var (part, share) in _absent) part.Share = share;
			for (int i = 0; i < _shares.Length; i++)
			{
				_strip.Parts[i].Share = _shares[i];
				if (_strip.Split.IsRow || _strip.Parts[i] is not DockTabs tabs) continue;
				(tabs.IsShut, tabs.IsSmall) = (_shut[i], _small[i]);
			}
		}
	}
}
