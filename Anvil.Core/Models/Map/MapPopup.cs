using System;
using System.Collections.Generic;

namespace Anvil.Models
{
	/// <summary>
	/// What a clicked map feature says, for the Selected Details section: a title with a colour chip or on a hazard band, facts, a
	/// body of text and a source line. (The name is from the card on the map it used to show on, gone 2026-12-24.)
	/// </summary>
	public sealed record MapPopup(string Title, string ChipColor, bool ChipIsRound, IReadOnlyList<MapPopupFact> Facts,
		string Body = "", string Source = "")
	{
		public bool HasBody => Body.Length > 0;

		public bool HasFacts => Facts.Count > 0;

		public bool HasSource => Source.Length > 0;

		/// <summary>The one action button ("Load radar here" on a storm report in a Reports only range); empty for none.</summary>
		public string ActionText { get; init; } = "";

		/// <summary>What the action button does.</summary>
		public Action? Action { get; init; }

		public bool HasAction => ActionText.Length > 0 && Action is not null;

		/// <summary>"#RRGGBB" of a band across the top (a warning's deep hazard colour); empty = no band, the plain header.</summary>
		public string BandFill { get; init; } = "";

		/// <summary>"#RRGGBB" the title wears on the band (the hazard's bright colour).</summary>
		public string BandInk { get; init; } = "";

		/// <summary>The lines under the title, on the band with it (a warning's two times). None without a band.</summary>
		public IReadOnlyList<MapPopupBandLine> BandLines { get; init; } = [];

		public bool HasBand => BandFill.Length > 0 && BandInk.Length > 0;

		public bool NoBand => !HasBand;

		/// <summary>
		/// What this is about, in its overlay's own terms (a <see cref="WarningMark"/>, a <see cref="ReportMark"/>): while
		/// the text is on screen, the overlay draws that one as selected. Null for a feature with no selected look.
		/// </summary>
		public object? Mark { get; init; }
	}

	/// <summary>One line on a <see cref="MapPopup"/>'s band: what it says, and what stands at its right end (both can be empty).</summary>
	public sealed record MapPopupBandLine(string Text, string EndText = "");

	/// <summary>
	/// One line of a <see cref="MapPopup"/>: a plain fact (secondary text), a labelled one ("Hail  70% severe"), or one
	/// led by a colour chip ("[] Storm Surge Watch": another product at the same spot).
	/// </summary>
	/// <param name="ChipColor">"#RRGGBB" for a chip before the text; empty for none.</param>
	public sealed record MapPopupFact(string Text, string Label = "", string ChipColor = "")
	{
		public bool HasLabel => Label.Length > 0;

		public bool HasChip => ChipColor.Length > 0;

		/// <summary>Neither a label nor a chip: the line is drawn in secondary text across the card.</summary>
		public bool IsPlain => !HasLabel && !HasChip;

		/// <summary>A label or a chip leads it: the text is drawn in primary text after them.</summary>
		public bool IsLed => !IsPlain;
	}
}
