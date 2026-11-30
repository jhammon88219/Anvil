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
	}

	/// <summary>One line of a <see cref="MapPopup"/>: a plain fact, or a labelled one ("Hail  70% severe").</summary>
	public sealed record MapPopupFact(string Text, string Label = "")
	{
		public bool HasLabel => Label.Length > 0;

		public bool IsPlain => Label.Length == 0;
	}
}
