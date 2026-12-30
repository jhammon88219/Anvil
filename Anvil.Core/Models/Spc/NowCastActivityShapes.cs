using DragDock;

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

		/// <summary>How high the section is from the second line on, the third, and the table's first rows. It snaps to them.</summary>
		public const double TwoFrom = 96, ThreeFrom = 122, TableFrom = 180;

		// How wide a strip is.
		private const double WideFrom = 640, WidestFrom = 760;

		// How wide the view is.
		private const double ArrowsFrom = 315;

		/// <param name="view">The room it has. A strip is one line, whatever its height.</param>
		public static NowCastActivityShape For(DockViewSize view) => view.IsStrip
			? view.SectionWidth >= WidestFrom ? NowCastActivityShape.StripWidest
				: view.SectionWidth >= WideFrom ? NowCastActivityShape.StripWide
				: NowCastActivityShape.Strip
			: (view.SectionHeight + Slack) switch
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
