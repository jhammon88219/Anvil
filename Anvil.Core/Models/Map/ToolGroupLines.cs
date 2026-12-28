using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>One line of tool groups: the first group on it, how many there are, and the room between two of them.</summary>
	public readonly record struct ToolGroupLine(int First, int Count, double Gap);

	/// <summary>
	/// Shares groups of tools out over as many lines as they need (the Map Tools section, Layout/ToolGroupsPanel). A group never breaks.
	/// </summary>
	public static class ToolGroupLines
	{
		/// <param name="widths">Each group's width, in order.</param>
		/// <param name="room">How wide a line may be.</param>
		/// <param name="gap">The room between two groups on a line.</param>
		/// <param name="leastGap">How small that may get when it lets all of them stay on one line.</param>
		public static IReadOnlyList<ToolGroupLine> Of(IReadOnlyList<double> widths, double room, double gap, double leastGap)
		{
			var lines = new List<ToolGroupLine>();
			if (widths.Count == 0) return lines;

			double all = widths.Sum();
			int gaps = widths.Count - 1;
			if (all + gaps * leastGap <= room)
			{
				lines.Add(new ToolGroupLine(0, widths.Count, gaps == 0 ? gap : System.Math.Min(gap, (room - all) / gaps)));
				return lines;
			}

			int first = 0;
			double used = widths[0];
			for (int i = 1; i < widths.Count; i++)
			{
				if (used + gap + widths[i] <= room)
				{
					used += gap + widths[i];
					continue;
				}
				lines.Add(new ToolGroupLine(first, i - first, gap));
				first = i;
				used = widths[i];
			}
			lines.Add(new ToolGroupLine(first, widths.Count - first, gap));
			return lines;
		}
	}
}
