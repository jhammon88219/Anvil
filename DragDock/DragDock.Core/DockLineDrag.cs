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
	/// next. In a stack the part before the line SHUTS to its title row once it is dragged under half its least height, and opens
	/// again the same way. Only its own line shuts a part.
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
		// The parts whose room the background has for now, with their shares.
		private readonly List<(DockNode Part, double Share)> _absent;

		internal DockLineDrag(DockTree tree, DockLine line)
		{
			_tree = tree;
			_strip = line.Strip;
			_before = line.Before;
			_shares = _strip.Parts.Select(p => p.Share).ToArray();
			_absent = tree.AbsentIn(_strip.Split).Select(p => (p, p.Share)).ToList();
			_shut = _strip.Parts.Select(p => DockStrip.IsShut(_strip.Split, p)).ToArray();
		}

		/// <summary>Moves the line. Arrange the tree again to see the result.</summary>
		/// <param name="distance">How far the pointer is from where the drag began: right or down is positive.</param>
		public void MoveTo(double distance)
		{
			Restore();
			if (distance != 0)
			{
				if (_strip.Split.IsRow) MoveInRow(distance);
				else MoveInStack(distance);
			}
			_tree.RaiseChanged();
		}

		/// <summary>Puts everything back as it was when the drag began, as Esc does.</summary>
		public void Cancel() => MoveTo(0);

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
			var least = _strip.Leasts[_before];
			var openAfter = Enumerable.Range(_before + 1, lengths.Length - _before - 1).Where(i => !_shut[i]).ToList();
			var wanted = lengths[_before] + distance;

			// Tabs shut once what shows under the title row would be less than half of its least. The background, or a part that is
			// itself split, has no title row to shut to.
			bool shuts = _strip.Parts[_before] is DockTabs && wanted - title < (least - title) / 2;
			SetShut(_before, shuts);
			if (shuts)
			{
				if (openAfter.Count > 0) lengths[openAfter[0]] += lengths[_before] - title;
				lengths[_before] = title;
			}
			else
			{
				var change = Math.Max(wanted, least) - lengths[_before];
				if (change > 0) lengths[_before] += Take(lengths, openAfter, change);
				else if (openAfter.Count > 0)
				{
					lengths[openAfter[0]] -= change;
					lengths[_before] += change;
				}
			}
			Keep(lengths);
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
			var open = Enumerable.Range(0, lengths.Length).Where(i => !DockStrip.IsShut(_strip.Split, _strip.Parts[i])).ToList();
			var length = open.Sum(i => lengths[i]);
			if (length <= 0) return;
			var shares = open.Sum(i => _tree.ShareNow(_strip.Split, _strip.Parts[i]));
			foreach (var i in open)
			{
				var part = _strip.Parts[i];
				var lent = _tree.ShareNow(_strip.Split, part) - part.Share;
				var share = Math.Max(lengths[i] / length, 1e-6) * shares;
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
				if (!_strip.Split.IsRow) SetShut(i, _shut[i]);
			}
		}
	}
}
