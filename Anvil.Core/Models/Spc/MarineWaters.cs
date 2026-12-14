using System.Collections.Generic;

namespace Anvil.Models
{
	/// <summary>
	/// NWS marine zone prefix -> the body of water, for the NowCast tiles' lines (2026-12-14). A marine warning covers
	/// zones, not counties ("Coastal waters from ... out 20 NM"), so it has no state; its zone code ("AMZ450") starts with
	/// the water it lies in, and the tile names that instead of "Unknown". None of these prefixes is a state code.
	/// </summary>
	public static class MarineWaters
	{
		private static readonly Dictionary<string, string> Names = new(System.StringComparer.OrdinalIgnoreCase)
		{
			["AN"] = "Atlantic", ["AM"] = "Atlantic", ["GM"] = "Gulf of America",
			["LS"] = "Lake Superior", ["LM"] = "Lake Michigan", ["LH"] = "Lake Huron", ["LC"] = "Lake St. Clair",
			["LE"] = "Lake Erie", ["LO"] = "Lake Ontario", ["SL"] = "St. Lawrence River",
			["PZ"] = "Pacific", ["PK"] = "Alaska waters", ["PH"] = "Hawaii waters", ["PM"] = "Mariana waters",
			["PS"] = "American Samoa waters",
		};

		/// <summary>"AMZ450" or "AM" -> "Atlantic"; null when it isn't a marine zone.</summary>
		public static string? NameOf(string zoneOrPrefix)
		{
			var code = zoneOrPrefix.Trim();
			return code.Length >= 2 && Names.TryGetValue(code[..2], out var name)
				&& (code.Length == 2 || (code.Length > 2 && char.ToUpperInvariant(code[2]) == 'Z'))
				? name : null;
		}
	}
}
