using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>One line of tool groups: the first group on it, how many there are, and the room between two of them.</summary>
	public readonly record struct ToolGroupLine(int First, int Count, double Gap);

	/// <summary>
	/// Shares groups of tools out over lines (the Map Tools section, Layout/ToolGroupsPanel): the more height, the more lines, until each
	/// group has its own. A group never breaks, and the order never changes.
	/// </summary>
	public static class ToolGroupLines
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		/// <summary>How many lines fit in a height. At least one.</summary>
		public static int Fitting(double room, double lineHeight, double lineSpacing) =>
			double.IsInfinity(room) ? int.MaxValue : Math.Max(1, (int)Math.Floor((room + Slack + lineSpacing) / (lineHeight + lineSpacing)));

		/// <param name="widths">Each group's width, in order.</param>
		/// <param name="room">How wide a line may be.</param>
		/// <param name="gap">The room between two groups on a line.</param>
		/// <param name="leastGap">How small that may get before the groups take one more line.</param>
		/// <param name="lines">How many lines there should be. There are more where the width asks for it, but never more than groups.</param>
		public static IReadOnlyList<ToolGroupLine> Of(IReadOnlyList<double> widths, double room, double gap, double leastGap, int lines)
		{
			int groups = widths.Count;
			if (groups == 0) return [];
			for (int count = Math.Clamp(lines, 1, groups); ; count++)
			{
				var split = Split(groups, count);
				// The same gap on every line, so the lines look alike.
				double shared = split.Min(l => l.Count == 1 ? gap : Math.Min(gap, (room - widths.Skip(l.First).Take(l.Count).Sum()) / (l.Count - 1)));
				if (shared >= leastGap || count == groups) return split.Select(l => new ToolGroupLine(l.First, l.Count, shared)).ToArray();
			}
		}

		// An even share, the last lines taking what is left over: four groups on three lines are 1, 1 and 2.
		private static (int First, int Count)[] Split(int groups, int lines)
		{
			var split = new (int, int)[lines];
			int first = 0;
			for (int i = 0; i < lines; i++)
			{
				int count = groups / lines + (i >= lines - groups % lines ? 1 : 0);
				split[i] = (first, count);
				first += count;
			}
			return split;
		}

		/// <summary>
		/// How many tools with their NAMES stand side by side: 2, 1, or 0 where there is only room for the icons. One group is under the other,
		/// with <paramref name="groupGap"/> between them.
		/// </summary>
		/// <param name="width">The room there is.</param>
		/// <param name="height">The room there is.</param>
		/// <param name="groupSizes">How many tools each group has.</param>
		/// <param name="toolHeight">How high one tool is.</param>
		/// <param name="groupGap">The room between two groups.</param>
		/// <param name="widthForTwo">How wide it must be for two names side by side.</param>
		public static int NamesAcross(double width, double height, IReadOnlyList<int> groupSizes, double toolHeight, double groupGap, double widthForTwo)
		{
			if (groupSizes.Count == 0) return 0;
			int across = width + Slack >= widthForTwo ? 2 : 1;
			double needed = groupSizes.Sum(tools => (tools + across - 1) / across) * toolHeight + (groupSizes.Count - 1) * groupGap;
			return height + Slack >= needed ? across : 0;
		}
	}
}
