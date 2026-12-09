using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Anvil.Models
{
	/// <summary>
	/// The radar's range rings and range ruler as map geometry, for the native map: a port of radar-scope.js and
	/// radar-ruler.js. Everything is worked in the SITE'S FRAME, geo.js's equirectangular projection (metres east and
	/// north of the site, 111,320 m per degree of latitude, times cos(latitude) per degree of longitude), the projection
	/// the radar's gates are painted in, so a ring lands exactly on the data's edge.
	/// </summary>
	/// <remarks>Important: MIRRORS radar-scope.js and radar-ruler.js while the MapLibre map still exists.</remarks>
	public static class RadarScope
	{
		public const double MetersPerDegree = 111_320;

		/// <summary>The distance rings run to a NEXRAD's full reach whatever is on screen (radar-scope.js DIST_EXTENT_M).</summary>
		public const double DistanceExtentMeters = 460_000;

		private const int MaxDistanceRings = 40;
		private const int CirclePoints = 128;

		public static double UnitMeters(string unit) => unit switch
		{
			DistanceUnits.Miles => 1609.344,
			DistanceUnits.NauticalMiles => 1852,
			_ => 1000,
		};

		/// <summary>A point at <paramref name="rangeMeters"/> and <paramref name="azimuthRadians"/> (clockwise from north) from the site.</summary>
		public static (double Longitude, double Latitude) SiteToLngLat(double siteLatitude, double siteLongitude, double rangeMeters, double azimuthRadians)
		{
			var perLon = MetersPerDegree * Math.Cos(siteLatitude * Math.PI / 180);
			return (siteLongitude + rangeMeters * Math.Sin(azimuthRadians) / perLon,
				siteLatitude + rangeMeters * Math.Cos(azimuthRadians) / MetersPerDegree);
		}

		/// <summary>The distance rings' step in the unit: the setting, or Auto from the reflectivity reach (25 / 50 / 100).</summary>
		public static double DistanceStep(int spacing, double reflectivityMeters, string unit)
		{
			if (spacing > 0) return spacing;
			var reach = reflectivityMeters / UnitMeters(unit);
			return reach <= 120 ? 25 : reach <= 300 ? 50 : 100;
		}

		/// <summary>The distance rings' radii in metres, innermost first; the last is the outermost.</summary>
		public static List<double> DistanceRadii(int spacing, double reflectivityMeters, string unit)
		{
			var step = DistanceStep(spacing, reflectivityMeters, unit) * UnitMeters(unit);
			var extent = Math.Max(DistanceExtentMeters, reflectivityMeters);
			var radii = new List<double>();
			for (var r = step; r <= extent + 1 && radii.Count < MaxDistanceRings; r += step)
				radii.Add(r);
			return radii;
		}

		/// <summary>
		/// The rings as GeoJSON, each feature tagged <c>k</c>: "refl" (the reflectivity outline, also the site ring's
		/// circle), "vel" (the velocity reach, when there is one), "dist" (each distance ring), and "label" (a distance
		/// label point, with its <c>label</c> text and <c>outer</c> when it sits on the outer ring under the handle).
		/// </summary>
		public static string RingsGeoJson(Services.MapScopeMirror.Reach reach, Services.MapScopeMirror.RingChoice rings,
			Services.MapScopeMirror.ScopeLook look, string unit)
		{
			using var stream = new MemoryStream();
			using (var w = new Utf8JsonWriter(stream))
			{
				w.WriteStartObject();
				w.WriteString("type", "FeatureCollection");
				w.WriteStartArray("features");
				if (reach.Reflectivity > 0)
				{
					WriteCircle(w, "refl", reach, reach.Reflectivity);
					if (reach.Velocity > 0) WriteCircle(w, "vel", reach, reach.Velocity);
					var radii = DistanceRadii(rings.Spacing, reach.Reflectivity, unit);
					var per = UnitMeters(unit);
					var near = DistanceStep(rings.Spacing, reach.Reflectivity, unit) * per * 0.3;
					var axes = Math.Max(1, look.Label.Axes);
					foreach (var r in radii)
					{
						WriteCircle(w, "dist", reach, r);
						var text = Math.Round(r / per).ToString(CultureInfo.InvariantCulture) + (look.Label.Units ? " " + unit : "");
						for (var a = 0; a < axes; a++)
						{
							var az = (look.Bearing + a * 360.0 / axes) * Math.PI / 180;
							var (lon, lat) = SiteToLngLat(reach.SiteLatitude, reach.SiteLongitude, r, az);
							w.WriteStartObject();
							w.WriteString("type", "Feature");
							w.WriteStartObject("properties");
							w.WriteString("k", "label");
							w.WriteString("label", text);
							w.WriteBoolean("outer", a == 0 && Math.Abs(r - reach.Reflectivity) < near);
							w.WriteEndObject();
							WritePoint(w, lon, lat);
							w.WriteEndObject();
						}
					}
				}
				w.WriteEndArray();
				w.WriteEndObject();
			}
			return Encoding.UTF8.GetString(stream.ToArray());
		}

		/// <summary>The handle's place: on the outer (reflectivity) ring at the labels' bearing.</summary>
		public static (double Longitude, double Latitude) LabelHandleAt(Services.MapScopeMirror.Reach reach, int bearing) =>
			SiteToLngLat(reach.SiteLatitude, reach.SiteLongitude, reach.Reflectivity, bearing * Math.PI / 180);

		/// <summary>A dragged point as a whole-degree bearing from the site (radar-scope.js bearingOf), unwrapping the longitude.</summary>
		public static int BearingFromSite(Services.MapScopeMirror.Reach reach, double longitude, double latitude)
		{
			var perLon = MetersPerDegree * Math.Cos(reach.SiteLatitude * Math.PI / 180);
			var lon = longitude - 360 * Math.Round((longitude - reach.SiteLongitude) / 360);
			var deg = (int)Math.Round(Math.Atan2((lon - reach.SiteLongitude) * perLon, (latitude - reach.SiteLatitude) * MetersPerDegree) * 180 / Math.PI);
			return ((deg % 360) + 360) % 360;
		}

		internal static void WriteCircle(Utf8JsonWriter w, string kind, Services.MapScopeMirror.Reach reach, double radius)
		{
			w.WriteStartObject();
			w.WriteString("type", "Feature");
			w.WriteStartObject("properties");
			w.WriteString("k", kind);
			w.WriteEndObject();
			w.WriteStartObject("geometry");
			w.WriteString("type", "LineString");
			w.WriteStartArray("coordinates");
			for (var i = 0; i <= CirclePoints; i++)
			{
				var (lon, lat) = SiteToLngLat(reach.SiteLatitude, reach.SiteLongitude, radius, i * 2 * Math.PI / CirclePoints);
				w.WriteStartArray();
				w.WriteNumberValue(lon);
				w.WriteNumberValue(lat);
				w.WriteEndArray();
			}
			w.WriteEndArray();
			w.WriteEndObject();
			w.WriteEndObject();
		}

		internal static void WritePoint(Utf8JsonWriter w, double longitude, double latitude)
		{
			w.WriteStartObject("geometry");
			w.WriteString("type", "Point");
			w.WriteStartArray("coordinates");
			w.WriteNumberValue(longitude);
			w.WriteNumberValue(latitude);
			w.WriteEndArray();
			w.WriteEndObject();
		}

		internal static void WriteLine(Utf8JsonWriter w, string kind, (double Lon, double Lat) a, (double Lon, double Lat) b)
		{
			w.WriteStartObject();
			w.WriteString("type", "Feature");
			w.WriteStartObject("properties");
			w.WriteString("k", kind);
			w.WriteEndObject();
			w.WriteStartObject("geometry");
			w.WriteString("type", "LineString");
			w.WriteStartArray("coordinates");
			foreach (var (lon, lat) in new[] { a, b })
			{
				w.WriteStartArray();
				w.WriteNumberValue(lon);
				w.WriteNumberValue(lat);
				w.WriteEndArray();
			}
			w.WriteEndArray();
			w.WriteEndObject();
			w.WriteEndObject();
		}
	}

	/// <summary>
	/// The RANGE RULER (radar-ruler.js): a graduated spoke from the site, or from your location, out to the reflectivity
	/// ring, with a KNOB on the ring (swings the spoke, keeps the measurement) and a BEAD on the spoke (the thing being
	/// measured: takes range and bearing), and a chip reading the bead's distance, how much coverage is left beyond it, and
	/// the ring (or, from you, the site). Holds the measurement; the native map asks it for geometry and words.
	/// </summary>
	public sealed class RangeRuler
	{
		private const double MinTickPixels = 28, TickPixels = 11, LabelPixels = 20;

		// Minor / major tick steps in metres, finest first: the first whose minor clears MinTickPixels wins.
		private static readonly (double Minor, double Major)[] Steps =
		[
			(1000, 5000), (2000, 10000), (5000, 25000), (10000, 50000), (25000, 100000), (50000, 250000), (100000, 500000),
		];

		/// <summary>The spoke's bearing, radians clockwise from north (45 degrees until first moved).</summary>
		public double Azimuth { get; private set; } = 45 * Math.PI / 180;

		/// <summary>The bead's distance from the origin in metres; negative until the first draw puts it halfway.</summary>
		public double BeadMeters { get; private set; } = -1;

		private Services.MapScopeMirror.RulerAnchor _anchor = new(false, false, 0, 0);

		/// <summary>The anchor changed: a different origin (site or you) restarts the bead halfway; a moved marker keeps it.</summary>
		public void SetAnchor(Services.MapScopeMirror.RulerAnchor anchor)
		{
			var was = FromLocation;
			_anchor = anchor;
			if (FromLocation != was) BeadMeters = -1;
		}

		/// <summary>A new site or a clear: the drawn spoke goes, the bearing stays.</summary>
		public void Reset() => BeadMeters = -1;

		public bool FromLocation => _anchor.Wanted && _anchor.Has;

		/// <summary>The spoke now: its origin (metres east and north of the site), direction, length, and whether it meets the ring.</summary>
		public (double Ox, double Oy, double Ux, double Uy, double Length, bool Hits) Spoke(Services.MapScopeMirror.Reach reach)
		{
			var (ox, oy) = FromLocation ? ToXY(reach, _anchor.Longitude, _anchor.Latitude) : (0, 0);
			double ux = Math.Sin(Azimuth), uy = Math.Cos(Azimuth), r = reach.Reflectivity;
			double? t = FromLocation ? FarCrossing(ox, oy, ux, uy, r) : r;
			return (ox, oy, ux, uy, t ?? r, t is not null);
		}

		/// <summary>The knob was dragged: it takes only the bearing (from the origin).</summary>
		public void DragKnob(Services.MapScopeMirror.Reach reach, double longitude, double latitude) =>
			Azimuth = PolarFromOrigin(reach, longitude, latitude).Azimuth;

		/// <summary>The bead was dragged: it takes the bearing and the range (clamped to the spoke on the next build).</summary>
		public void DragBead(Services.MapScopeMirror.Reach reach, double longitude, double latitude)
		{
			var (azimuth, range) = PolarFromOrigin(reach, longitude, latitude);
			Azimuth = azimuth;
			BeadMeters = range;
		}

		/// <summary>
		/// The spoke, ticks and range labels as GeoJSON (features tagged <c>k</c>: axis / major / minor lines, label
		/// points with <c>label</c>), at the map's scale <paramref name="metersPerPixel"/>. Settles the bead first:
		/// halfway on the first draw, never past the spoke's end after.
		/// </summary>
		public string GeoJson(Services.MapScopeMirror.Reach reach, string unit, double metersPerPixel)
		{
			var sp = Spoke(reach);
			if (BeadMeters < 0) BeadMeters = sp.Length / 2;
			else if (BeadMeters > sp.Length) BeadMeters = sp.Length;

			(double, double) Along(double m) => ToLngLat(reach, sp.Ox + m * sp.Ux, sp.Oy + m * sp.Uy);
			// A tick crosses the axis at a right angle: (uy, -ux) is the direction turned a quarter.
			double px = sp.Uy, py = -sp.Ux;
			((double, double) A, (double, double) B) Tick(double m, double half)
			{
				double cx = sp.Ox + m * sp.Ux, cy = sp.Oy + m * sp.Uy;
				return (ToLngLat(reach, cx - half * px, cy - half * py), ToLngLat(reach, cx + half * px, cy + half * py));
			}

			var pair = Steps[^1];
			foreach (var step in Steps)
			{
				if (step.Minor / metersPerPixel >= MinTickPixels) { pair = step; break; }
			}
			var minorHalf = TickPixels * metersPerPixel;
			var majorHalf = minorHalf * 1.7;

			using var stream = new MemoryStream();
			using (var w = new Utf8JsonWriter(stream))
			{
				w.WriteStartObject();
				w.WriteString("type", "FeatureCollection");
				w.WriteStartArray("features");
				RadarScope.WriteLine(w, "axis", Along(0), Along(sp.Length));
				for (var m = pair.Minor; m <= sp.Length + 1; m += pair.Minor)
				{
					var major = Math.Abs(m / pair.Major - Math.Round(m / pair.Major)) < 1e-6;
					var (a, b) = Tick(m, major ? majorHalf : minorHalf);
					RadarScope.WriteLine(w, major ? "major" : "minor", a, b);
					if (!major) continue;
					// Beside the tick, off the axis in GROUND space, so it stays square to the spoke whichever way it points.
					var (labelLon, labelLat) = Tick(m, -(majorHalf + LabelPixels * metersPerPixel)).A;
					w.WriteStartObject();
					w.WriteString("type", "Feature");
					w.WriteStartObject("properties");
					w.WriteString("k", "label");
					w.WriteString("label", Distance(m, unit));
					w.WriteEndObject();
					RadarScope.WritePoint(w, labelLon, labelLat);
					w.WriteEndObject();
				}
				w.WriteEndArray();
				w.WriteEndObject();
			}
			return Encoding.UTF8.GetString(stream.ToArray());
		}

		/// <summary>Where the knob sits: the spoke's far end.</summary>
		public (double Longitude, double Latitude) KnobAt(Services.MapScopeMirror.Reach reach)
		{
			var sp = Spoke(reach);
			return ToLngLat(reach, sp.Ox + sp.Length * sp.Ux, sp.Oy + sp.Length * sp.Uy);
		}

		/// <summary>Where the bead sits on the spoke.</summary>
		public (double Longitude, double Latitude) BeadAt(Services.MapScopeMirror.Reach reach)
		{
			var sp = Spoke(reach);
			var m = Math.Max(0, BeadMeters);
			return ToLngLat(reach, sp.Ox + m * sp.Ux, sp.Oy + m * sp.Uy);
		}

		/// <summary>The chip's lines: the reading, what is left to the ring, then the ring (or where the site is from you), and a note.</summary>
		public (string Main, string Sub, string Faint, string Note) Chip(Services.MapScopeMirror.Reach reach, string unit)
		{
			var sp = Spoke(reach);
			var bead = Math.Max(0, BeadMeters);
			var main = ChipDistance(bead, unit) + " · " + Bearing(Azimuth) + (FromLocation ? " from you" : "");
			var sub = sp.Hits ? ChipDistance(Math.Max(0, sp.Length - bead), unit) + " to the ring" : "this bearing misses the coverage";
			if (FromLocation)
			{
				var d = Math.Sqrt(sp.Ox * sp.Ox + sp.Oy * sp.Oy);
				return (main, sub, "site " + ChipDistance(d, unit) + " · " + Bearing(Math.Atan2(-sp.Ox, -sp.Oy)) + " from you", "");
			}
			return (main, sub, "ring " + ChipDistance(reach.Reflectivity, unit),
				_anchor.Wanted ? "no location set — measuring from the site" : "");
		}

		/// <summary>"151 km": one decimal below 10, whole above (radar-ruler.js fmtDistance).</summary>
		public static string Distance(double meters, string unit)
		{
			var v = meters / RadarScope.UnitMeters(unit);
			return (Math.Abs(v) < 10 ? v.ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(v).ToString(CultureInfo.InvariantCulture)) + " " + unit;
		}

		/// <summary>"151 km (94 mi)": the unit, then statute miles in brackets unless the unit is miles.</summary>
		public static string ChipDistance(double meters, string unit)
		{
			var main = Distance(meters, unit);
			if (unit == DistanceUnits.Miles) return main;
			var mi = meters / 1609.344;
			return main + " (" + (Math.Abs(mi) < 10 ? mi.ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(mi).ToString(CultureInfo.InvariantCulture)) + " mi)";
		}

		/// <summary>"068 deg": three digits, clockwise from north.</summary>
		public static string Bearing(double radians)
		{
			var deg = (int)Math.Round(radians * 180 / Math.PI % 360);
			if (deg < 0) deg += 360;
			if (deg == 360) deg = 0;
			return deg.ToString("000", CultureInfo.InvariantCulture) + "°";
		}

		// The far crossing of a ray with the ring round the site (the frame's origin), or null when it never reaches it.
		private static double? FarCrossing(double ox, double oy, double ux, double uy, double r)
		{
			var b = ox * ux + oy * uy;
			var c = ox * ox + oy * oy - r * r;
			var disc = b * b - c;
			if (disc < 0) return null;
			var t = -b + Math.Sqrt(disc);
			return t > 0 ? t : null;
		}

		private (double Azimuth, double Range) PolarFromOrigin(Services.MapScopeMirror.Reach reach, double longitude, double latitude)
		{
			var sp = Spoke(reach);
			var (x, y) = ToXY(reach, longitude, latitude);
			double dx = x - sp.Ox, dy = y - sp.Oy;
			var azimuth = Math.Atan2(dx, dy);
			if (azimuth < 0) azimuth += 2 * Math.PI;
			return (azimuth, Math.Sqrt(dx * dx + dy * dy));
		}

		// Metres east / north of the site, the longitude unwrapped into the site's frame first (a spoke near the antimeridian).
		private static (double X, double Y) ToXY(Services.MapScopeMirror.Reach reach, double longitude, double latitude)
		{
			var perLon = RadarScope.MetersPerDegree * Math.Cos(reach.SiteLatitude * Math.PI / 180);
			var lon = longitude - 360 * Math.Round((longitude - reach.SiteLongitude) / 360);
			return ((lon - reach.SiteLongitude) * perLon, (latitude - reach.SiteLatitude) * RadarScope.MetersPerDegree);
		}

		private static (double Longitude, double Latitude) ToLngLat(Services.MapScopeMirror.Reach reach, double x, double y)
		{
			var perLon = RadarScope.MetersPerDegree * Math.Cos(reach.SiteLatitude * Math.PI / 180);
			return (reach.SiteLongitude + x / perLon, reach.SiteLatitude + y / RadarScope.MetersPerDegree);
		}

		/// <summary>radar-ruler.js metersPerPixel, kept as the page computes it (so the ticks match): at the view's latitude and zoom.</summary>
		public static double MetersPerPixel(double latitude, double zoom) =>
			156543.03392804097 * Math.Cos(latitude * Math.PI / 180) / Math.Pow(2, zoom);
	}
}
