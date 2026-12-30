using DragDock;

namespace Anvil.Models
{
	/// <summary>What ForeCast's Activity section shows. Each is a visual state of TemporalPaneForeCastActivity (App), by the same name.</summary>
	public enum ForeCastActivityShape
	{
		/// <summary>The feeds' summary.</summary>
		OneLine,

		/// <summary>And the next check and the live source under it.</summary>
		TwoLines,

		/// <summary>All three on one line.</summary>
		Wide,

		/// <summary>The summary, the live source and a row for each feed.</summary>
		Table,

		/// <summary>No title row: the summary.</summary>
		Strip,

		/// <summary>No title row: all three on one line.</summary>
		StripWide,
	}

	/// <summary>Picks what ForeCast's Activity section shows for the room its view has (canvas row 25, 2026-12-29).</summary>
	public static class ForeCastActivityShapes
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		/// <summary>How high the section is from the second line on. It snaps to it.</summary>
		public const double TwoFrom = 96;

		// How wide a strip is, and a section, which has no grip beside its view.
		private const double StripWideFrom = 640, WideFrom = 617;

		// How high the view is: the table's own lines and labels, then each feed's row.
		private const double TableHeight = 99, RowHeight = 26;

		/// <param name="view">The room it has. A strip is one line, whatever its height.</param>
		/// <param name="feeds">How many feeds there are. One needs no table: the lines say all of it. The HRRR is a second.</param>
		public static ForeCastActivityShape For(DockViewSize view, int feeds)
		{
			var isWide = view.SectionWidth >= (view.IsStrip ? StripWideFrom : WideFrom);
			if (view.IsStrip) { return isWide ? ForeCastActivityShape.StripWide : ForeCastActivityShape.Strip; }
			if (feeds > 1 && view.Height + Slack >= TableHeight + RowHeight * feeds) { return ForeCastActivityShape.Table; }
			if (isWide) { return ForeCastActivityShape.Wide; }
			return view.SectionHeight + Slack >= TwoFrom ? ForeCastActivityShape.TwoLines : ForeCastActivityShape.OneLine;
		}
	}
}
