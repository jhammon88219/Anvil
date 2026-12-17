using System;
using System.Collections.Generic;

namespace Anvil.Models
{
	/// <summary>
	/// What one map popup card says (Controls/Composites/MapPopupCard.xaml): the card that opens where a map feature
	/// was clicked. One shape for every overlay that has a popup (storm reports first; storm cells, damage surveys and
	/// tropical to follow), so they all read alike.
	/// </summary>
	/// <remarks>
	/// The card, top to bottom: a chip (the feature's own DATA colour, round for a dot), the Title and a close button;
	/// the facts (plain lines in secondary text, or label + text rows); then, both optional, the Body text (scrolls when
	/// long) and a Source line. Its tip points at the clicked feature.
	/// </remarks>
	public sealed record MapPopup(string Title, string ChipColor, bool ChipIsRound, IReadOnlyList<MapPopupFact> Facts,
		string Body = "", string Source = "")
	{
		public bool HasBody => Body.Length > 0;

		public bool HasFacts => Facts.Count > 0;

		public bool HasSource => Source.Length > 0;

		/// <summary>The card's one action button ("Load radar here" on a storm report in a Reports only range); empty for none.</summary>
		public string ActionText { get; init; } = "";

		/// <summary>What the action button does. The card closes first.</summary>
		public Action? Action { get; init; }

		public bool HasAction => ActionText.Length > 0 && Action is not null;

		/// <summary>"#RRGGBB" of a band across the card's top (a warning's deep hazard colour); empty = no band, the plain header.</summary>
		public string BandFill { get; init; } = "";

		/// <summary>"#RRGGBB" the title and close button wear on the band (the hazard's bright colour).</summary>
		public string BandInk { get; init; } = "";

		/// <summary>The lines under the title, on the band with it (a warning's two times). None on a card without a band.</summary>
		public IReadOnlyList<MapPopupBandLine> BandLines { get; init; } = [];

		public bool HasBand => BandFill.Length > 0 && BandInk.Length > 0;

		public bool NoBand => !HasBand;

		/// <summary>
		/// True for a card whose text can show in the pane's Selected Details section instead (a warning, a storm report): the
		/// card then carries the Map | Pane switch, and the click's answer goes where Settings (AlertDetailsPlace) says.
		/// </summary>
		public bool CanDock { get; init; }

		/// <summary>
		/// What this card is about, in its overlay's own terms (a <see cref="WarningMark"/>, a <see cref="ReportMark"/>): while
		/// the text is on screen, the overlay draws that one as selected. Null for a card whose feature has no selected look.
		/// </summary>
		public object? Mark { get; init; }

		/// <summary>How tall the body grows before it scrolls, in px. A warning's text is long, so it asks for more than 120.</summary>
		public double BodyMaxHeight { get; init; } = 120;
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
