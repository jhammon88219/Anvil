using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>A place in the window, in the app's own units.</summary>
	public readonly record struct DockRect(double X, double Y, double Width, double Height);

	/// <summary>The smallest one item gets by its own rule (<see cref="DockItem.Least"/>), title row included.</summary>
	public readonly record struct DockLeast(double Width, double Height);

	/// <summary>The sizes an app picks for its docked items, in the units it gives <see cref="DockTree.Arrange"/>.</summary>
	/// <param name="LeastWidth">The narrowest an item may be.</param>
	/// <param name="LeastHeight">The lowest an open item gets by itself, with its title row. The user can drag it lower.</param>
	/// <param name="TitleHeight">The title row: all that shows of a shut item.</param>
	/// <param name="LineThickness">The gap between two parts, where the line to drag is.</param>
	/// <param name="BackgroundLeastWidth">The narrowest the background may be.</param>
	/// <param name="BackgroundLeastHeight">The lowest the background may be.</param>
	public sealed record DockMetrics(double LeastWidth, double LeastHeight, double TitleHeight, double LineThickness,
		double BackgroundLeastWidth = 0, double BackgroundLeastHeight = 0)
	{
		/// <summary>What the tabs of a part with several items take of its height.</summary>
		public double TabsHeight { get; init; }
	}

	/// <summary>One set of tabs that shows, and where.</summary>
	/// <param name="Tabs">The part of the tree it is.</param>
	/// <param name="Rect">Its place, title row included.</param>
	/// <param name="ItemIds">The items that show, in tab order. One = no tabs needed.</param>
	/// <param name="ActiveId">The one in front.</param>
	/// <param name="IsShut">Only its title row shows.</param>
	public sealed record DockCell(DockTabs Tabs, DockRect Rect, IReadOnlyList<string> ItemIds, string ActiveId, bool IsShut)
	{
		/// <summary>The form the item in front takes at this size (<see cref="DockItem.Compact"/>).</summary>
		public DockShape Shape { get; init; }

		/// <summary>It is in the center (<see cref="DockBackground"/>), which is always a Section and has its tabs on top.</summary>
		public bool IsCenter => Tabs is DockBackground;
	}

	/// <summary>A place with nothing in it that is kept open (<see cref="DockTabs.IsRoom"/>): room for any item.</summary>
	/// <param name="Rect">Where it is.</param>
	/// <param name="Index">Which one, for <see cref="DockTarget.Room"/>. Good until the tree changes.</param>
	public sealed record DockOpenRoom(DockRect Rect, int Index);

	/// <summary>The line between two parts, which the user drags to resize them (<see cref="DockTree.BeginDrag"/>).</summary>
	public sealed class DockLine
	{
		internal DockLine(DockStrip strip, int before, DockRect rect, IReadOnlyDictionary<DockSplitNode, DockStrip> strips)
		{
			Strips = strips;
			Strip = strip;
			Before = before;
			Rect = rect;
		}

		/// <summary>Its place, in the gap between the two.</summary>
		public DockRect Rect { get; }

		/// <summary>True = it stands upright between two parts side by side, and drags left and right.</summary>
		public bool IsUpright => Strip.Split.IsRow;

		internal DockStrip Strip { get; }

		// Every strip of the arrangement it is in.
		internal IReadOnlyDictionary<DockSplitNode, DockStrip> Strips { get; }

		// The part before the line, by its place among the ones that show.
		internal int Before { get; }
	}

	/// <summary>Where everything goes in a window of one size: what <see cref="DockTree.Arrange"/> works out.</summary>
	/// <param name="Cells">Every set of tabs that shows.</param>
	/// <param name="Lines">Every line between two parts.</param>
	/// <param name="Background">What is left for the background, or null if the tree has none, or the background is a section now.</param>
	public sealed record DockArrangement(IReadOnlyList<DockCell> Cells, IReadOnlyList<DockLine> Lines, DockRect? Background)
	{
		/// <summary>The center, while it is open with nothing in it (<see cref="DockTree.IsCenterOpen"/>). Null = something is there.</summary>
		public DockRect? EmptyCenter { get; init; }

		/// <summary>The open rooms.</summary>
		public IReadOnlyList<DockOpenRoom> OpenRooms { get; init; } = [];

		/// <summary>Where every part that shows is, splits too.</summary>
		internal IReadOnlyDictionary<DockNode, DockRect> Places { get; init; } = new Dictionary<DockNode, DockRect>();

		/// <summary>The parts and lengths of every split with more than one part that shows.</summary>
		internal IReadOnlyDictionary<DockSplitNode, DockStrip> Strips { get; init; } = new Dictionary<DockSplitNode, DockStrip>();
	}

	/// <summary>The parts of one split that show, with their lengths along it: widths in a row, heights in a stack. The leasts are the
	/// app's, also for a part the user dragged lower. Floors are how low (or narrow) the user can drag them. Window is the whole window's length the same way.</summary>
	internal sealed record DockStrip(DockSplitNode Split, List<DockNode> Parts, double[] Lengths, double[] Leasts, double[] Floors, double TitleHeight, double Window);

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
			var rooms = new List<DockOpenRoom>();
			var places = new Dictionary<DockNode, DockRect>();
			var strips = new Dictionary<DockSplitNode, DockStrip>();
			DockRect? background = null;
			DockRect? emptyCenter = null;
			if (tree.Root is { } root && tree.Shows(root)) Place(root, room);
			return new DockArrangement(cells, lines, background) { EmptyCenter = emptyCenter, OpenRooms = rooms, Places = places, Strips = strips };

			void Place(DockNode node, DockRect at)
			{
				places[node] = at;
				switch (node)
				{
					case DockBackground when !tree.IsCenterOpen:
						background = at;
						break;
					case DockBackground center when !tree.ShownIn(center).Any():
						emptyCenter = at;
						break;
					case DockTabs open when tree.IsOpenRoom(open):
						rooms.Add(new DockOpenRoom(at, tree.IndexOf(open)));
						break;
					case DockTabs tabs:
						var ids = tree.ShownIn(tabs).ToList();
						var active = tree.ActiveIn(tabs)!;
						var isShut = tree.IsShutNow(tabs);
						cells.Add(new DockCell(tabs, at, ids, active, isShut)
						{
							Shape = isShut || tabs is DockBackground ? DockShape.Section
								: tree.CompactOf(active)?.ShapeAt(at.Width, at.Height, ids.Count > 1 ? metrics.TabsHeight : 0) ?? DockShape.Section,
						});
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
				var lows = parts.Select((p, i) => tree.IsSmallIn(split, p) ? metrics.TitleHeight : leasts[i]).ToArray();
				var lengths = Share(tree, split, parts, parts.Select(p => tree.ShareNow(split, p)).ToArray(), lows, Math.Max(0, length - gap * (parts.Count - 1)), metrics.TitleHeight);
				var floors = parts.Select((p, i) => tree.CanShutIn(split, p) ? metrics.TitleHeight : leasts[i]).ToArray();
				var strip = new DockStrip(split, parts, lengths, leasts, floors, metrics.TitleHeight, split.IsRow ? room.Width : room.Height);
				strips[split] = strip;
				var from = split.IsRow ? at.X : at.Y;
				for (int i = 0; i < parts.Count; i++)
				{
					Place(parts[i], Slice(from, lengths[i]));
					from += lengths[i];
					if (i < parts.Count - 1) lines.Add(new DockLine(strip, i, Slice(from, gap), strips));
					from += gap;
				}

				DockRect Slice(double start, double size) => split.IsRow
					? new DockRect(start, at.Y, size, at.Height)
					: new DockRect(at.X, start, at.Width, size);
			}
		}

		// The smallest a part may be, across (isWidth) or down: its own parts' together along a split, the largest of them across it.
		internal static double Least(DockTree tree, DockNode node, bool isWidth, DockMetrics metrics)
		{
			if (tree.IsOpenRoom(node)) return 0;
			if (node is DockTabs tabs && (node is DockBackground || tree.LeastOf(node) != default))
			{
				var own = tree.LeastOf(node);
				var least = isWidth ? own.Width : own.Height;
				// One beside it with no size of its own wants what any section does, and an empty center what the background does.
				if (tree.ShownIn(tabs).Any(id => !tree.HasLeast(id))) least = Math.Max(least, isWidth ? metrics.LeastWidth : metrics.LeastHeight);
				else if (least == 0) least = isWidth ? metrics.BackgroundLeastWidth : metrics.BackgroundLeastHeight;
				return least;
			}
			if (node is not DockSplitNode split)
			{
				var least = isWidth ? metrics.LeastWidth : metrics.LeastHeight;
				return tree.CompactOf(node) is { } compact && compact.GetsThin(isWidth) ? Math.Min(least, compact.Thickness) : least;
			}
			var parts = tree.ShownParts(split);
			if (split.IsRow != isWidth) return parts.Max(p => Least(tree, p, isWidth, metrics));
			return parts.Sum(p => parts.Count > 1 && (tree.IsShutIn(split, p) || tree.IsSmallIn(split, p)) ? metrics.TitleHeight : Least(tree, p, isWidth, metrics))
				+ metrics.LineThickness * (parts.Count - 1);
		}

		private static double[] Share(DockTree tree, DockSplitNode split, List<DockNode> parts, double[] shareOf, double[] leasts, double length, double titleHeight)
		{
			var lengths = new double[parts.Count];
			var open = new List<int>();
			for (int i = 0; i < parts.Count; i++)
			{
				if (tree.IsShutIn(split, parts[i])) lengths[i] = titleHeight;
				else open.Add(i);
			}

			var needed = lengths.Sum() + open.Sum(i => leasts[i]);
			if (needed > length)
			{
				// Too small a window for the least sizes.
				for (int i = 0; i < parts.Count; i++) lengths[i] = (tree.IsShutIn(split, parts[i]) ? titleHeight : leasts[i]) * length / needed;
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
