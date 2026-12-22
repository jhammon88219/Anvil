using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Anvil.Models
{
	/// <summary>
	/// What one archived NWS bulletin says about one warning: where it is, until when, and the text to read. PastCast's
	/// counterpart of the fields the live CAP feed hands over ready-made.
	/// </summary>
	/// <param name="Area">"Blaine, OK; Dewey, OK", as the live feed writes it; a marine warning's waters; empty when unknown.</param>
	/// <param name="Until">When the warning was to end, as this bulletin put it; null when unknown.</param>
	/// <param name="Text">The paragraphs, hard-wrapped as sent (AlertPopup.Body joins them). Never empty.</param>
	public sealed record WarningBulletin(string Area, DateTimeOffset? Until, string Text)
	{
		// "608 PM CDT Mon May 6 2024": the last line of a bulletin's (or a segment's) heading.
		internal static readonly Regex Issued = new(@"^\s*/?\d{3,4} (AM|PM) [A-Z]{2,5}\b.*\d{4}\s*/?\s*$",
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		private static readonly Regex CodeLine = new(@"^\s*[A-Z0-9>-]+-\s*$", RegexOptions.CultureInvariant);

		private static readonly Regex WarningFor = new(@"^\s*\* .*WARNING FOR\.\.\.\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

		private static readonly Regex Spaces = new(" {2,}", RegexOptions.CultureInvariant);

		/// <summary>
		/// Reads the part about <paramref name="vtecKey"/> ("OUN.TO.W.24"). One statement can speak of several warnings, and can
		/// end a warning in some counties while it goes on in others, each in its own segment (they end with "$$"), so the
		/// segment is picked by its VTEC line, one that does not end the warning first. Null when there is nothing to read.
		/// </summary>
		public static WarningBulletin? Parse(string? raw, string vtecKey)
		{
			if (string.IsNullOrWhiteSpace(raw)) return null;
			var clean = new string(raw.Where(c => c == '\n' || !char.IsControl(c)).ToArray());
			var segments = clean.Split("$$").Select(s => s.Split('\n').ToList()).ToList();

			var about = segments
				.Select(lines => (Lines: lines, At: lines.FindIndex(l => Vtec.Parse(l)?.Key == vtecKey)))
				.Where(s => s.At >= 0)
				.OrderBy(s => Ends(s.Lines[s.At]) ? 1 : 0)
				.ToList();
			// An old bulletin without VTEC (or with a garbled one): all of its first segment.
			var (found, vtecAt) = about.Count > 0 ? about[0] : (segments[0], -1);

			var text = Paragraphs(found.Skip(HeadingEnd(found, vtecAt) + 1));
			if (text.Length == 0) return null;
			var until = vtecAt >= 0 ? Vtec.Parse(found[vtecAt])?.Ends : null;
			return new WarningBulletin(AreaOf(found, vtecAt), until, text);
		}

		// The county codes are the lines right above the VTEC one (there may be several VTEC lines). A marine warning's codes name
		// waters, not counties: those are in its own words, on the line after "* Special Marine Warning for...".
		private static string AreaOf(List<string> lines, int vtecAt)
		{
			var codes = lines.Take(Math.Max(vtecAt, 0)).Reverse()
				.SkipWhile(l => l.TrimStart().StartsWith('/'))
				.TakeWhile(l => CodeLine.IsMatch(l))
				.Reverse();
			if (CountyNames.Area(codes) is { Length: > 0 } counties) return counties;
			var said = lines.FindIndex(l => WarningFor.IsMatch(l));
			return said >= 0 && said + 1 < lines.Count ? lines[said + 1].Trim().TrimEnd('.') : "";
		}

		// The action is the second field: EXP expired, CAN cancelled, UPG replaced by another warning.
		private static bool Ends(string vtecLine) => Regex.IsMatch(vtecLine, @"\.(EXP|CAN|UPG)\.", RegexOptions.CultureInvariant);

		// The heading runs to its time line, which comes soon after the VTEC; without one, to the VTEC line itself.
		private static int HeadingEnd(List<string> lines, int vtecAt)
		{
			for (var i = vtecAt + 1; i < lines.Count && i <= vtecAt + 15; i++)
			{
				if (Issued.IsMatch(lines[i])) return i;
			}
			return vtecAt;
		}

		// Up to "&&" or the polygon's LAT...LON: what follows is for computers. A bullet always starts its own paragraph.
		private static string Paragraphs(IEnumerable<string> lines)
		{
			var kept = new List<string>();
			foreach (var line in lines.Select(l => Spaces.Replace(l.Trim(), " "))
				.TakeWhile(l => l != "&&" && !l.StartsWith("LAT...LON", StringComparison.OrdinalIgnoreCase)))
			{
				var blankBefore = kept.Count == 0 || kept[^1].Length == 0;
				if (line.Length == 0 && blankBefore) continue;
				if (line.StartsWith("* ", StringComparison.Ordinal) && !blankBefore) kept.Add("");
				kept.Add(line);
			}
			return string.Join("\n", kept).Trim();
		}
	}
}
