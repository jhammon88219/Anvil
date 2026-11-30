using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// A damage survey mark's map popup (<see cref="MapPopup"/>): a survey point, a tornado track or a damage area, built
	/// from the properties DamageSurveyService writes on each feature (layer, ef, lbl, tef, tlbl, wind, t0, t1, name, wfo,
	/// len, wid, inj, fat, com, dmg, dod, src), plus the EF colours the marks are drawn in.
	/// </summary>
	/// <remarks>
	/// Important: MIRRORS damage-surveys.js popupContent and EF_COLORS while the MapLibre map still exists; the colours are
	/// also the swatches in TemporalPanePastCastContent.xaml. The colours are DATA: the DAT viewer's own polygon renderer.
	/// The card uses labelled rows (Where, When, Path, Toll), the user's option B from the 2026-11-30 mock-up.
	/// </remarks>
	public static class DamageSurveyPopup
	{
		/// <summary>One EF class: the <c>ef</c> values it covers and its colour, lowest rating first (the drawing order).</summary>
		public sealed record EfClass(string Id, string[] Values, string Color);

		/// <summary>The DAT renderer's classes. <see cref="Unknown"/> takes every other value ("N/A").</summary>
		public static IReadOnlyList<EfClass> EfClasses { get; } =
		[
			new("efu", ["EFU"], "#9C9C9C"),
			new("ef0", ["EF0"], "#00FFC5"),
			new("ef1", ["EF1"], "#55FF00"),
			new("ef2", ["EF2"], "#FFFF00"),
			new("ef3", ["EF3", "EF3+"], "#E69800"),
			new("ef4", ["EF4"], "#E60000"),
			new("ef5", ["EF5"], "#A80084"),
		];

		/// <summary>Any rating not in <see cref="EfClasses"/>: unrated.</summary>
		public static EfClass Unknown { get; } = new("na", [], "#BEE8FF");

		public static string ColorOf(string ef) => (EfClasses.FirstOrDefault(c => c.Values.Contains(ef)) ?? Unknown).Color;

		/// <summary>The card for one mark. <paramref name="distanceUnit"/> is Settings' ground distance (DistanceUnits).</summary>
		public static MapPopup For(IReadOnlyDictionary<string, object> p, string? distanceUnit)
		{
			string Text(string key) => p.TryGetValue(key, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "" : "";
			double Number(string key) => p.TryGetValue(key, out var v) && v is IConvertible c ? c.ToDouble(CultureInfo.InvariantCulture) : 0;

			var ef = Text("ef");
			var rating = Text("lbl") is { Length: > 0 } lbl ? lbl : RatingWord(ef);
			var wind = Number("wind") > 0 ? " · " + UnitFormat.SpeedFromMph(Number("wind")) : "";
			var where = string.Join(" · ", new[] { Text("name"), Text("wfo") }.Where(s => s.Length > 0));
			var when = Span((long)Number("t0"), (long)Number("t1"));
			var size = Size(Number("len"), Number("wid"), distanceUnit);
			var toll = Toll((int)Number("fat"), (int)Number("inj"));

			string title;
			var facts = new List<MapPopupFact>();
			void Add(string label, string text) { if (text.Length > 0) facts.Add(new MapPopupFact(text, label)); }

			switch (Text("layer"))
			{
				case "point":
					title = $"{rating} damage{wind}";
					Add("Damage", Text("dmg"));
					Add("Degree", Text("dod"));
					Add("Where", where);
					Add("When", when);
					break;
				case "track":
					title = $"{rating} tornado{wind}";
					Add("Where", where);
					Add("When", when);
					Add("Path", size);
					Add("Toll", toll);
					break;
				default:
					title = $"{rating} damage area";
					// A polygon linked to its track carries the tornado's rating and numbers: say whose they are.
					var linked = Text("tef").Length > 0;
					if (linked)
					{
						var trackRating = Text("tlbl") is { Length: > 0 } tlbl ? tlbl : RatingWord(Text("tef"));
						Add("Tornado", $"{trackRating} tornado" + (wind.Length > 0 ? wind + " peak" : ""));
					}
					Add("Where", where);
					Add("When", when);
					if (linked)
					{
						Add("Path", size);
						Add("Toll", toll);
					}
					break;
			}

			var source = Text("src") == "se"
				? "NCEI Storm Events · path is straight within each county"
				: "NWS Damage Assessment Toolkit";
			return new MapPopup(title, ColorOf(ef), ChipIsRound: false, facts, Body: Text("com"), Source: source);
		}

		private static string RatingWord(string ef) => ef is "" or "N/A" ? "Unrated" : ef;

		// "May 6, 2024 · 9:12 PM–10:07 PM", the date again when the end is another day, or one instant when start = end.
		private static string Span(long t0, long t1)
		{
			if (t0 <= 0) return "";
			var start = DateTimeOffset.FromUnixTimeMilliseconds(t0);
			var head = $"{UnitFormat.DateFull(start)} · {UnitFormat.Clock(start)}";
			if (t1 <= t0) return head;
			var end = DateTimeOffset.FromUnixTimeMilliseconds(t1);
			var sameDay = UnitFormat.DateFull(start) == UnitFormat.DateFull(end);
			return head + "–" + (sameDay ? "" : UnitFormat.DateFull(end) + " · ") + UnitFormat.Clock(end);
		}

		// "40.8 mi · 1,700 yd wide": length in the ground distance unit, width in yards with miles, else metres.
		private static string Size(double miles, double yards, string? distanceUnit)
		{
			var parts = new List<string>();
			if (miles > 0) parts.Add(DistanceUnits.Format(miles * 1609.344, distanceUnit));
			if (yards > 0)
			{
				parts.Add(DistanceUnits.Normalize(distanceUnit) == DistanceUnits.Miles
					? Math.Round(yards).ToString("N0", CultureInfo.CurrentCulture) + " yd wide"
					: Math.Round(yards * 0.9144).ToString("N0", CultureInfo.CurrentCulture) + " m wide");
			}
			return string.Join(" · ", parts);
		}

		private static string Toll(int deaths, int injured)
		{
			var parts = new List<string>();
			if (deaths > 0) parts.Add(deaths == 1 ? "1 death" : $"{deaths} deaths");
			if (injured > 0) parts.Add($"{injured} injured");
			return string.Join(" · ", parts);
		}
	}
}
