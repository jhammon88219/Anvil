namespace Anvil.Models
{
	/// <summary>What NowCast's Activity section shows. Each is a visual state of TemporalPaneNowCastActivity (App), by the same name.</summary>
	public enum NowCastActivityShape
	{
		/// <summary>The picked line.</summary>
		OneLine,

		/// <summary>And all feeds in one line under it.</summary>
		TwoLines,

		/// <summary>And the live source under that.</summary>
		ThreeLines,

		/// <summary>The picked line, the live source and the feed table, which scrolls.</summary>
		Table,

		/// <summary>No title row: the picked line.</summary>
		Strip,

		/// <summary>And all feeds in one line beside it.</summary>
		StripWide,

		/// <summary>And the live source at the right end.</summary>
		StripWidest,
	}

	/// <summary>
	/// Picks what NowCast's Activity section shows for the room its view has (canvas row 21, 2026-12-28): the height picks for a section, the
	/// width for a strip.
	/// </summary>
	public static class NowCastActivityShapes
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		// A section of 96, 122 and 180 px, less its title row and frame (33).
		private const double TwoFrom = 63, ThreeFrom = 89, TableFrom = 147;

		// A strip of 640 and 760 px, less its grip and frame (25).
		private const double WideFrom = 615, WidestFrom = 735;

		private const double ArrowsFrom = 315;

		/// <param name="width">How wide the view is.</param>
		/// <param name="height">How high.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one line, whatever the height.</param>
		public static NowCastActivityShape For(double width, double height, bool isStrip) => isStrip
			? width >= WidestFrom ? NowCastActivityShape.StripWidest
				: width >= WideFrom ? NowCastActivityShape.StripWide
				: NowCastActivityShape.Strip
			: (height + Slack) switch
			{
				>= TableFrom => NowCastActivityShape.Table,
				>= ThreeFrom => NowCastActivityShape.ThreeLines,
				>= TwoFrom => NowCastActivityShape.TwoLines,
				_ => NowCastActivityShape.OneLine,
			};

		/// <summary>The arrows show. Narrower than this they would cost the line its time.</summary>
		public static bool HasArrows(double width) => width >= ArrowsFrom;
	}
}
