using System.Collections.Generic;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// One row of the SPC endpoint table: which product, which day, where to fetch it.
	/// <see cref="FallbackUrl"/> is tried only if <see cref="PrimaryUrl"/> fails.
	/// </summary>
	public record SpcOutlookEndpoint(
		string Id,
		int Day,
		SpcOutlookType Type,
		string DisplayName,
		string PrimaryUrl,
		string? FallbackUrl);

	/// <summary>
	/// THE EDITABLE ENDPOINT TABLE. All SPC source URLs live here, one row per product,
	/// so URLs can be corrected in one place without touching fetch logic.
	///
	/// Defaults use SPC's own "cake layer" (.lyr.geojson) latest-named files. Rows
	/// marked VERIFY have filenames/params not confirmed live (chiefly fire weather and
	/// the IEM fallback query string); if a fetch 404s, fix the URL here. IEM's outlook
	/// service is the documented fallback.
	/// </summary>
	public static class SpcOutlookCatalog
	{
		private const string Spc = "https://www.spc.noaa.gov/products/outlook/";

		// Fire weather isn't published as GeoJSON on spc.noaa.gov (images only), so it
		// comes from NOAA's ArcGIS SPC_firewx MapServer as a per-layer GeoJSON query.
		// Each day is a group layer. outSR=4326 forces WGS84 lon/lat for MapLibre.
		//
		// Important: THE SUB-LAYER ORDER FLIPS AFTER DAY 2, and reading it wrong is silent - you get real
		// polygons for the wrong product. Days 1-2 are [outlook, dry thunderstorm], so the outlook is
		// the FIRST sub-layer (1, 4). Days 3-8 are [dry thunderstorm, winds and low humidity], so the
		// outlook is the SECOND (8, 11, 14, 17, 20, 23). This list read 7, 10, 13, ... until 2026-09
		// and was therefore serving DRY-THUNDERSTORM areas as the days 3-8 fire outlook.
		// Important: The two are also different PRODUCTS, not one scale over more days: days 1-2 are categorical
		// (Elevated / Critical / Extreme, keyed on dn), days 3-8 are probabilistic (Marginal 40% /
		// Critical 70%, keyed on a label string) - which is why SpcOutlookType keeps them apart and
		// SpcRiskCatalog carries a separate scale for each.
		private const string ArcFire = "https://mapservices.weather.noaa.gov/vector/rest/services/fire_weather/SPC_firewx/MapServer/";
		private const string ArcQuery = "/query?where=1%3D1&outFields=*&outSR=4326&f=geojson";

		public static IReadOnlyList<SpcOutlookEndpoint> All { get; } = new[]
		{
			// ---- Convective categorical (Day 1-3) ------------------------------
			new SpcOutlookEndpoint("day1-categorical", 1, SpcOutlookType.Categorical, "Day 1 Categorical", Spc + "day1otlk_cat.lyr.geojson", null),
			new SpcOutlookEndpoint("day2-categorical", 2, SpcOutlookType.Categorical, "Day 2 Categorical", Spc + "day2otlk_cat.lyr.geojson", null),
			new SpcOutlookEndpoint("day3-categorical", 3, SpcOutlookType.Categorical, "Day 3 Categorical", Spc + "day3otlk_cat.lyr.geojson", null),

			// ---- Convective probabilistic tornado/wind/hail (Day 1-2) ----------
			new SpcOutlookEndpoint("day1-tornado", 1, SpcOutlookType.Tornado, "Day 1 Tornado", Spc + "day1otlk_torn.lyr.geojson", null),
			new SpcOutlookEndpoint("day1-wind",    1, SpcOutlookType.Wind,    "Day 1 Wind",    Spc + "day1otlk_wind.lyr.geojson", null),
			new SpcOutlookEndpoint("day1-hail",    1, SpcOutlookType.Hail,    "Day 1 Hail",    Spc + "day1otlk_hail.lyr.geojson", null),
			new SpcOutlookEndpoint("day2-tornado", 2, SpcOutlookType.Tornado, "Day 2 Tornado", Spc + "day2otlk_torn.lyr.geojson", null),
			new SpcOutlookEndpoint("day2-wind",    2, SpcOutlookType.Wind,    "Day 2 Wind",    Spc + "day2otlk_wind.lyr.geojson", null),
			new SpcOutlookEndpoint("day2-hail",    2, SpcOutlookType.Hail,    "Day 2 Hail",    Spc + "day2otlk_hail.lyr.geojson", null),

			// ---- Convective combined probabilistic (Day 3) ---------------------
			new SpcOutlookEndpoint("day3-probabilistic", 3, SpcOutlookType.ProbabilisticCombined, "Day 3 Probabilistic", Spc + "day3otlk_prob.lyr.geojson", null),

			// ---- Convective extended probabilistic (Day 4-8) -------------------
			// Important: SPC MOVED Day 4-8 out of products/exper/day4-8/ (dayNprob.lyr.geojson) into products/outlook/
			// (dayNotlk_prob.lyr.geojson, page day48otlk.html), the Day 1-3 naming. The old files still answer 200 but
			// froze at the 0953Z Dec 2 2026 issue, so nothing failed - Anvil just showed a 9-day-old outlook (found 2026-12-11).
			new SpcOutlookEndpoint("day4-probabilistic", 4, SpcOutlookType.ExtendedProbabilistic, "Day 4 Probabilistic", Spc + "day4otlk_prob.lyr.geojson", null),
			new SpcOutlookEndpoint("day5-probabilistic", 5, SpcOutlookType.ExtendedProbabilistic, "Day 5 Probabilistic", Spc + "day5otlk_prob.lyr.geojson", null),
			new SpcOutlookEndpoint("day6-probabilistic", 6, SpcOutlookType.ExtendedProbabilistic, "Day 6 Probabilistic", Spc + "day6otlk_prob.lyr.geojson", null),
			new SpcOutlookEndpoint("day7-probabilistic", 7, SpcOutlookType.ExtendedProbabilistic, "Day 7 Probabilistic", Spc + "day7otlk_prob.lyr.geojson", null),
			new SpcOutlookEndpoint("day8-probabilistic", 8, SpcOutlookType.ExtendedProbabilistic, "Day 8 Probabilistic", Spc + "day8otlk_prob.lyr.geojson", null),

			// ---- Fire weather (Day 1-2) - NOAA ArcGIS SPC_firewx MapServer (GeoJSON)
			new SpcOutlookEndpoint("day1-fire", 1, SpcOutlookType.FireWeather, "Day 1 Fire Weather", ArcFire + "1" + ArcQuery, null),
			new SpcOutlookEndpoint("day2-fire", 2, SpcOutlookType.FireWeather, "Day 2 Fire Weather", ArcFire + "4" + ArcQuery, null),

			// ---- Extended fire weather (Day 3-8) - same MapServer, later layers ----
			new SpcOutlookEndpoint("day3-fire", 3, SpcOutlookType.ExtendedFireWeather, "Day 3 Fire Weather", ArcFire + "8" + ArcQuery, null),
			new SpcOutlookEndpoint("day4-fire", 4, SpcOutlookType.ExtendedFireWeather, "Day 4 Fire Weather", ArcFire + "11" + ArcQuery, null),
			new SpcOutlookEndpoint("day5-fire", 5, SpcOutlookType.ExtendedFireWeather, "Day 5 Fire Weather", ArcFire + "14" + ArcQuery, null),
			new SpcOutlookEndpoint("day6-fire", 6, SpcOutlookType.ExtendedFireWeather, "Day 6 Fire Weather", ArcFire + "17" + ArcQuery, null),
			new SpcOutlookEndpoint("day7-fire", 7, SpcOutlookType.ExtendedFireWeather, "Day 7 Fire Weather", ArcFire + "20" + ArcQuery, null),
			new SpcOutlookEndpoint("day8-fire", 8, SpcOutlookType.ExtendedFireWeather, "Day 8 Fire Weather", ArcFire + "23" + ArcQuery, null),
		};

		/// <summary>
		/// The endpoints an SPC outlook TEXT product announces (live data: a SWODY1 wakes only Day 1's convective files).
		/// Empty for anything else. Important: Convective vs fire by type: a SWODY* never wakes a fire file, nor FWD* a convective one.
		/// </summary>
		public static IReadOnlyList<string> IdsForProduct(string? awipsId)
		{
			var pil = (awipsId ?? "").Trim().ToUpperInvariant();
			var (from, to, fire) = pil switch
			{
				"SWODY1" => (1, 1, false),
				"SWODY2" => (2, 2, false),
				"SWODY3" => (3, 3, false),
				"SWOD48" => (4, 8, false),
				"FWDDY1" => (1, 1, true),
				"FWDDY2" => (2, 2, true),
				"FWDD38" => (3, 8, true),
				_ => (0, -1, false),
			};
			var ids = new List<string>();
			foreach (var e in All)
			{
				var isFire = e.Type is SpcOutlookType.FireWeather or SpcOutlookType.ExtendedFireWeather;
				if (e.Day >= from && e.Day <= to && isFire == fire) { ids.Add(e.Id); }
			}
			return ids;
		}
	}
}
