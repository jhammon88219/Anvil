using System;
using System.Collections.Generic;
using System.Linq;

namespace DragDock
{
	/// <summary>
	/// Whether two saved arrangements look the same to the user. Which tab is in front does not count, nor the frame an item that is
	/// not floating last had. An item only one of them knows is left out: it came with another version of the app.
	/// </summary>
	internal static class DockLayoutCompare
	{
		// Half a pixel in a window 1000 wide. Dragging a line back to where it was gives the same share but for rounding.
		private const double ShareTolerance = 0.0005;

		public static bool AreSame(DockLayoutState a, DockLayoutState b)
		{
			var ids = a.Items.Keys.Where(b.Items.ContainsKey).ToHashSet(StringComparer.Ordinal);
			return ids.All(id => AreSame(a.Items[id], b.Items[id]))
				&& AreSame(a.Tree?.Only(ids.Contains), b.Tree?.Only(ids.Contains), 1, 1)
				&& AreSame(Windows(a, ids), Windows(b, ids));
		}

		private static bool AreSame(DockLayoutItemState a, DockLayoutItemState b) =>
			a.State == b.State && a.ShownState == b.ShownState && a.FrozenStyle == b.FrozenStyle
			&& (a.State != DockItemState.Floating || a.FloatingBounds == b.FloatingBounds);

		// allA and allB: what the shares of all the parts beside it add up to.
		// moreA and moreB: room that is theirs too, for the part with the background: what its split notes as left out.
		private static bool AreSame(DockNodeState? a, DockNodeState? b, double allA, double allB, double moreA = 0, double moreB = 0)
		{
			if (a is null || b is null) return a is null && b is null;
			if (a.Kind != b.Kind || Math.Abs((a.Share + moreA) / allA - (b.Share + moreB) / allB) > ShareTolerance) return false;
			if (a.Kind == DockNodeKind.Background) return (a.ItemIds ?? []).SequenceEqual(b.ItemIds ?? []);
			if (a.Kind == DockNodeKind.Tabs) return a.IsShut == b.IsShut && a.IsRoom == b.IsRoom && (a.ItemIds ?? []).SequenceEqual(b.ItemIds ?? []);
			List<DockNodeState> partsA = a.Children ?? [], partsB = b.Children ?? [];
			// One saved by an older version does not note it, and then it can't count for the other either.
			var isNoted = a.LeftOutShare is not null && b.LeftOutShare is not null;
			double leftA = isNoted ? a.LeftOutShare!.Value : 0, leftB = isNoted ? b.LeftOutShare!.Value : 0;
			double sharesA = partsA.Sum(p => p.Share) + leftA, sharesB = partsB.Sum(p => p.Share) + leftB;
			return partsA.Count == partsB.Count && partsA.Zip(partsB).All(p =>
				AreSame(p.First, p.Second, sharesA, sharesB, p.First.HoldsBackground ? leftA : 0, p.Second.HoldsBackground ? leftB : 0));
		}

		// The floating windows' trees, in an order that does not depend on which was opened first.
		private static List<DockNodeState> Windows(DockLayoutState state, HashSet<string> ids) =>
			(state.Floats ?? []).Select(f => f?.Tree?.Only(ids.Contains)).OfType<DockNodeState>()
				.Where(t => t.AllIds.Skip(1).Any()).OrderBy(t => t.AllIds.Min(StringComparer.Ordinal), StringComparer.Ordinal).ToList();

		private static bool AreSame(List<DockNodeState> a, List<DockNodeState> b) =>
			a.Count == b.Count && a.Zip(b).All(p => AreSame(p.First, p.Second, p.First.Share, p.Second.Share));
	}
}
