using DragDock;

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

		/// <summary>How high the section is from the second line on, and the table's first rows. It snaps to them.</summary>
		public const double TwoFrom = 96, TableFrom = 153;

		// Room for "All 9 layers loaded" and the event on one line.
		private const double EventFrom = 300;

		/// <param name="view">The room it has. A strip is one line, whatever its height.</param>
		public static PastCastActivityShape For(DockViewSize view) => view.IsStrip
			? PastCastActivityShape.Strip
			: (view.SectionHeight + Slack) switch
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
