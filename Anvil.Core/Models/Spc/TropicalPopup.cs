using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// The map popup (<see cref="MapPopup"/>) for a click on tropical zones: every product in effect at that spot, most
	/// important first. Built from the properties TropicalService writes on each zone (pid, prio, fill, name, storm, wfo).
	/// </summary>
	/// <remarks>
	/// Important: MIRRORS tropical.js popupContent while the MapLibre map still exists. The first product is the title, in
	/// its own colour; the others follow as chip rows; the issuing office is the source line.
	/// </remarks>
	public static class TropicalPopup
	{
		/// <summary>The card for the zones under a click (several zones of one product count once). Null when there are none.</summary>
		public static MapPopup? For(IEnumerable<IReadOnlyDictionary<string, object>> zones)
		{
			static string Text(IReadOnlyDictionary<string, object> p, string key) =>
				p.TryGetValue(key, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture)?.Trim() ?? "" : "";
			static double Priority(IReadOnlyDictionary<string, object> p) =>
				p.TryGetValue("prio", out var v) && v is IConvertible c ? c.ToDouble(CultureInfo.InvariantCulture) : double.MaxValue;

			var products = zones
				.GroupBy(z => Text(z, "pid"))
				.Select(g => g.First())
				.OrderBy(Priority)
				.ToList();
			if (products.Count == 0) return null;

			var top = products[0];
			var facts = new List<MapPopupFact>();
			if (Text(top, "storm") is { Length: > 0 } storm) facts.Add(new MapPopupFact(storm));
			facts.AddRange(products.Skip(1).Select(p => new MapPopupFact(Text(p, "name"), ChipColor: Text(p, "fill"))));
			return new MapPopup(Text(top, "name"), Text(top, "fill"), ChipIsRound: false, facts, Source: OfficeOf(Text(top, "wfo")));
		}

		// "NWS Mobile" for a known coastal office, the bare id otherwise, and NHC when no office issued it.
		private static string OfficeOf(string wfo) =>
			wfo.Length == 0 ? "National Hurricane Center" : Offices.TryGetValue(wfo, out var name) ? "NWS " + name : wfo;

		private static readonly Dictionary<string, string> Offices = new()
		{
			["KLIX"] = "New Orleans", ["KMOB"] = "Mobile", ["KTAE"] = "Tallahassee", ["KTBW"] = "Tampa Bay", ["KMFL"] = "Miami",
			["KKEY"] = "Key West", ["KMLB"] = "Melbourne", ["KJAX"] = "Jacksonville", ["KCHS"] = "Charleston", ["KILM"] = "Wilmington",
			["KMHX"] = "Newport/Morehead City", ["KAKQ"] = "Wakefield", ["KLWX"] = "Baltimore/Washington", ["KPHI"] = "Mount Holly",
			["KOKX"] = "New York", ["KBOX"] = "Boston", ["KGYX"] = "Gray", ["KCAR"] = "Caribou", ["KLCH"] = "Lake Charles",
			["KHGX"] = "Houston", ["KCRP"] = "Corpus Christi", ["KBRO"] = "Brownsville", ["TJSJ"] = "San Juan", ["PHFO"] = "Honolulu",
			["PGUM"] = "Guam",
		};
	}
}
