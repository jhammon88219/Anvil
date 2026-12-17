using System;
using System.Collections.Generic;

namespace Anvil.Models
{
	/// <summary>A rectangle on the map view, in its pixels (a pane, the card).</summary>
	public readonly record struct ScreenBox(double Left, double Top, double Right, double Bottom)
	{
		public bool Contains((double X, double Y) point) =>
			point.X >= Left && point.X <= Right && point.Y >= Top && point.Y <= Bottom;
	}

	/// <summary>
	/// The line from a map card the user dragged away to what the card is about: from the card's edge to the warning's outline,
	/// or to just short of a report's dot. Null where no line is wanted. Plain geometry in the map view's pixels; the map host
	/// asks for it each time the map or the card moves.
	/// </summary>
	public static class MapPopupLeader
	{
		/// <summary>
		/// The line to a warning. It heads for the clicked <paramref name="spot"/> and stops where it meets the outline, so it
		/// never covers the radar inside. A warning that was updated may no longer cover the spot: then the line goes to the
		/// nearest place on its outline. None while the card lies over the warning, or when there is no outline.
		/// </summary>
		/// <param name="rings">The outline's closed rings, holes included, the first point not repeated.</param>
		/// <param name="pane">The map pane the warning is clicked in: the line is cut off at its edge.</param>
		public static ((double X, double Y) From, (double X, double Y) To)? ToOutline(ScreenBox card, (double X, double Y) spot,
			IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings, ScreenBox pane)
		{
			var target = spot;
			if (!IsInside(spot, rings))
			{
				if (Nearest(Middle(card), rings) is not { } nearest) return null;
				target = nearest;
			}
			if (EdgeToward(card, target) is not { } from || IsInside(from, rings)) return null;
			return Cut(from, FirstCrossing(from, target, rings) ?? target, pane);
		}

		/// <summary>The line to a dot: it stops <paramref name="clearance"/> pixels short of its centre, outside the ring round
		/// it. None while the card lies over the dot or right beside it.</summary>
		public static ((double X, double Y) From, (double X, double Y) To)? ToPoint(ScreenBox card, (double X, double Y) spot,
			double clearance, ScreenBox pane)
		{
			if (EdgeToward(card, spot) is not { } from) return null;
			var dx = spot.X - from.X;
			var dy = spot.Y - from.Y;
			var length = Math.Sqrt(dx * dx + dy * dy);
			if (length <= clearance) return null;
			var part = 1 - clearance / length;
			return Cut(from, (from.X + dx * part, from.Y + dy * part), pane);
		}

		private static (double X, double Y) Middle(ScreenBox box) => ((box.Left + box.Right) / 2, (box.Top + box.Bottom) / 2);

		// Where a line from the card's middle to the target leaves the card; null when the target is under the card.
		private static (double X, double Y)? EdgeToward(ScreenBox card, (double X, double Y) target)
		{
			if (card.Contains(target)) return null;
			var middle = Middle(card);
			var dx = target.X - middle.X;
			var dy = target.Y - middle.Y;
			var across = dx == 0 ? double.PositiveInfinity : (card.Right - card.Left) / 2 / Math.Abs(dx);
			var down = dy == 0 ? double.PositiveInfinity : (card.Bottom - card.Top) / 2 / Math.Abs(dy);
			var part = Math.Min(across, down);
			return part < 1 ? (middle.X + dx * part, middle.Y + dy * part) : null;
		}

		// Counts the edges a line going right from the point crosses: an odd number means it is inside.
		private static bool IsInside((double X, double Y) point, IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings)
		{
			var inside = false;
			foreach (var (a, b) in Edges(rings))
			{
				if (a.Y > point.Y != b.Y > point.Y && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
					inside = !inside;
			}
			return inside;
		}

		private static (double X, double Y)? FirstCrossing((double X, double Y) from, (double X, double Y) to,
			IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings)
		{
			var dx = to.X - from.X;
			var dy = to.Y - from.Y;
			var first = double.PositiveInfinity;
			foreach (var (a, b) in Edges(rings))
			{
				var ex = b.X - a.X;
				var ey = b.Y - a.Y;
				var cross = dx * ey - dy * ex;
				if (cross == 0) continue; // side by side: they never meet
				var along = ((a.X - from.X) * ey - (a.Y - from.Y) * ex) / cross;
				var onEdge = ((a.X - from.X) * dy - (a.Y - from.Y) * dx) / cross;
				if (along >= 0 && along <= 1 && onEdge >= 0 && onEdge <= 1) first = Math.Min(first, along);
			}
			return first <= 1 ? (from.X + dx * first, from.Y + dy * first) : null;
		}

		private static (double X, double Y)? Nearest((double X, double Y) point, IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings)
		{
			(double X, double Y)? nearest = null;
			var least = double.PositiveInfinity;
			foreach (var (a, b) in Edges(rings))
			{
				var ex = b.X - a.X;
				var ey = b.Y - a.Y;
				var square = ex * ex + ey * ey;
				var part = square == 0 ? 0 : Math.Clamp(((point.X - a.X) * ex + (point.Y - a.Y) * ey) / square, 0, 1);
				var x = a.X + ex * part;
				var y = a.Y + ey * part;
				var distance = (x - point.X) * (x - point.X) + (y - point.Y) * (y - point.Y);
				if (distance >= least) continue;
				least = distance;
				nearest = (x, y);
			}
			return nearest;
		}

		// Every side of every ring, the closing one too.
		private static IEnumerable<((double X, double Y) A, (double X, double Y) B)> Edges(
			IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings)
		{
			foreach (var ring in rings)
			{
				for (var i = 0; i < ring.Count; i++)
					yield return (ring[i], ring[(i + 1) % ring.Count]);
			}
		}

		// A target past the pane's edge ends the line there, so it never runs into the pane beside it. The start is left alone:
		// the card may have been dropped over another pane. Null when the line never enters the pane.
		private static ((double X, double Y) From, (double X, double Y) To)? Cut((double X, double Y) from, (double X, double Y) to,
			ScreenBox pane)
		{
			if (pane.Contains(to)) return (from, to);
			var dx = to.X - from.X;
			var dy = to.Y - from.Y;
			double enter = 0, leave = 1;
			if (!Narrow(-dx, from.X - pane.Left) || !Narrow(dx, pane.Right - from.X)
				|| !Narrow(-dy, from.Y - pane.Top) || !Narrow(dy, pane.Bottom - from.Y)) return null;
			return (from, (from.X + dx * leave, from.Y + dy * leave));

			// One side of the pane: keeps the stretch of the line on its inner side.
			bool Narrow(double step, double room)
			{
				if (step == 0) return room >= 0;
				var at = room / step;
				if (step < 0) enter = Math.Max(enter, at);
				else leave = Math.Min(leave, at);
				return enter <= leave;
			}
		}
	}
}
