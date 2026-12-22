using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Anvil.Models
{
	/// <summary>What the archive has of one watch: SPC's bulletin (SEL) and its probability table (WWP), both as sent.</summary>
	/// <param name="Issued">When the watch was issued.</param>
	/// <param name="Bulletin">Empty when the archive has none (watches before 2006).</param>
	/// <param name="Probabilities">Empty when the archive has none.</param>
	public sealed record WatchText(DateTimeOffset Issued, string Bulletin, string Probabilities);

	/// <summary>What SPC's public watch bulletin (SEL) says, ready for a card.</summary>
	/// <param name="Text">Its paragraphs, unwrapped, the listed areas and threats one to a line. Never empty.</param>
	/// <param name="States">"KS, OK, TX"; empty when unknown. Coastal waters are left out.</param>
	/// <param name="Until">When the watch was to end, as issued; null when unknown.</param>
	/// <param name="IsParticularlyDangerous">SPC's "particularly dangerous situation" (PDS).</param>
	public sealed record WatchBulletin(string Text, string States, DateTimeOffset? Until, bool IsParticularlyDangerous)
	{
		// "ARZ000-OKZ000-TXZ000-210300-": the states, then the day and time (UTC) the watch ends. It can take several lines.
		private static readonly Regex StateCode = new(@"\b([A-Z]{2})[CZ]\d{3}-", RegexOptions.CultureInvariant);
		private static readonly Regex EndCode = new(@"-(\d{2})(\d{2})(\d{2})-\s*$", RegexOptions.CultureInvariant);

		// The codes that name waters, not a state.
		private static readonly HashSet<string> Waters =
			["AM", "AN", "CW", "GM", "LC", "LE", "LH", "LM", "LO", "LS", "PH", "PK", "PM", "PS", "PZ", "SL"];

		// The bullets that are lists: each item is on a line of its own, indented by two; a wrapped item goes on indented further.
		private static readonly Regex ListBullet = new(@"^\* .*(PORTIONS OF|THREATS INCLUDE)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		/// <summary>Null when there is nothing to read.</summary>
		public static WatchBulletin? Parse(string? raw, DateTimeOffset issued)
		{
			if (string.IsNullOrWhiteSpace(raw)) return null;
			var lines = new string(raw.Where(c => c == '\n' || !char.IsControl(c)).ToArray()).Split('\n').ToList();
			var heading = lines.FindIndex(l => WarningBulletin.Issued.IsMatch(l));
			if (heading < 0) return null;

			var said = lines.Skip(heading + 1).ToList();
			var end = said.FindIndex(l => l.Trim() == "&&");
			var paragraphs = Paragraphs(end < 0 ? said : said.Take(end));
			// After the "&&" come other watches and aviation notes; but bulletins up to the 2010s have their DISCUSSION there.
			if (end >= 0)
				paragraphs.AddRange(Paragraphs(said.Skip(end + 1)).Where(p => p.StartsWith("DISCUSSION...", StringComparison.OrdinalIgnoreCase)));
			if (paragraphs.Count == 0) return null;

			var text = string.Join("\n\n", paragraphs);
			var codes = lines.Take(heading).Where(l => StateCode.IsMatch(l) || EndCode.IsMatch(l)).ToList();
			var states = codes.SelectMany(l => StateCode.Matches(l)).Select(m => m.Groups[1].Value).Where(s => !Waters.Contains(s)).Distinct();
			return new WatchBulletin(text, string.Join(", ", states), EndOf(codes, issued),
				text.Contains("PARTICULARLY DANGEROUS SITUATION", StringComparison.OrdinalIgnoreCase));
		}

		// The code has no month: it is the first such day and time after the watch was issued (watches last hours).
		private static DateTimeOffset? EndOf(List<string> codes, DateTimeOffset issued)
		{
			if (codes.Select(l => EndCode.Match(l)).LastOrDefault(m => m.Success) is not { } match) return null;
			int Part(int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
			var from = issued.ToUniversalTime();
			for (var day = 0; day <= 2; day++)
			{
				var date = from.Date.AddDays(day);
				if (date.Day != Part(1)) continue;
				var until = new DateTimeOffset(date, TimeSpan.Zero).AddHours(Part(2)).AddMinutes(Part(3));
				if (until > from) return until;
			}
			return null;
		}

		private static List<string> Paragraphs(IEnumerable<string> lines)
		{
			var paragraphs = new List<string>();
			var open = new List<string>();
			foreach (var line in lines.Append(""))
			{
				var isBullet = line.StartsWith("* ", StringComparison.Ordinal);
				if ((line.Trim().Length == 0 || isBullet) && open.Count > 0)
				{
					paragraphs.Add(Join(open));
					open.Clear();
				}
				if (line.Trim().Length > 0) open.Add(line);
			}
			return paragraphs;
		}

		private static string Join(List<string> lines)
		{
			if (!ListBullet.IsMatch(lines[0])) return string.Join(" ", lines.Select(l => l.Trim()));
			var text = lines[0].Trim();
			foreach (var line in lines.Skip(1))
			{
				var isItem = line.Length - line.TrimStart().Length <= 2;
				text += (isItem ? "\n- " : " ") + line.Trim();
			}
			return text;
		}
	}

	/// <summary>SPC's probability table of one watch (WWP). Each is as printed, without a leading zero: "40%", "&lt;5%", "&gt;95%".</summary>
	/// <param name="StrongScale">"EF2+", or "F2+" in the years before the EF scale.</param>
	public sealed record WatchProbabilities(string Tornadoes, string StrongTornadoes, string StrongScale,
		string Wind, string SignificantWind, string Hail, string SignificantHail)
	{
		/// <summary>Null when the table is missing or any of its rows is.</summary>
		public static WatchProbabilities? Parse(string? raw)
		{
			if (string.IsNullOrWhiteSpace(raw)) return null;
			string? Row(string label)
			{
				var match = Regex.Match(raw, label + @"[^:\n]*:\s*([<>]?)\s*0?(\d+)%", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
				return match.Success ? $"{match.Groups[1].Value}{match.Groups[2].Value}%" : null;
			}

			return Row("PROB OF 2 OR MORE TORNADOES") is { } tornadoes && Row("PROB OF 1 OR MORE STRONG") is { } strong
				&& Row("PROB OF 10 OR MORE SEVERE WIND") is { } wind && Row("PROB OF 1 OR MORE WIND") is { } bigWind
				&& Row("PROB OF 10 OR MORE SEVERE HAIL") is { } hail && Row("PROB OF 1 OR MORE HAIL") is { } bigHail
				? new WatchProbabilities(tornadoes, strong, raw.Contains("/EF2", StringComparison.OrdinalIgnoreCase) ? "EF2+" : "F2+",
					wind, bigWind, hail, bigHail)
				: null;
		}
	}
}
