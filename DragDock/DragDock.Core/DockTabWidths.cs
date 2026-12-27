using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>What one tab would like: its whole name, its name without the group, and the narrowest it is still readable at.</summary>
	/// <param name="Full">Wide enough for group and title.</param>
	/// <param name="Short">Wide enough for the title alone. The same as Full for a tab that must keep its group.</param>
	/// <param name="Least">Cut no narrower than this.</param>
	public readonly record struct DockTabNeed(double Full, double Short, double Least);

	/// <summary>
	/// Shares a section's width out between its tabs. A tab is as wide as its name. When they do not all fit, every tab first
	/// drops its group, then the longest titles are cut, and only then do the last tabs lose their place (the app lists those in
	/// a menu). The tab in front always has one.
	/// </summary>
	public static class DockTabWidths
	{
		// Widths are sums of measured text: a hair over is not too wide.
		private const double Slack = 0.01;

		/// <summary>Each tab's width, in the order given; 0 = it has no place.</summary>
		/// <param name="tabs">What each tab would like.</param>
		/// <param name="active">Which one is in front.</param>
		/// <param name="room">The width to share out.</param>
		/// <param name="more">How much of it the menu's button takes when some tabs have no place.</param>
		public static double[] Fit(IReadOnlyList<DockTabNeed> tabs, int active, double room, double more)
		{
			if (tabs.Sum(t => t.Full) <= room + Slack) return tabs.Select(t => t.Full).ToArray();

			var all = Enumerable.Range(0, tabs.Count).ToList();
			if (tabs.Sum(t => t.Least) <= room + Slack) return Cut(tabs, all, room);

			// The first ones that fit, keeping room for the one in front wherever it is.
			var left = Math.Max(0, room - more);
			var shown = new List<int> { active };
			var used = tabs[active].Least;
			foreach (var i in all)
			{
				if (i == active) continue;
				if (used + tabs[i].Least > left + Slack) break;
				used += tabs[i].Least;
				shown.Add(i);
			}
			return Cut(tabs, shown, left);
		}

		// Cuts the longest first: every tab gets its short width, but none more than one shared limit.
		private static double[] Cut(IReadOnlyList<DockTabNeed> tabs, List<int> shown, double room)
		{
			var widths = new double[tabs.Count];
			double low = 0, high = shown.Max(i => tabs[i].Short);
			if (shown.Sum(i => tabs[i].Short) <= room + Slack) low = high;
			// Halving finds the limit to far below a pixel. A sum of tabs that each stop growing has no simpler formula.
			for (int step = 0; step < 30 && low < high; step++)
			{
				var limit = (low + high) / 2;
				if (shown.Sum(i => At(tabs[i], limit)) <= room) low = limit;
				else high = limit;
			}
			foreach (var i in shown) widths[i] = Math.Min(At(tabs[i], low), room);
			return widths;
		}

		private static double At(DockTabNeed tab, double limit) => Math.Max(Math.Min(tab.Least, tab.Short), Math.Min(tab.Short, limit));
	}
}
