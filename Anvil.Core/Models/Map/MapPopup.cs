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
	///   ┌────────────────────────────────────────┐
	///   │ o Title                            [x] │   chip = the feature's own DATA colour (round for a dot)
	///   │ plain fact                             │   facts: plain lines (secondary text), or
	///   │ Label   labelled fact                  │          label + text rows
	///   ├────────────────────────────────────────┤
	///   │ Body text (scrolls when long)          │   optional
	///   │ Source line                            │   optional
	///   └───────────────────┬────────────────────┘
	///                       v  the tip points at the clicked feature
	/// </remarks>
	/// <param name="ChipColor">"#RRGGBB": the feature's colour on the map.</param>
	/// <param name="ChipIsRound">Round for a dot on the map, square for an area or a rating.</param>
	/// <param name="Body">Free text under the facts; empty for none.</param>
	/// <param name="Source">Where the data comes from, in small text at the bottom; empty for none.</param>
	public sealed record MapPopup(string Title, string ChipColor, bool ChipIsRound, IReadOnlyList<MapPopupFact> Facts,
		string Body = "", string Source = "")
	{
		public bool HasBody => Body.Length > 0;

		public bool HasSource => Source.Length > 0;

		/// <summary>The card's one action button ("Load radar here" on a storm report in a Reports only range); empty for none.</summary>
		public string ActionText { get; init; } = "";

		/// <summary>What the action button does. The card closes first.</summary>
		public Action? Action { get; init; }

		public bool HasAction => ActionText.Length > 0 && Action is not null;
	}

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
