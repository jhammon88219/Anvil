namespace Anvil.Models
{
	/// <summary>What PastCast's Activity section shows. Each is a visual state of TemporalPanePastCastActivity (App), by the same name.</summary>
	public enum PastCastActivityShape
	{
		/// <summary>How the load stands, with the event at the right end.</summary>
		OneLine,

		/// <summary>The event has a line of its own, with its times.</summary>
		TwoLines,

		/// <summary>The line and the layer table, which scrolls.</summary>
		Table,

		/// <summary>No title row: the line.</summary>
		Strip,
	}

	/// <summary>Picks what PastCast's Activity section shows for the room its view has (canvas row 25, 2026-12-29).</summary>
	public static class PastCastActivityShapes
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		// A section of 96 and 153 px, less its title row and frame (33).
		private const double TwoFrom = 63, TableFrom = 120;

		// Room for "All 9 layers loaded" and the event on one line.
		private const double EventFrom = 300;

		/// <param name="height">How high the view is.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one line, whatever the height.</param>
		public static PastCastActivityShape For(double height, bool isStrip) => isStrip
			? PastCastActivityShape.Strip
			: (height + Slack) switch
			{
				>= TableFrom => PastCastActivityShape.Table,
				>= TwoFrom => PastCastActivityShape.TwoLines,
				_ => PastCastActivityShape.OneLine,
			};

		/// <summary>The event is at the right end of the line: it has no line of its own, and there is room.</summary>
		public static bool HasEventBeside(PastCastActivityShape shape, double width) =>
			shape != PastCastActivityShape.TwoLines && width >= EventFrom;
	}
}
