using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Anvil.Models
{
	/// <summary>
	/// An SPC outlook file made ready for the native map: a C# port of outlook.js's preparation, so the native map draws
	/// what the page draws.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Each feature is tagged <c>_k</c>, which the layers filter on:
	///   area         a probability / category area, filled and outlined in its own <c>fill</c> and <c>stroke</c>
	///   sig1..sig3   a Conditional Intensity Group (CIG1/2/3; legacy "SIGN" is sig1), hatched and outlined in the hatch ink
	///   note         SPC's "no risk areas" placeholder (DN 0): never drawn as an area
	/// An area missing its colours gets outlook.js's fallbacks (fill #888888, stroke #555555).
	/// </para>
	/// <para>
	/// Important: THE INTENSITY GROUPS NEST (CIG3 inside CIG2 inside CIG1), so each lower group gets the next higher group's
	/// outer rings punched in as holes (outlook.js clipSigFeatures). Otherwise the sparser hatch shows through the denser
	/// one's gaps and both read as mush.
	/// </para>
	/// </remarks>
	public static class SpcOutlookMap
	{
		/// <summary>The prepared file, the colours its areas use, and SPC's sentence for a day with no areas.</summary>
		/// <param name="NoteText">SPC's own words for an issuance with no risk areas (every feature DN 0); null otherwise.</param>
		public sealed record Prepared(string GeoJson, IReadOnlyList<string> Fills, IReadOnlyList<string> Strokes, string? NoteText);

		public const string FallbackFill = "#888888";
		public const string FallbackStroke = "#555555";

		/// <summary>Where SPC's sentence sits: the middle of CONUS, as on spc.noaa.gov.</summary>
		public const double NoteLongitude = -97.5, NoteLatitude = 38.5;

		public static Prepared Prepare(string geoJson)
		{
			var root = JsonNode.Parse(geoJson) as JsonObject ?? throw new JsonException("An outlook file must be a JSON object.");
			var features = (root["features"] as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();

			var note = NoteText(features);
			var fills = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
			var strokes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
			var sigs = new List<(JsonObject Feature, int Rank)>();
			foreach (var feature in features)
			{
				var properties = feature["properties"] as JsonObject;
				if (properties is null)
					feature["properties"] = properties = new JsonObject();
				if (IsNote(properties))
				{
					properties["_k"] = "note";
					continue;
				}
				var rank = SigRank(Text(properties, "LABEL"));
				if (rank > 0)
				{
					properties["_k"] = "sig" + Math.Min(rank, 3).ToString(CultureInfo.InvariantCulture);
					sigs.Add((feature, rank));
					continue;
				}
				properties["_k"] = "area";
				var fill = Text(properties, "fill") is { Length: > 0 } f ? f : FallbackFill;
				var stroke = Text(properties, "stroke") is { Length: > 0 } s ? s : FallbackStroke;
				properties["fill"] = fill;
				properties["stroke"] = stroke;
				fills.Add(fill);
				strokes.Add(stroke);
			}

			ClipNestedGroups(sigs);
			return new Prepared(root.ToJsonString(), fills.ToList(), strokes.ToList(), note);
		}

		// CIG1/2/3 -> 1/2/3, legacy "SIGN" -> 1, anything else 0.
		internal static int SigRank(string? label)
		{
			if (string.IsNullOrEmpty(label)) return 0;
			if (label.StartsWith("CIG", StringComparison.Ordinal))
				return int.TryParse(label.AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 1;
			return label.Contains("SIG", StringComparison.Ordinal) ? 1 : 0;
		}

		// DN 0 in either spelling (convective DN, fire dn) and either JSON type. IEM past features carry no DN at all.
		private static bool IsNote(JsonObject properties)
		{
			var dn = properties["DN"] ?? properties["dn"];
			if (dn is not JsonValue value) return false;
			if (value.TryGetValue<double>(out var number)) return number == 0;
			return value.TryGetValue<string>(out var text)
				&& double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && parsed == 0;
		}

		// SPC's sentence when EVERY feature is a placeholder: the first one's LABEL (or fire's label), verbatim.
		private static string? NoteText(List<JsonObject> features)
		{
			if (features.Count == 0) return null;
			var properties = features.Select(f => f["properties"] as JsonObject ?? new JsonObject()).ToList();
			if (!properties.All(IsNote)) return null;
			return properties.Select(p => (Text(p, "LABEL") is { Length: > 0 } l ? l : Text(p, "label")).Trim())
				.FirstOrDefault(t => t.Length > 0);
		}

		private static string Text(JsonObject properties, string key) =>
			properties[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

		// Each group excludes the next-higher group: that group's outer rings inside it become holes.
		private static void ClipNestedGroups(List<(JsonObject Feature, int Rank)> sigs)
		{
			foreach (var (lower, lowerRank) in sigs)
			{
				var higher = sigs.Where(s => s.Rank > lowerRank).Select(s => s.Rank).DefaultIfEmpty(0).Min();
				if (higher == 0) continue;
				var outerRings = sigs.Where(s => s.Rank == higher).SelectMany(s => Polygons(s.Feature)).Select(p => p[0]).ToList();
				foreach (var polygon in Polygons(lower))
				{
					var outer = Ring(polygon[0]);
					foreach (var ring in outerRings)
					{
						var hole = Ring(ring);
						if (hole.Count == 0 || !Inside(hole[0], outer)) continue;
						// Opposite winding to the outer ring, as a hole is written.
						if (Math.Sign(SignedArea(hole)) == Math.Sign(SignedArea(outer)))
							hole.Reverse();
						polygon.Add(new JsonArray(hole.Select(p => (JsonNode)new JsonArray(p.X, p.Y)).ToArray()));
					}
				}
			}
		}

		// The polygons of a Polygon or MultiPolygon, each as its JSON array of rings (to append holes to).
		private static IEnumerable<JsonArray> Polygons(JsonObject feature)
		{
			if (feature["geometry"] is not JsonObject geometry || geometry["coordinates"] is not JsonArray coordinates)
				yield break;
			var type = (geometry["type"] as JsonValue)?.GetValue<string>();
			if (type == "Polygon")
			{
				yield return coordinates;
			}
			else if (type == "MultiPolygon")
			{
				foreach (var polygon in coordinates.OfType<JsonArray>())
					yield return polygon;
			}
		}

		private static List<(double X, double Y)> Ring(JsonNode? ring) =>
			(ring as JsonArray)?.OfType<JsonArray>()
				.Where(p => p.Count >= 2)
				.Select(p => (p[0]!.GetValue<double>(), p[1]!.GetValue<double>()))
				.ToList() ?? new List<(double, double)>();

		private static double SignedArea(List<(double X, double Y)> ring)
		{
			double sum = 0;
			for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
				sum += ring[j].X * ring[i].Y - ring[i].X * ring[j].Y;
			return sum / 2;
		}

		private static bool Inside((double X, double Y) point, List<(double X, double Y)> ring)
		{
			var inside = false;
			for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
			{
				var (xi, yi) = ring[i];
				var (xj, yj) = ring[j];
				if ((yi > point.Y) != (yj > point.Y) && point.X < (xj - xi) * (point.Y - yi) / (yj - yi) + xi)
					inside = !inside;
			}
			return inside;
		}
	}
}
