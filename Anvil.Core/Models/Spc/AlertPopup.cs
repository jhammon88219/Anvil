using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Anvil.Models
{
	/// <summary>A PastCast warning polygon under a click: its file's properties, with the two that find its text.</summary>
	public sealed record PastWarningClick(IReadOnlyDictionary<string, object> Properties, string VtecKey, string ProductId)
	{
		/// <summary>Null for a polygon that is not a PastCast warning (NowCast's has no product_id, a watch neither).</summary>
		public static PastWarningClick? From(IReadOnlyDictionary<string, object> properties) =>
			properties.TryGetValue("product_id", out var id) && properties.TryGetValue("vtec_key", out var key)
				? new PastWarningClick(properties, key as string ?? "", id as string ?? "")
				: null;
	}

	/// <summary>
	/// The map popup (<see cref="MapPopup"/>) for a click on warning polygons: the topmost warning's text, the others at
	/// that spot as chip rows. Built from the properties WarningService writes on each polygon of its cache file
	/// (prod_type, phenom, cap_id, sent, expiration, area, threat, vtec_key, sender, description, instruction).
	/// </summary>
	/// <remarks>
	/// Important: a polygon with no <c>description</c> (an earlier run's cache file, or a source that carries no text yet)
	/// is left out, so a click on it falls through to whatever lies under it instead of opening an empty card.
	/// The header band wears the hazard's colours as the NowCast tiles do (DATA literals: the tile XAML's BandFill / Ink).
	/// </remarks>
	public static class AlertPopup
	{
		// The tiles' band pair per phenom: the deep band and the bright ink (TemporalPaneNowCastContent.xaml).
		private static readonly Dictionary<string, (string Band, string Ink)> Looks = new()
		{
			["TO"] = ("#610000", "#FF0000"),
			["SV"] = ("#613F00", "#FFA500"),
			["FF"] = ("#8B0000", "#FF8A8A"),
			["MA"] = ("#613F00", "#FFA500"),
			["SQ"] = ("#4C0833", "#C71585"),
			["DS"] = ("#61574A", "#FFE4C4"),
		};

		private static readonly (string Band, string Ink) Fallback = ("#3A3A3A", "#E0E0E0");

		// The short tag beside the VTEC key ("TOR OUN.TO.W.24").
		private static readonly Dictionary<string, string> Tags = new()
		{
			["TO"] = "TOR", ["SV"] = "SVR", ["FF"] = "FFW", ["MA"] = "SMW", ["SQ"] = "SQW", ["DS"] = "DSW",
		};

		private static readonly Regex SingleBreak = new(@"(?<!\n)\n(?!\n)", RegexOptions.Compiled);

		/// <summary>
		/// The card for the warnings under a click, topmost first (several polygons of one warning count once). Null when
		/// none of them has text.
		/// </summary>
		public static MapPopup? For(IEnumerable<IReadOnlyDictionary<string, object>> alerts)
		{
			static string Text(IReadOnlyDictionary<string, object> p, string key) =>
				p.TryGetValue(key, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "" : "";

			var found = alerts
				.Where(a => Text(a, "description").Length > 0)
				.GroupBy(a => Text(a, "cap_id"))
				.Select(g => g.First())
				.ToList();
			if (found.Count == 0) return null;

			var top = found[0];
			var phenom = Text(top, "phenom");
			var look = Looks.GetValueOrDefault(phenom, Fallback);
			var title = Text(top, "prod_type") is { Length: > 0 } t ? t : "Warning";

			var facts = new List<MapPopupFact>();
			var when = WhenText(Text(top, "sender"), Text(top, "sent"), Text(top, "expiration"));
			if (when.Length > 0) facts.Add(new MapPopupFact(when));
			if (Text(top, "area") is { Length: > 0 } area) facts.Add(new MapPopupFact(area));
			if (Text(top, "vtec_key") is { Length: > 0 } key)
				facts.Add(new MapPopupFact(key, Label: Tags.GetValueOrDefault(phenom, phenom)));
			if (Text(top, "threat") is { Length: > 0 } threat)
				facts.Add(new MapPopupFact(char.ToUpperInvariant(threat[0]) + threat[1..], Label: "Threat"));
			foreach (var other in found.Skip(1))
			{
				var otherLook = Looks.GetValueOrDefault(Text(other, "phenom"), Fallback);
				facts.Add(new MapPopupFact("Also here: " + Text(other, "prod_type"), ChipColor: otherLook.Ink));
			}

			var body = Body(Text(top, "description"), Text(top, "instruction"));
			return new MapPopup(title, look.Ink, ChipIsRound: false, facts, Body: body)
			{
				BandFill = look.Band,
				BandInk = look.Ink,
				CanDock = true,
				BodyMaxHeight = 300,
			};
		}

		/// <summary>The body while the bulletin is on its way, and when it did not come.</summary>
		public const string GettingText = "Getting the NWS text...";

		public const string NoText = "The NWS text could not be loaded. Click the warning again to retry.";

		/// <summary>
		/// PastCast's card for the warnings under a click, topmost first. Their file (PastAlertService) has no text, only the id of
		/// the bulletin that has it, so the card is made twice: at the click with <see cref="GettingText"/>, and again with the
		/// <paramref name="bulletin"/> of the topmost one, or <see cref="NoText"/>. Null when nothing there is a past warning.
		/// </summary>
		public static MapPopup? ForPast(IReadOnlyList<PastWarningClick> warnings, WarningBulletin? bulletin, string textWithout)
		{
			return For(warnings.Select((w, i) =>
			{
				var p = new Dictionary<string, object>(w.Properties)
				{
					// One warning has many polygon versions: the key groups them, as the CAP id does for the live ones.
					["cap_id"] = w.VtecKey,
					["description"] = i == 0 && bulletin is not null ? bulletin.Text : textWithout,
				};
				if (i == 0 && bulletin is not null)
				{
					p["sender"] = bulletin.Sender;
					if (bulletin.Until is { } until) p["expiration"] = until.ToString("o", CultureInfo.InvariantCulture);
				}
				return p;
			}));
		}

		/// <summary>
		/// CAP hard-wraps its text at about 70 columns, one newline inside a paragraph and two between paragraphs. A card
		/// wraps to its own width, so the single newlines go and the blank lines stay. The instruction follows as its own paragraph.
		/// </summary>
		internal static string Body(string description, string instruction)
		{
			var text = SingleBreak.Replace(description.Replace("\r\n", "\n"), " ").Trim();
			if (instruction.Length == 0) return text;
			return text + "\n\n" + SingleBreak.Replace(instruction.Replace("\r\n", "\n"), " ").Trim();
		}

		// "NWS Norman OK - issued 5:58 PM - until 6:45 PM": whichever parts are known, in Settings -> Units.
		private static string WhenText(string sender, string sent, string expiration)
		{
			var parts = new List<string>();
			if (sender.Length > 0) parts.Add(sender);
			if (DateTimeOffset.TryParse(sent, CultureInfo.InvariantCulture, DateTimeStyles.None, out var issued))
				parts.Add("issued " + UnitFormat.Clock(issued));
			if (DateTimeOffset.TryParse(expiration, CultureInfo.InvariantCulture, DateTimeStyles.None, out var until))
				parts.Add("until " + UnitFormat.Clock(until));
			return string.Join(" · ", parts);
		}
	}
}
