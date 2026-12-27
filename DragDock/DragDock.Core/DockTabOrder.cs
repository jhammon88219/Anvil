using System.Collections.Generic;

namespace DragDock
{
	/// <summary>The rules for dragging a tab along its strip.</summary>
	public static class DockTabOrder
	{
		/// <summary>
		/// Which tab's place the dragged one takes with the pointer here, or its own index for none. A tab wider than the dragged
		/// one is passed only once the dragged one would lie under the pointer in its new place; without that the two would swap back
		/// and forth with every small move.
		/// </summary>
		/// <param name="widths">The tabs' widths in order; 0 = it has no place in the strip.</param>
		/// <param name="dragged">The index of the tab being dragged.</param>
		/// <param name="x">Where the pointer is, from the strip's left end. It may be outside.</param>
		public static int PlaceAt(IReadOnlyList<double> widths, int dragged, double x)
		{
			var place = dragged;
			double left = 0;
			for (int i = 0; i < widths.Count; i++)
			{
				var right = left + widths[i];
				if (widths[i] > 0)
				{
					if (i < dragged && x <= left + widths[dragged] && x < right) return i;
					if (i > dragged && x >= right - widths[dragged] && x >= left) place = i;
				}
				left = right;
			}
			return place;
		}

		/// <summary>Moves an id to where another one is. The ones between them close up.</summary>
		/// <returns>False if either is missing or they are the same, and nothing changed.</returns>
		internal static bool Move(List<string> ids, string id, string toPlaceOf)
		{
			int from = ids.IndexOf(id), to = ids.IndexOf(toPlaceOf);
			if (from < 0 || to < 0 || from == to) return false;
			ids.RemoveAt(from);
			ids.Insert(to, id);
			return true;
		}
	}
}
