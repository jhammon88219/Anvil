using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>A place in the window, in the app's own units.</summary>
	public readonly record struct DockRect(double X, double Y, double Width, double Height);

	/// <summary>The sizes an app picks for its docked items, in the units it gives <see cref="DockTree.Arrange"/>.</summary>
	/// <param name="LeastWidth">The narrowest an item may be.</param>
	/// <param name="LeastHeight">The lowest an open item gets by itself, with its title row. The user can drag it lower.</param>
	/// <param name="TitleHeight">The title row: all that shows of a shut item.</param>
	/// <param name="LineThickness">The gap between two parts, where the line to drag is.</param>
	/// <param name="BackgroundLeastWidth">The narrowest the background may be.</param>
	/// <param name="BackgroundLeastHeight">The lowest the background may be.</param>
	public sealed record DockMetrics(double LeastWidth, double LeastHeight, double TitleHeight, double LineThickness,
		double BackgroundLeastWidth = 0, double BackgroundLeastHeight = 0);

	/// <summary>One set of tabs that shows, and where.</summary>
	/// <param name="Tabs">The part of the tree it is.</param>
	/// <param name="Rect">Its place, title row included.</param>
	/// <param name="ItemIds">The items that show, in tab order. One = no tabs needed.</param>
	/// <param name="ActiveId">The one in front.</param>
	/// <param name="IsShut">Only its title row shows.</param>
	public sealed record DockCell(DockTabs Tabs, DockRect Rect, IReadOnlyList<string> ItemIds, string ActiveId, bool IsShut);

	/// <summary>The line between two parts, which the user drags to resize them (<see cref="DockTree.BeginDrag"/>).</summary>
	public sealed class DockLine
	{
		internal DockLine(DockStrip strip, int before, DockRect rect)
		{
			Strip = strip;
			Before = before;
			Rect = rect;
		}

		/// <summary>Its place, in the gap between the two.</summary>
		public DockRect Rect { get; }

		/// <summary>True = it stands upright between two parts side by side, and drags left and right.</summary>
		public bool IsUpright => Strip.Split.IsRow;

		internal DockStrip Strip { get; }

		// The part before the line, by its place among the ones that show.
		internal int Before { get; }
	}

	/// <summary>Where everything goes in a window of one size: what <see cref="DockTree.Arrange"/> works out.</summary>
	/// <param name="Cells">Every set of tabs that shows.</param>
	/// <param name="Lines">Every line between two parts.</param>
	/// <param name="Background">What is left for the background, or null if the tree has none.</param>
	public sealed record DockArrangement(IReadOnlyList<DockCell> Cells, IReadOnlyList<DockLine> Lines, DockRect? Background);

	/// <summary>The parts of one split that show, with their lengths along it: widths in a row, heights in a stack. The leasts are the
	/// app's, also for a part the user dragged lower. Window is the whole window's length the same way.</summary>
	internal sealed record DockStrip(DockSplitNode Split, List<DockNode> Parts, double[] Lengths, double[] Leasts, double TitleHeight, double Window)
	{
		/// <summary>True if the part is shut to its title row.</summary>
		public static bool IsShut(DockSplitNode split, DockNode part) => !split.IsRow && part is DockTabs { IsShut: true };
	}

	/// <summary>Turns shares into places.</summary>
	/// <remarks>
	/// A shut part takes its title row and the open ones share the rest. One that would come out under its least size gets that, and
	/// the others share what remains. One the user dragged lower only keeps its title row. If the least sizes do not fit together, every part gives way in proportion, so nothing is ever
	/// pushed out of the window. With every part of a stack shut, the room under them stays empty.
	/// </remarks>
	internal static class DockArranger
	{
		public static DockArrangement Arrange(DockTree tree, DockRect room, DockMetrics metrics)
		{
			var cells = new List<DockCell>();
			var lines = new List<DockLine>();
			DockRect? background = null;
			if (tree.Root is { } root && tree.Shows(root)) Place(root, room);
			return new DockArrangement(cells, lines, background);

			void Place(DockNode node, DockRect at)
			{
				switch (node)
				{
					case DockTabs tabs:
						cells.Add(new DockCell(tabs, at, tree.ShownIn(tabs).ToList(), tree.ActiveIn(tabs)!, tree.IsShutNow(tabs)));
						break;
					case DockBackground:
						background = at;
						break;
					case DockSplitNode split:
						PlaceParts(split, at);
						break;
				}
			}

			void PlaceParts(DockSplitNode split, DockRect at)
			{
				var parts = tree.ShownParts(split);
				if (parts.Count == 1)
				{
					Place(parts[0], at);
					return;
				}
				var gap = metrics.LineThickness;
				var length = split.IsRow ? at.Width : at.Height;
				var leasts = parts.Select(p => Least(tree, p, split.IsRow, metrics)).ToArray();
				var floors = parts.Select((p, i) => IsSmall(split, p) ? metrics.TitleHeight : leasts[i]).ToArray();
				var lengths = Share(split, parts, parts.Select(p => tree.ShareNow(split, p)).ToArray(), floors, Math.Max(0, length - gap * (parts.Count - 1)), metrics.TitleHeight);
				var strip = new DockStrip(split, parts, lengths, leasts, metrics.TitleHeight, split.IsRow ? room.Width : room.Height);
				var from = split.IsRow ? at.X : at.Y;
				for (int i = 0; i < parts.Count; i++)
				{
					Place(parts[i], Slice(from, lengths[i]));
					from += lengths[i];
					if (i < parts.Count - 1) lines.Add(new DockLine(strip, i, Slice(from, gap)));
					from += gap;
				}

				DockRect Slice(double start, double size) => split.IsRow
					? new DockRect(start, at.Y, size, at.Height)
					: new DockRect(at.X, start, at.Width, size);
			}
		}

		private static bool IsSmall(DockSplitNode split, DockNode part) => !split.IsRow && part is DockTabs { IsSmall: true };

		// The smallest a part may be, across (isWidth) or down: its own parts' together along a split, the largest of them across it.
		private static double Least(DockTree tree, DockNode node, bool isWidth, DockMetrics metrics)
		{
			if (node is DockBackground) return isWidth ? metrics.BackgroundLeastWidth : metrics.BackgroundLeastHeight;
			if (node is not DockSplitNode split) return isWidth ? metrics.LeastWidth : metrics.LeastHeight;
			var parts = tree.ShownParts(split);
			if (split.IsRow != isWidth) return parts.Max(p => Least(tree, p, isWidth, metrics));
			return parts.Sum(p => parts.Count > 1 && (DockStrip.IsShut(split, p) || IsSmall(split, p)) ? metrics.TitleHeight : Least(tree, p, isWidth, metrics))
				+ metrics.LineThickness * (parts.Count - 1);
		}

		private static double[] Share(DockSplitNode split, List<DockNode> parts, double[] shareOf, double[] leasts, double length, double titleHeight)
		{
			var lengths = new double[parts.Count];
			var open = new List<int>();
			for (int i = 0; i < parts.Count; i++)
			{
				if (DockStrip.IsShut(split, parts[i])) lengths[i] = titleHeight;
				else open.Add(i);
			}

			var needed = lengths.Sum() + open.Sum(i => leasts[i]);
			if (needed > length)
			{
				// Too small a window for the least sizes.
				for (int i = 0; i < parts.Count; i++) lengths[i] = (DockStrip.IsShut(split, parts[i]) ? titleHeight : leasts[i]) * length / needed;
				return lengths;
			}

			var left = length - lengths.Sum();
			while (open.Count > 0)
			{
				var shares = open.Sum(i => shareOf[i]);
				var small = open.Where(i => left * shareOf[i] / shares < leasts[i]).ToList();
				if (small.Count == 0)
				{
					foreach (var i in open) lengths[i] = left * shareOf[i] / shares;
					break;
				}
				foreach (var i in small)
				{
					lengths[i] = leasts[i];
					open.Remove(i);
				}
				left = length - lengths.Sum();
			}
			return lengths;
		}
	}
}
