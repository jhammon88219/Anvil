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

		// A section of 96 px, less its title row and frame (33).
		private const double TwoFrom = 63;

		// A strip of 640 px, less its grip and frame (25).
		private const double WideFrom = 615;

		// The table's own lines and labels, then each feed's row.
		private const double TableHeight = 99, RowHeight = 26;

		/// <param name="width">How wide the view is.</param>
		/// <param name="height">How high.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one line, whatever the height.</param>
		/// <param name="feeds">How many feeds there are. One needs no table: the lines say all of it. The HRRR is a second.</param>
		public static ForeCastActivityShape For(double width, double height, bool isStrip, int feeds)
		{
			var isWide = width >= WideFrom;
			if (isStrip) { return isWide ? ForeCastActivityShape.StripWide : ForeCastActivityShape.Strip; }
			if (feeds > 1 && height + Slack >= TableHeight + RowHeight * feeds) { return ForeCastActivityShape.Table; }
			if (isWide) { return ForeCastActivityShape.Wide; }
			return height + Slack >= TwoFrom ? ForeCastActivityShape.TwoLines : ForeCastActivityShape.OneLine;
		}
	}
}
