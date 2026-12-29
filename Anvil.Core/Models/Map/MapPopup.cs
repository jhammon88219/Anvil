using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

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

		// -- WHAT A SMALL SELECTED DETAILS SAYS (Models/Map/SelectedDetailsShapes) --

		/// <summary>The one fact to put beside the title when there is room for one: set by a popup whose first fact isn't it.</summary>
		public string Key { get; init; } = "";

		/// <summary><see cref="Key"/>, else a band's last line ("Until 4:15 PM"), else the first fact. Never another product at the same
		/// spot (a fact with a chip): it would read as this one's.</summary>
		public string KeyText =>
			Key.Length > 0 ? Key
			: BandLines.LastOrDefault(l => l.Text.Length > 0)?.Text
				?? Facts.FirstOrDefault(f => !f.HasChip)?.Text ?? "";

		/// <summary><see cref="BandLines"/> in one: "Issued 3:42 PM · until 4:15 PM", with the first one's right end.</summary>
		public MapPopupBandLine ShortBandLine => new(
			string.Join(" · ", BandLines.Select(l => l.Text).Where(t => t.Length > 0).Select((t, i) => i == 0 ? t : char.ToLowerInvariant(t[0]) + t[1..])),
			BandLines.Count > 0 ? BandLines[0].EndText : "");

		/// <summary>The rest of the heading in one line, for a wide one: a band's times and its first right end, else the first three facts.</summary>
		public string WideFacts => string.Join(WideGap, (HasBand
			? BandLines.Select(l => l.Text).Append(ShortBandLine.EndText)
			: Facts.Where(f => !f.HasChip).Take(3).Select(f => f.Text)).Where(t => t.Length > 0));

		/// <summary><see cref="Body"/> without its line breaks: a wide line shows as much of its start as fits.</summary>
		public string WideBody => LineBreaks.Replace(Body, " ").Trim();

		private const string WideGap = "     ";

		private static readonly Regex LineBreaks = new(@"\s+", RegexOptions.Compiled);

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
