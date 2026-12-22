using System;
using System.Collections.Generic;
using System.Globalization;

namespace Anvil.Models
{
	/// <summary>
	/// Which warning on the map is hovered or selected, for its overlay to find again and draw that way. Only a warning whose
	/// text can be read has one: a mark is the promise that a click opens something.
	/// </summary>
	/// <param name="Source">The map source it is in (NowCast's and PastCast's warnings are apart).</param>
	/// <param name="VtecKey">"OUN.TO.W.97": the warning through all its updates. Empty when the bulletin had none.</param>
	/// <param name="CapId">NowCast's message id, for a warning with no VTEC key.</param>
	/// <param name="ProductId">PastCast's bulletin id: the one version of the warning that was clicked.</param>
	public sealed record WarningMark(string Source, string Phenom, string VtecKey, string CapId, string ProductId)
	{
		/// <summary>Null for a polygon with nothing to read: no text of its own (NowCast) and no bulletin to fetch (PastCast).</summary>
		public static WarningMark? From(string source, IReadOnlyDictionary<string, object> properties)
		{
			string Text(string key) => MarkText.Of(properties, key);
			var mark = new WarningMark(source, Text("phenom"), Text("vtec_key"), Text("cap_id"), Text("product_id"));
			// PastCast writes the bulletin id on every warning, empty when the archive has none: its card still opens, and says so.
			if (Text("description").Length == 0 && !properties.ContainsKey("product_id")) return null;
			return mark.VtecKey.Length == 0 && mark.CapId.Length == 0 ? null : mark;
		}

		/// <summary>Whether both are one warning, though it may have been updated in between (a new message or bulletin, the same
		/// VTEC key).</summary>
		/// <param name="sameVersion">True where every version is drawn at once (PastCast's Reports only range): then each version
		/// counts as its own.</param>
		public bool IsSameWarning(WarningMark? other, bool sameVersion) =>
			other is not null && Source == other.Source && VtecKey == other.VtecKey
			&& (VtecKey.Length > 0 || CapId == other.CapId)
			&& (!sameVersion || ProductId == other.ProductId);
	}

	/// <summary>
	/// Which tornado or severe thunderstorm watch on the map is hovered or selected. A watch is many polygons in its file, one per
	/// county, so its mark is the property they all share.
	/// </summary>
	/// <param name="Source">The map source it is in (NowCast's and PastCast's watches are apart).</param>
	/// <param name="KeyName">That property's name: NowCast's file has "event", PastCast's "key".</param>
	/// <param name="Key">Its value: "0730", or "TO.A.191.2013".</param>
	public sealed record WatchMark(string Source, string Phenom, string KeyName, string Key)
	{
		/// <summary>Whether a polygon with these properties is part of this watch.</summary>
		public bool IsPart(IReadOnlyDictionary<string, object> properties) =>
			MarkText.Of(properties, "phenom") == Phenom && MarkText.Of(properties, KeyName) == Key;
	}

	/// <summary>
	/// Which storm report on the map is hovered or selected. Its remark is left out: a report's remark can be filled in later
	/// (StormReportsViewModel.RemarksUpdated), and it is still the same report.
	/// </summary>
	public sealed record ReportMark(string Kind, string Time, string Size, string Place, string County, string State, string Day)
	{
		public static ReportMark From(IReadOnlyDictionary<string, object> properties)
		{
			string Text(string key) => MarkText.Of(properties, key);
			return new ReportMark(Text("kind"), Text("time"), Text("mag"), Text("loc"), Text("county"), Text("st"), Text("day"));
		}

		/// <summary>The report's properties as its file names them, without the empty ones (a one-day file has no "day").</summary>
		public IEnumerable<(string Key, string Value)> Properties()
		{
			foreach (var pair in new[] { ("kind", Kind), ("time", Time), ("mag", Size), ("loc", Place), ("county", County), ("st", State), ("day", Day) })
			{
				if (pair.Item2.Length > 0) yield return pair;
			}
		}
	}

	// Values are kept as the file has them (not trimmed), since the overlay matches them against the file again.
	internal static class MarkText
	{
		public static string Of(IReadOnlyDictionary<string, object> properties, string key) =>
			properties.TryGetValue(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "" : "";
	}
}
