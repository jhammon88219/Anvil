using System;
using System.Collections.Generic;
using System.Globalization;

namespace Anvil.Models
{
	/// <summary>A tornado or severe thunderstorm watch under a click: which one it is, and what its file knows of its times.</summary>
	/// <param name="Year">The year its number belongs to; null in NowCast, whose file does not say.</param>
	public sealed record WatchClick(WatchMark Mark, int Number, int? Year, DateTimeOffset? Issued, DateTimeOffset? Until)
	{
		/// <summary>Null for anything else, a flood watch included: those are the local offices' and have no text here yet.</summary>
		public static WatchClick? From(string source, IReadOnlyDictionary<string, object> properties)
		{
			var phenom = MarkText.Of(properties, "phenom");
			if (phenom is not ("TO" or "SV")) return null;

			// PastCast: "TO.A.191.2013", with its times in Unix ms.
			var key = MarkText.Of(properties, "key");
			if (key.Split('.') is [_, "A", var etn, var vtecYear] && Whole(etn) is { } number && Whole(vtecYear) is { } year)
				return new WatchClick(new WatchMark(source, phenom, "key", key), number, year, Time("t0"), Time("t1"));

			// NowCast: the number alone, and when the watch ends.
			var live = MarkText.Of(properties, "event");
			return Whole(live) is { } liveNumber
				? new WatchClick(new WatchMark(source, phenom, "event", live), liveNumber, null, null,
					DateTimeOffset.TryParse(MarkText.Of(properties, "expiration"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var end) ? end : null)
				: null;

			static int? Whole(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
			DateTimeOffset? Time(string name) =>
				properties.TryGetValue(name, out var value) && value is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
		}
	}

	/// <summary>
	/// The map popup (<see cref="MapPopup"/>) for a click on a watch, laid out as a warning's (<see cref="AlertPopup"/>):
	///   "Tornado watch 191"
	///   "Issued 1:10 PM"       right end: "PDS", only for a particularly dangerous situation
	///   "Until 10:00 PM"       right end: its states ("AR, OK, TX")
	/// then SPC's probabilities as three rows of facts (tornado, wind, hail), and its text.
	/// </summary>
	public static class WatchPopup
	{
		// A deep band and a bright ink, as the warnings': the ink is the watch's colour on the map (WatchesViewModel).
		private static readonly (string Band, string Ink) Tornado = ("#616100", "#FFFF00");
		private static readonly (string Band, string Ink) Severe = ("#532B38", "#DB7093");

		/// <summary>The body while the text is on its way, when it did not come, and when there is none to get.</summary>
		public const string GettingText = "Getting the SPC text...";

		public const string NoText = "The SPC text could not be loaded. Click the watch again to retry.";

		public const string NotArchived = "The archive has no text for this watch. It starts in 2006.";

		/// <summary>The card while its text is fetched.</summary>
		public static MapPopup Waiting(WatchClick watch) => Make(watch, null, null, GettingText, watch.Issued);

		/// <summary>The card with its text. Null = it could not be fetched.</summary>
		public static MapPopup For(WatchClick watch, WatchText? text)
		{
			if (text is null) return Make(watch, null, null, NoText, watch.Issued);
			var bulletin = WatchBulletin.Parse(text.Bulletin, text.Issued);
			return Make(watch, bulletin, WatchProbabilities.Parse(text.Probabilities), bulletin?.Text ?? NotArchived, text.Issued);
		}

		private static MapPopup Make(WatchClick watch, WatchBulletin? bulletin, WatchProbabilities? odds, string body, DateTimeOffset? issued)
		{
			var isTornado = watch.Mark.Phenom == "TO";
			var look = isTornado ? Tornado : Severe;
			return new MapPopup($"{(isTornado ? "Tornado" : "Severe thunderstorm")} watch {watch.Number}", look.Ink, ChipIsRound: false,
				Facts: odds is null ? [] : Facts(odds), Body: body)
			{
				BandFill = look.Band,
				BandInk = look.Ink,
				BandLines =
				[
					new MapPopupBandLine(TimeText("Issued", issued), bulletin?.IsParticularlyDangerous == true ? "PDS" : ""),
					new MapPopupBandLine(TimeText("Until", bulletin?.Until ?? watch.Until), bulletin?.States ?? ""),
				],
				CanDock = true,
				Mark = watch.Mark,
			};
		}

		// The table's own wording, shortened. Its limits are 65 knots and 2 inches.
		private static List<MapPopupFact> Facts(WatchProbabilities p) =>
		[
			new($"{p.Tornadoes} for 2 or more, {p.StrongTornadoes} for a strong one ({p.StrongScale})", "Tornado"),
			new($"{p.Wind} for 10 or more reports, {p.SignificantWind} for gusts of {UnitFormat.SpeedFromKt(65)} or more", "Wind"),
			new($"{p.Hail} for 10 or more reports, {p.SignificantHail} for {UnitFormat.HailFromInches(2)} or larger", "Hail"),
		];

		private static string TimeText(string label, DateTimeOffset? time) => time is { } at ? $"{label} {UnitFormat.Clock(at)}" : "";
	}
}
