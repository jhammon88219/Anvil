using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// A storm report's map popup (<see cref="MapPopup"/>), built from the properties of its dot in the cached GeoJSON
	/// (StormReportService writes kind / time / mag / loc / county / st / com), plus the three report types' look.
	/// </summary>
	/// <remarks>
	/// Important: MIRRORS storm-reports.js popupContent and KIND_LAYERS while the MapLibre map still exists: the native map's dots
	/// and card must read the same as the WebView's. The colours are also in DragMoveLayerExpanderStormReportsBody.KindBrush.
	/// </remarks>
	public static class StormReportPopup
	{
		/// <summary>One report type: its key in the file, its name, and its dot colour.</summary>
		public sealed record Kind(string Id, string Label, string Color);

		/// <summary>Tornado (red), wind (blue), hail (green), in drawing order.</summary>
		public static IReadOnlyList<Kind> Kinds { get; } =
		[
			new("torn", "Tornado", "#E51919"),
			new("wind", "Wind", "#1663D8"),
			new("hail", "Hail", "#18A020"),
		];

		/// <summary>
		/// The card for one report. <paramref name="day"/> is the convective day the file is for, which turns SPC's
		/// "HHMM" into a time and date in Settings -> Units; without it the time stays SPC's own "HH:MMZ".
		/// </summary>
		public static MapPopup For(IReadOnlyDictionary<string, object> properties, DateOnly? day)
		{
			string Text(string key) => properties.TryGetValue(key, out var value) ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)?.Trim() ?? "" : "";

			var kindId = Text("kind");
			var kind = Kinds.FirstOrDefault(k => k.Id == kindId) ?? new Kind(kindId, kindId.Length > 0 ? kindId : "Report", "#888888");
			var item = new StormReportItem(kindId, 0, 0, Text("time"), Text("mag"), Text("loc"), Text("county"), Text("st"));

			var mag = item.MagText;
			var title = mag.Length > 0 ? $"{kind.Label} · {mag}" : kind.Label;
			var county = Text("county");
			var place = string.Join(", ", new[] { Text("loc"), county.Length > 0 ? county + " Co." : "", Text("st") }.Where(s => s.Length > 0));

			// A Reports only range's file names each report's own day (StormReportService.EnsureRangeAsync).
			if (DateOnly.TryParseExact(Text("day"), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
					System.Globalization.DateTimeStyles.None, out var own))
				day = own;

			var facts = new List<MapPopupFact>();
			if (place.Length > 0) facts.Add(new MapPopupFact(place));
			if (TimeText(item, day) is { Length: > 0 } time) facts.Add(new MapPopupFact(time));
			return new MapPopup(title, kind.Color, ChipIsRound: true, facts, Body: Text("com"))
			{
				Key = day is { } d && item.TimeOn(d) is { } moment ? UnitFormat.Clock(moment) : item.TimeText,
			};
		}

		/// <summary>The report's real moment (its "time" on its convective day: the file's own "day", else
		/// <paramref name="day"/>), or null when either is unknown. "Load radar here" centres its window on it.</summary>
		public static DateTimeOffset? MomentOf(IReadOnlyDictionary<string, object> properties, DateOnly? day)
		{
			string Text(string key) => properties.TryGetValue(key, out var value) ? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)?.Trim() ?? "" : "";
			if (DateOnly.TryParseExact(Text("day"), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
					System.Globalization.DateTimeStyles.None, out var own))
				day = own;
			var item = new StormReportItem(Text("kind"), 0, 0, Text("time"), "", "", "", "");
			return day is { } d ? item.TimeOn(d) : null;
		}

		// "3:14 PM, May 20, 2013" in Settings -> Units, or SPC's "20:14Z" when the day is unknown.
		private static string TimeText(StormReportItem item, DateOnly? day)
		{
			if (item.Time.Length == 0) return "";
			if (day is { } d && item.TimeOn(d) is { } moment)
				return $"{UnitFormat.Clock(moment)} · {UnitFormat.DateFull(moment)}";
			return item.TimeText;
		}
	}
}
