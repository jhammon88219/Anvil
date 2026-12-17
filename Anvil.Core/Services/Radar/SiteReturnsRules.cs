using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>Turns the classes one radar reported into the one mark its site key wears.</summary>
	/// <remarks>
	/// The numbers come from real files of the whole network (about 155 sites each time): 17 December 2026, checked against
	/// the surface reports of that hour, and seven other times from May to December, migration nights and hail days included.
	/// <para>
	/// SNOW IS DECIDED CLOSE TO THE RADAR ONLY. Far out the beam is above the freezing level, so a winter rain over Miami is
	/// largely "dry snow" by area. Within the low range, places with snow at the ground had 0 to 7 percent liquid and places
	/// with rain 12 percent or more. With next to nothing in the low range there is no telling, and rain is assumed.
	/// </para>
	/// <para>
	/// HAIL TOO: above the freezing level hundreds of square kilometres get called hail without a storm to make it.
	/// Even down low the radar can be wrong: on that December day it called 130 square kilometres of a warm downpour off Miami
	/// hail for an hour. By size that is the same as a real June hailstorm, so it is marked as the radar has it.
	/// </para>
	/// <para>
	/// EVERY radar has some "biological" round it at all hours, clutter mostly: 1,000 to 4,000 square kilometres on a quiet
	/// day. Migration nights run from 30,000 to 100,000.
	/// </para>
	/// </remarks>
	public static class SiteReturnsRules
	{
		internal const double SomePrecipitation = 500;
		internal const double ALotOfPrecipitation = 10_000;
		internal const double SomeBiological = 10_000;
		internal const double ALotOfBiological = 40_000;
		internal const double SomeHail = 25;
		internal const double LowEnoughToTell = 50;
		internal const double LiquidShareOfRain = 0.10;

		/// <summary>The mark for one site. Weather wins over biological returns, and hail over the rest.</summary>
		public static SiteReturns Classify(HydrometeorAreas areas)
		{
			var isALot = areas.Precipitation >= ALotOfPrecipitation;
			if (areas.LowHail >= SomeHail) return new SiteReturns(SiteReturnsKind.Hail, isALot);
			if (areas.Precipitation >= SomePrecipitation)
			{
				var low = areas.LowFrozen + areas.LowLiquid;
				var isSnow = low >= LowEnoughToTell && areas.LowLiquid < low * LiquidShareOfRain;
				return new SiteReturns(isSnow ? SiteReturnsKind.Snow : SiteReturnsKind.Rain, isALot);
			}
			return areas.Biological >= SomeBiological
				? new SiteReturns(SiteReturnsKind.Biological, areas.Biological >= ALotOfBiological)
				: new SiteReturns(SiteReturnsKind.None);
		}
	}
}
