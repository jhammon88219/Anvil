using System;

namespace Anvil.Models
{
	/// <summary>
	/// The stops a clicked warning's or report's text can be dragged to, the same in the pane's Selected Details section and on
	/// the map's card: all of the text, any height down to <see cref="LeastText"/>, the header alone, and (let go past the
	/// header) closed. Both bodies start with the part that always shows: a report's facts, nothing on a warning.
	/// </summary>
	/// <remarks>A remembered SIZE is <see cref="Full"/>, <see cref="HeaderOnly"/>, or the height of the text in px, without the
	/// facts, so the same size reads alike on a warning and on a report.</remarks>
	public static class DetailsHeight
	{
		/// <summary>All of the text, as far as there is room. Where it starts before the user ever drags it.</summary>
		public const double Full = 0;

		/// <summary>No text: the header, and a report's facts.</summary>
		public const double HeaderOnly = -1;

		/// <summary>The least text worth showing: four lines. Dragged under half of it, it snaps to the header alone.</summary>
		public const double LeastText = 90;

		/// <summary>How far past the header alone a drag goes before letting go closes it.</summary>
		public const double CloseSlop = 24;

		/// <summary>The most the body may take at a remembered size (a short text takes less).</summary>
		/// <param name="facts">The part that always shows.</param>
		/// <param name="room">The most there is place for. The facts show even where there is less.</param>
		public static double Shown(double size, double facts, double room)
		{
			var most = Math.Max(facts, room);
			if (size == Full) return most;
			return size < 0 ? facts : Math.Min(most, facts + Math.Max(size, LeastText));
		}

		/// <summary>Where a drag has got to: the size to show now, and whether letting go here closes it.</summary>
		/// <param name="wanted">The body height the pointer asks for. It goes below zero past the header.</param>
		/// <param name="full">The body with all of its text, or as much as there is room for.</param>
		/// <param name="current">The size before the drag: kept where there is no text to show more or less of.</param>
		public static (double Size, bool Closes) Drag(double wanted, double facts, double full, double current)
		{
			var text = wanted - facts;
			var all = full - facts;
			if (text < -CloseSlop) return (HeaderOnly, true);
			if (all < 1) return (current, false);
			var least = Math.Min(LeastText, all);
			if (text < least / 2) return (HeaderOnly, false);
			var size = Math.Max(least, text);
			return (size >= all - 1 ? Full : size, false);
		}
	}
}
