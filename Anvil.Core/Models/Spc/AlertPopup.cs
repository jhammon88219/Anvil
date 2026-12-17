using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Anvil.Services;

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
	/// The map popup (<see cref="MapPopup"/>) for a click on a warning polygon: its header's three lines and its text. Built from
	/// the properties WarningService writes on each polygon of its cache file (prod_type, phenom, sent, expiration, area, threat,
	/// vtec_key, description, instruction).
	/// </summary>
	/// <remarks>
	/// The header (the user's layout, 2026-12-17; canvas "Anvil - clickable warning/watch polygons", board F, look 2), all of it on
	/// the hazard's band:
	///   "TOR - Stutsman, ND"        what and where; more than one county: "SVR - Benson, ND +4 more"
	///   "Issued 10:29 PM"           right end: the damage threat, only when raised ("Considerable")
	///   "Until 11:00 PM"            right end: the warning's id ("BIS.TO.W.12")
	/// Important: a polygon with no <c>description</c> (an earlier run's cache file, or a source that carries no text yet)
	/// has no card, so a click on it falls through to whatever lies under it.
	/// The band wears the hazard's colours as the NowCast tiles do (DATA literals: the tile XAML's BandFill / Ink).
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

		// The short tag the title starts with.
		private static readonly Dictionary<string, string> Tags = new()
		{
			["TO"] = "TOR", ["SV"] = "SVR", ["FF"] = "FFW", ["MA"] = "SMW", ["SQ"] = "SQW", ["DS"] = "DSW",
		};

		private static readonly Regex SingleBreak = new(@"(?<!\n)\n(?!\n)", RegexOptions.Compiled);

		/// <summary>The card for one warning, or null when it has no text.</summary>
		public static MapPopup? For(IReadOnlyDictionary<string, object> warning)
		{
			string Text(string key) =>
				warning.TryGetValue(key, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "" : "";

			if (Text("description").Length == 0) return null;
			var phenom = Text("phenom");
			var look = Looks.GetValueOrDefault(phenom, Fallback);
			var tag = Tags.GetValueOrDefault(phenom, Text("prod_type") is { Length: > 0 } product ? product : "Warning");
			var place = Place(Text("area"));
			// "radar indicated" and the like are the base case: only a raised threat is worth a place in the header.
			var threat = Text("threat");
			var raised = WarningService.ThreatTier(threat) > 0 ? char.ToUpperInvariant(threat[0]) + threat[1..] : "";

			return new MapPopup(place.Length > 0 ? $"{tag} - {place}" : tag, look.Ink, ChipIsRound: false, Facts: [],
				Body: Body(Text("description"), Text("instruction")))
			{
				BandFill = look.Band,
				BandInk = look.Ink,
				BandLines =
				[
					new MapPopupBandLine(TimeText("Issued", Text("sent")), raised),
					new MapPopupBandLine(TimeText("Until", Text("expiration")), Text("vtec_key")),
				],
				CanDock = true,
				BodyMaxHeight = 300,
			};
		}

		/// <summary>The body while the bulletin is on its way, and when it did not come.</summary>
		public const string GettingText = "Getting the NWS text...";

		public const string NoText = "The NWS text could not be loaded. Click the warning again to retry.";

		/// <summary>
		/// PastCast's card for a clicked warning. Its file (PastAlertService) has no text and no place, only the id of the bulletin
		/// that has them, so the card is made twice: at the click with <see cref="GettingText"/>, and again with the
		/// <paramref name="bulletin"/>, or <see cref="NoText"/> when it did not come.
		/// </summary>
		public static MapPopup ForPast(PastWarningClick warning, WarningBulletin? bulletin, string textWithout)
		{
			var p = new Dictionary<string, object>(warning.Properties) { ["description"] = bulletin?.Text ?? textWithout };
			if (bulletin is not null)
			{
				p["area"] = bulletin.Area;
				if (bulletin.Until is { } until) p["expiration"] = until.ToString("o", CultureInfo.InvariantCulture);
			}
			return For(p)!;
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

		// "Cleveland, OK; McClain, OK; Grady, OK" -> "Cleveland, OK +2 more": the header has one line for it, and the text under it
		// names them all.
		private static string Place(string area)
		{
			var places = area.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
			return places.Length switch
			{
				0 => "",
				1 => places[0],
				_ => $"{places[0]} +{places.Length - 1} more",
			};
		}

		// "Issued 5:58 PM" in Settings -> Units; empty when the time is not known (yet).
		private static string TimeText(string label, string time) =>
			DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
				? $"{label} {UnitFormat.Clock(at)}"
				: "";
	}
}
