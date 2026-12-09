using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Anvil.Services;

namespace Anvil.Models
{
	/// <summary>
	/// What the native map draws for one storm-cell scan, and the card a cell opens: a port of storm-cells.js scanGeojson
	/// and popupContent, so the native map reads the same as the WebView's.
	/// </summary>
	/// <remarks>
	/// Important: MIRRORS storm-cells.js while the MapLibre map still exists. Each feature carries <c>k</c>, which says
	/// what it is (the layers filter on it):
	///   past       the cell's past track (oldest first, ending at the cell)
	///   fcst       its forecast track (from the cell through +15/30/45/60 min)
	///   fcsttick   a forecast point mid-track, with <c>brg</c> = the bearing of the segment arriving there
	///   fcsthead   the last forecast point (the arrowhead), with <c>brg</c> likewise
	///   cell       the cell itself, with id, tvs, meso, posh, size and <c>hail</c>, the size as the map writes it
	/// Bearings are measured on the Mercator plane, the one the line is drawn on, so a turned arrow sits on the line.
	/// The colours are DATA: TVS red, meso yellow, hail cyan, tracks white on a dark casing.
	/// </remarks>
	public static class StormCellMap
	{
		public const string TvsRed = "#FF2A2A";
		public const string MesoYellow = "#FFE14D";
		public const string HailCyan = "#3FD0FF";
		public const string TrackWhite = "#FFFFFF";

		/// <summary>Hail this big or bigger gets the larger diamond.</summary>
		public const double BigHailInches = 2;

		/// <summary>The GeoJSON for scan <paramref name="index"/> of <paramref name="scans"/>; an empty collection for -1.</summary>
		public static string ScanGeoJson(IReadOnlyList<StormCellScan> scans, int index)
		{
			using var stream = new MemoryStream();
			using (var w = new Utf8JsonWriter(stream))
			{
				w.WriteStartObject();
				w.WriteString("type", "FeatureCollection");
				w.WriteStartArray("features");
				if (index >= 0 && index < scans.Count)
				{
					foreach (var cell in scans[index].Cells)
						WriteCell(w, scans, index, cell);
				}
				w.WriteEndArray();
				w.WriteEndObject();
			}
			return Encoding.UTF8.GetString(stream.ToArray());
		}

		private static void WriteCell(Utf8JsonWriter w, IReadOnlyList<StormCellScan> scans, int index, StormCell cell)
		{
			var here = (cell.Lat, cell.Lon);
			var past = StormCellTracks.PastTrack(scans, index, cell.Id);
			if (past.Count > 0)
				WriteLine(w, "past", past.Append(here).ToList());

			var forecast = StormCellTracks.Forecast(cell);
			if (forecast.Count > 0)
			{
				var line = new List<(double Lat, double Lon)> { here };
				line.AddRange(forecast);
				WriteLine(w, "fcst", line);
				// Ticks at the forecast points mid-track, each across the segment arriving there; the last is the arrowhead.
				for (var i = 1; i < line.Count; i++)
				{
					w.WriteStartObject();
					w.WriteString("type", "Feature");
					w.WriteStartObject("properties");
					w.WriteString("k", i == line.Count - 1 ? "fcsthead" : "fcsttick");
					w.WriteNumber("brg", Math.Round(MercatorBearing(line[i - 1], line[i]), 2));
					w.WriteEndObject();
					WritePoint(w, line[i]);
					w.WriteEndObject();
				}
			}

			w.WriteStartObject();
			w.WriteString("type", "Feature");
			w.WriteStartObject("properties");
			w.WriteString("k", "cell");
			w.WriteString("id", cell.Id);
			w.WriteString("tvs", cell.Tvs);
			w.WriteNumber("meso", cell.MesoRank);
			w.WriteNumber("posh", cell.Posh);
			w.WriteNumber("size", cell.MaxHailIn);
			w.WriteString("hail", HailLabel(cell.MaxHailIn));
			w.WriteEndObject();
			WritePoint(w, here);
			w.WriteEndObject();
		}

		private static void WriteLine(Utf8JsonWriter w, string kind, List<(double Lat, double Lon)> points)
		{
			w.WriteStartObject();
			w.WriteString("type", "Feature");
			w.WriteStartObject("properties");
			w.WriteString("k", kind);
			w.WriteEndObject();
			w.WriteStartObject("geometry");
			w.WriteString("type", "LineString");
			w.WriteStartArray("coordinates");
			foreach (var (lat, lon) in points)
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

		private static void WritePoint(Utf8JsonWriter w, (double Lat, double Lon) at)
		{
			w.WriteStartObject("geometry");
			w.WriteString("type", "Point");
			w.WriteStartArray("coordinates");
			w.WriteNumberValue(at.Lon);
			w.WriteNumberValue(at.Lat);
			w.WriteEndArray();
			w.WriteEndObject();
		}

		/// <summary>Bearing from a to b in degrees clockwise from north, on the Mercator plane (storm-cells.js mercBearing).</summary>
		public static double MercatorBearing((double Lat, double Lon) a, (double Lat, double Lon) b)
		{
			static double Y(double lat) => Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360)) * 180 / Math.PI;
			return Math.Atan2(b.Lon - a.Lon, Y(b.Lat) - Y(a.Lat)) * 180 / Math.PI;
		}

		/// <summary>The hail size beside a hail diamond, in Settings -> Units: "1.75"" or "4.4 cm" (units.js hailLabelExpr).</summary>
		public static string HailLabel(double inches) => UnitFormat.Current.Hail == "cm"
			? (inches * 2.54).ToString("0.0", CultureInfo.CurrentCulture) + " cm"
			: inches.ToString("0.00", CultureInfo.CurrentCulture) + "″";

		/// <summary>A cell's colour on its card: its worst signal (TVS, then mesocyclone, then hail), else white.</summary>
		public static string ChipColorOf(StormCell cell) =>
			StormCellThresholds.IsTvs(cell) ? TvsRed
			: StormCellThresholds.IsMeso(cell) ? MesoYellow
			: StormCellThresholds.IsHail(cell) ? HailCyan
			: TrackWhite;

		/// <summary>
		/// The card for one cell of the scan at <paramref name="scanTime"/> from <paramref name="site"/>, with labelled rows
		/// (the user's option B): Rotation, Hail, Core, Motion.
		/// </summary>
		public static MapPopup Popup(StormCell cell, DateTimeOffset scanTime, string site)
		{
			var tvs = cell.Tvs.Length == 0 ? "" : cell.Tvs == "ETVS" ? " · Elevated TVS" : " · TVS";
			var facts = new List<MapPopupFact>();
			if (cell.MesoRank > 0)
				facts.Add(new MapPopupFact($"{(StormCellThresholds.IsMeso(cell) ? "Mesocyclone" : "Weak circulation")} · rank {cell.MesoRank}", "Rotation"));
			if (cell.Poh > 0)
				facts.Add(new MapPopupFact($"{cell.Posh}% severe · {cell.Poh}% any" + (cell.MaxHailIn > 0 ? " · " + UnitFormat.HailFromInches(cell.MaxHailIn) : ""), "Hail"));
			var core = new List<string>();
			if (cell.Vil > 0) core.Add($"VIL {cell.Vil}");
			if (cell.MaxDbz > 0) core.Add($"{cell.MaxDbz} dBZ" + (cell.MaxDbzHeightKft > 0 ? " at " + UnitFormat.HeightFromKft(cell.MaxDbzHeightKft) : ""));
			if (core.Count > 0)
				facts.Add(new MapPopupFact(string.Join(" · ", core), "Core"));
			var motion = cell.SpeedKt > 0 ? $"from {cell.DirFromDeg}° at {UnitFormat.SpeedFromKt(cell.SpeedKt)}" : "new cell, no motion yet";
			facts.Add(new MapPopupFact((cell.TopKft > 0 ? $"Top {UnitFormat.HeightFromKft(cell.TopKft)} · " : "") + motion, "Motion"));
			return new MapPopup($"Cell {cell.Id}{tvs}", ChipColorOf(cell), ChipIsRound: true, facts,
				Source: $"Scan {UnitFormat.Clock(scanTime)} · {site} · NWS storm algorithms via IEM");
		}
	}
}
