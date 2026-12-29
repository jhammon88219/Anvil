namespace Anvil.Models
{
	/// <summary>What PastCast's Casting section shows. Each but <see cref="Card"/> is a visual state of
	/// TemporalPanePastCastCastingLine (App), by the same name.</summary>
	public enum PastCastCastingShape
	{
		/// <summary>What is casting, then a key for each thing to do.</summary>
		OneLine,

		/// <summary>All of it on one line, every button named.</summary>
		Wide,

		/// <summary>Times, frames and site on a second line.</summary>
		TwoLines,

		/// <summary>Two lines, and the buttons named: the two choices on a row of their own.</summary>
		Named,

		/// <summary>TemporalPanePastCastCastingCard. As far as it goes.</summary>
		Card,

		/// <summary>No title row: <see cref="OneLine"/>.</summary>
		Strip,

		/// <summary>No title row: <see cref="Wide"/>.</summary>
		StripWide,
	}

	/// <summary>Picks what PastCast's Casting section shows for the room its view has (canvas row 26, 2026-12-29).</summary>
	public static class PastCastCastingShapes
	{
		// Sizes come from the section's share of the window, so one meant to fit exactly can be a hair too small.
		private const double Slack = 1;

		// A section of 96, 126 and 160 px, less its title row and frame (33).
		private const double TwoFrom = 63, NamedFrom = 93, CardFrom = 127;

		// A strip of 800 px, less its grip and frame (25).
		private const double WideFrom = 775;

		// "Nothing yet" and the two choices with their names on one line, and what the view keeps clear at its ends: 6 and 8 in a strip,
		// 15 and 15 in a section.
		private const double NothingNamedFrom = 330, StripEnds = 14, SectionEnds = 30;

		/// <param name="width">How wide the view is.</param>
		/// <param name="height">How high the view is.</param>
		/// <param name="isStrip">The section has no title row (DragDock's strip): one line, whatever the height.</param>
		/// <param name="face">What the section has to say. With nothing loaded there is no second line to show.</param>
		public static PastCastCastingShape For(double width, double height, bool isStrip, PastCastCastingFace face)
		{
			var isWide = width + Slack >= WideFrom;
			if (isStrip) { return isWide ? PastCastCastingShape.StripWide : PastCastCastingShape.Strip; }
			var room = height + Slack;
			if (room >= CardFrom) { return PastCastCastingShape.Card; }
			if (isWide) { return PastCastCastingShape.Wide; }
			if (face == PastCastCastingFace.Nothing) { return PastCastCastingShape.OneLine; }
			return room >= NamedFrom ? PastCastCastingShape.Named
				: room >= TwoFrom ? PastCastCastingShape.TwoLines
				: PastCastCastingShape.OneLine;
		}

		/// <summary>The two choices have their names, not only their marks. With nothing loaded they are what the section is for, so they
		/// have them on the one line too, where there is room.</summary>
		public static bool HasChoiceNames(PastCastCastingShape shape, double width, PastCastCastingFace face) => shape switch
		{
			PastCastCastingShape.Wide or PastCastCastingShape.StripWide or PastCastCastingShape.Named or PastCastCastingShape.Card => true,
			_ => face == PastCastCastingFace.Nothing
				&& width + Slack - (shape == PastCastCastingShape.Strip ? StripEnds : SectionEnds) >= NothingNamedFrom,
		};
	}
}
