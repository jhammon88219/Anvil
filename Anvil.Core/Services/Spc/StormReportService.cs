using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="IStormReportService"/>. Downloads SPC's filtered storm-report CSVs, transforms
	/// them into a single GeoJSON point collection per convective day, and caches it on disk. No WebView2
	/// here - MainWindow maps the cache folder to the "stormreports" virtual host so the page can fetch
	/// https://stormreports/reports-YYYYMMDD.geojson.
	/// </summary>
	public sealed class StormReportService : CachingHttpService, IStormReportService
	{
		/// <summary>WebView virtual host the cached files are served under. MainWindow owns the actual
		/// mapping; this constant is the shared contract.</summary>
		public const string CacheHostName = "stormreports";

		// SPC publishes per-type "filtered" (deduped / quality-controlled) reports as CSV, keyed by the
		// convective-day START date (yymmdd). These are the exact reports SPC uses to verify its outlooks.
		private const string ReportsBase = "https://www.spc.noaa.gov/climo/reports";

		// The SPC CSV truncates each report's remark to ~160 chars; the Iowa Environmental Mesonet LSR feed
		// carries the FULL narrative. We fetch the day's national LSRs once and match each SPC dot to its LSR
		// (same type, nearest time+location) to swap in the untruncated remark. Best-effort - a failed fetch
		// or an unmatched dot just keeps the SPC snippet.
		private const string IemLsrBase = "https://mesonet.agron.iastate.edu/geojson/lsr.geojson";

		// The three report types -> the CSV kind slug and the property tag written into each feature.
		private static readonly (string Slug, string Kind)[] Kinds =
		{
			("torn", "torn"),
			("wind", "wind"),
			("hail", "hail"),
		};

		private readonly ILogger<StormReportService> _logger;

		// SPC rejects requests without a User-Agent (the base sends "Anvil/1.0").
		public StormReportService(ILogger<StormReportService> logger) : base("StormReports") => _logger = logger;

		// Cache schema version - bumped when the built GeoJSON's shape/content changes so older cached files
		// (which the immutable path would otherwise reuse forever) are ignored and rebuilt. v2 = added the
		// full IEM LSR remark enrichment.
		private const string CacheVersion = "v2";

		/// <summary>Stable cache filename for one convective day's reports.</summary>
		public static string CacheName(DateOnly day) => $"reports-{CacheVersion}-{day:yyyyMMdd}.geojson";

		public string LocalUrl(DateOnly convectiveDay) => $"https://{CacheHostName}/{CacheName(convectiveDay)}";

		public async Task<StormReportResult> EnsureReportsAsync(DateOnly convectiveDay, bool immutable, CancellationToken cancellationToken = default)
		{
			var (result, fresh) = await FetchDayAsync(convectiveDay, immutable, cancellationToken).ConfigureAwait(false);
			if (fresh is null) return result;
			// One day waits for its full remarks before its file is written (only a range draws first, see EnsureRangeAsync).
			await FinishDayAsync(convectiveDay, fresh, cancellationToken).ConfigureAwait(false);
			return result;
		}

		// A day just fetched from SPC: its reports with SPC's own (cut short) remarks, and IEM's full ones on the way.
		private sealed record FreshDay(List<ReportPoint> Reports, Task<List<Lsr>> Remarks);

		// A day's reports: from the cache (Fresh null, nothing more to do) or from SPC (Fresh set: its cache file is not
		// written yet; FinishDayAsync writes it once the remarks are in).
		private async Task<(StormReportResult Result, FreshDay? Fresh)> FetchDayAsync(DateOnly convectiveDay, bool immutable, CancellationToken cancellationToken)
		{
			var cacheFile = Path.Combine(CacheDirectory, CacheName(convectiveDay));

			// Historical days never change - reuse the cache and just report its counts.
			// PERF PROBE (perf.ui "feedBy"): the CSV / LSR parses, the remark matching and a cached read are timed when
			// they run on the UI thread. Grep RadarPerfCounters.
			RadarPerfCounters.NoteFeedRefresh("reports");
			if (immutable && File.Exists(cacheFile))
			{
				return (RadarPerfCounters.TimeFeed("reports", () => Found(ReadItems(cacheFile))), null);
			}

			// ALL FOUR FETCHES AT ONCE (measured 2026-12-07: each SPC CSV about 0.3 s, the IEM day feed about 1.6 s; one
			// after another they made a day about 2.3 s, and a 7-day range about 16 s). Together a day takes as long as
			// its slowest fetch. The IEM feed no longer waits to learn whether the day has reports; an empty day just
			// fetches it for nothing.
			var lsrTask = FetchLsrsOrNoneAsync(convectiveDay, cancellationToken);
			var csvTasks = Kinds.Select(k => FetchCsvAsync(convectiveDay, k.Slug, cancellationToken)).ToArray();

			var reports = new List<ReportPoint>();
			var anyOk = false;
			try
			{
				var csvs = await Task.WhenAll(csvTasks).ConfigureAwait(false);
				for (var i = 0; i < Kinds.Length; i++)
				{
					if (csvs[i] is not { } csv) { continue; } // this type's file was missing - others may still exist
					anyOk = true;
					var feedT = RadarPerfCounters.BeginFeed();
					ParseInto(csv, Kinds[i].Kind, reports);
					RadarPerfCounters.EndFeed(feedT, "reports");
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				// Fall through to the last-known-good handling below.
				return (AnyOkOrCache(anyOk, reports, cacheFile, convectiveDay, ex.Message), null);
			}

			if (!anyOk)
			{
				return (AnyOkOrCache(false, reports, cacheFile, convectiveDay, "SPC storm reports unavailable."), null);
			}

			return (Found(reports.Select(r => new StormReportItem(r.Kind, r.Lat, r.Lon, r.Time, r.Mag, r.Location, r.County, r.State)).ToList()),
				new FreshDay(reports, lsrTask));
		}

		// Swaps SPC's truncated remarks for the full IEM LSR narratives where they match, then writes the day's cache
		// file. A failed IEM fetch just keeps SPC's remarks (FetchLsrsOrNoneAsync never throws but for a cancel).
		private async Task FinishDayAsync(DateOnly convectiveDay, FreshDay fresh, CancellationToken cancellationToken)
		{
			EnrichWithIem(convectiveDay, fresh.Reports, await fresh.Remarks.ConfigureAwait(false));
			await WriteGeoJsonAsync(Path.Combine(CacheDirectory, CacheName(convectiveDay)), fresh.Reports, cancellationToken).ConfigureAwait(false);
		}

		/// <summary>A fetched day's file with SPC's remarks only, while IEM's are on the way. Never read as the cache: a run
		/// that ends before the remarks arrive leaves the day uncached, so it is fetched again next time.</summary>
		internal static string PartialName(DateOnly day) => $"reports-{CacheVersion}-{day:yyyyMMdd}.partial.geojson";

		/// <summary>Stable cache filename for a Reports only range's combined file.</summary>
		public static string RangeCacheName(DateOnly first, DateOnly last) =>
			$"reports-{CacheVersion}-range-{first:yyyyMMdd}-{last:yyyyMMdd}.geojson";

		public string RangeUrl(DateOnly first, DateOnly last) => $"https://{CacheHostName}/{RangeCacheName(first, last)}";

		public async Task<StormReportResult> EnsureRangeAsync(DateOnly first, DateOnly last, CancellationToken cancellationToken = default)
		{
			if (last < first) (first, last) = (last, first);
			var items = new List<StormReportItem>();
			var days = new List<(DateOnly Day, string File)>();
			string? error = null;
			// EVERY DAY AT ONCE, off the caller's thread (a cached day's read included): one after another, a cold 7-day
			// range took about 16 s, the days' fetches end to end. At most MaxDays (7) days, four requests each, and each
			// day is cached forever once settled, so the burst happens once per range.
			var today = DateOnly.FromDateTime(DateTime.UtcNow);
			var span = Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays).ToList();
			// A day that may still be growing (today, yesterday) is fetched again; older ones come from the cache.
			var results = await Task.WhenAll(span.Select(day =>
				Task.Run(() => FetchDayAsync(day, immutable: day.AddDays(2) <= today, cancellationToken), cancellationToken)))
				.ConfigureAwait(false);

			// DOTS FIRST, FULL REMARKS AFTER (the user's call, 2026-12-07): SPC's lists arrive in about 0.3 s, IEM's remarks
			// in about 1.6 s. A fresh day goes into the range from a PARTIAL file with SPC's remarks, and FullRemarks
			// rewrites it once IEM's are in. Only a card opened in that gap reads the cut-short remark.
			var fresh = new List<(DateOnly Day, FreshDay Fresh)>();
			for (var i = 0; i < span.Count; i++)
			{
				var (day, (result, pending)) = (span[i], results[i]);
				var file = Path.Combine(CacheDirectory, CacheName(day));
				if (!result.Found) { error ??= result.Error; continue; }
				if (pending is not null)
				{
					file = Path.Combine(CacheDirectory, PartialName(day));
					await WriteGeoJsonAsync(file, pending.Reports, cancellationToken).ConfigureAwait(false);
					fresh.Add((day, pending));
				}
				else if (!File.Exists(file)) { error ??= result.Error; continue; }
				days.Add((day, file));
				var d = day;
				items.AddRange((result.Reports ?? Array.Empty<StormReportItem>()).Select(r => r with { Day = d }));
			}
			if (days.Count == 0) return new StormReportResult(false, 0, 0, 0, error ?? "SPC storm reports unavailable.");

			var rangeFile = Path.Combine(CacheDirectory, RangeCacheName(first, last));
			await WriteRangeAsync(rangeFile, days, cancellationToken).ConfigureAwait(false);
			return Found(items) with { FullRemarks = fresh.Count == 0 ? null : FinishRangeAsync(rangeFile, days, fresh, cancellationToken) };
		}

		// The range's fresh days get their full remarks and their real cache files; then the range file is rebuilt from
		// those. False when anything failed (the range keeps SPC's remarks; its days are fetched again next time).
		private async Task<bool> FinishRangeAsync(string rangeFile, List<(DateOnly Day, string File)> days,
			List<(DateOnly Day, FreshDay Fresh)> fresh, CancellationToken ct)
		{
			try
			{
				await Task.WhenAll(fresh.Select(f => FinishDayAsync(f.Day, f.Fresh, ct))).ConfigureAwait(false);
				var final = days.Select(d => (d.Day, File: fresh.Any(f => f.Day == d.Day) ? Path.Combine(CacheDirectory, CacheName(d.Day)) : d.File)).ToList();
				await WriteRangeAsync(rangeFile, final, ct).ConfigureAwait(false);
				foreach (var (day, _) in fresh)
				{
					try { File.Delete(Path.Combine(CacheDirectory, PartialName(day))); }
					catch (IOException) { } // another range may be reading it; the next fetch of the day overwrites it
				}
				return true;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "Storm reports: the range's full remarks could not be written");
				return false;
			}
		}

		// The range file: every day's features as they are, each with "day" added. Rebuilt on every call (the day files
		// are cached, so this is a local copy, and a day that failed before may have come in since).
		private static Task WriteRangeAsync(string rangeFile, List<(DateOnly Day, string File)> days, CancellationToken ct) =>
			AtomicWriteAsync(rangeFile, async stream =>
			{
				await using var writer = new Utf8JsonWriter(stream);
				writer.WriteStartObject();
				writer.WriteString("type", "FeatureCollection");
				writer.WriteStartArray("features");
				foreach (var (day, file) in days)
				{
					using var doc = JsonDocument.Parse(await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false));
					if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array) continue;
					var dayText = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
					foreach (var f in features.EnumerateArray())
					{
						writer.WriteStartObject();
						foreach (var part in f.EnumerateObject())
						{
							if (part.NameEquals("properties") && part.Value.ValueKind == JsonValueKind.Object)
							{
								writer.WriteStartObject("properties");
								foreach (var p in part.Value.EnumerateObject()) p.WriteTo(writer);
								writer.WriteString("day", dayText);
								writer.WriteEndObject();
							}
							else
							{
								part.WriteTo(writer);
							}
						}
						writer.WriteEndObject();
					}
				}
				writer.WriteEndArray();
				writer.WriteEndObject();
				await writer.FlushAsync(ct).ConfigureAwait(false);
			}, ct);

		// Important: THE ONE WAY A FOUND RESULT IS BUILT: the counts are taken from the list, so the rows and the numbers
		// can never disagree (an unknown kind counts nowhere, as before). Internal for tests.
		internal static StormReportResult Found(IReadOnlyList<StormReportItem> items) =>
			new(true, items.Count(i => i.Kind == "torn"), items.Count(i => i.Kind == "wind"), items.Count(i => i.Kind == "hail"),
				null, items);

		// When a fetch failed: keep the last-known-good file (returning its reports) rather than blanking the
		// overlay; only surface an error if there's nothing cached to fall back on.
		private static StormReportResult AnyOkOrCache(bool anyOk, List<ReportPoint> reports, string cacheFile, DateOnly day, string error)
		{
			if (!anyOk && File.Exists(cacheFile))
			{
				return Found(ReadItems(cacheFile));
			}
			return new StormReportResult(false, 0, 0, 0, error);
		}

		// Fetches one report CSV, preferring the "filtered" (deduped / quality-controlled) file SPC verifies
		// against, but falling back to the raw file when filtered is missing - SPC only began publishing the
		// filtered files ~2012, so older archive dates (still a valid replay target) have only the raw ones.
		// Both share the same 8-column layout (the magnitude header name varies but we skip by "Time"), so
		// either parses identically. Returns null only when BOTH are non-success (a normal 404 for a type
		// with no reports, or a date SPC doesn't archive).
		private async Task<string?> FetchCsvAsync(DateOnly day, string slug, CancellationToken ct)
		{
			return await TryGetAsync($"{ReportsBase}/{day:yyMMdd}_rpts_filtered_{slug}.csv", ct).ConfigureAwait(false)
				?? await TryGetAsync($"{ReportsBase}/{day:yyMMdd}_rpts_{slug}.csv", ct).ConfigureAwait(false);
		}

		private async Task<string?> TryGetAsync(string url, CancellationToken ct)
		{
			using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
			return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
		}

		// -- Full-remark enrichment from the IEM LSR feed --

		// The SPC report kind -> the IEM LSR `type` code(s) it can match. Wind covers both measured gust (G)
		// and damage (D); tornado and hail are single codes.
		private static string[] LsrTypesFor(string kind) => kind switch
		{
			"torn" => new[] { "T" },
			"hail" => new[] { "H" },
			_ => new[] { "G", "D" }, // wind
		};

		// The convective day's national LSRs (12Z to 12Z, the day's own window), or none. Best-effort: any failure
		// leaves the SPC snippets intact, so this never throws but for a cancel.
		private async Task<List<Lsr>> FetchLsrsOrNoneAsync(DateOnly day, CancellationToken ct)
		{
			var startUtc = new DateTime(day.Year, day.Month, day.Day, 12, 0, 0, DateTimeKind.Utc);
			try
			{
				return await FetchIemLsrsAsync(startUtc, startUtc.AddDays(1), ct).ConfigureAwait(false);
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "IEM LSR enrichment skipped");
				return [];
			}
		}

		// Replaces each SPC report's (truncated) comment with the matched LSR's full remark.
		private static void EnrichWithIem(DateOnly day, List<ReportPoint> reports, List<Lsr> lsrs)
		{
			if (reports.Count == 0 || lsrs.Count == 0) { return; }

			var feedT = RadarPerfCounters.BeginFeed();
			for (var i = 0; i < reports.Count; i++)
			{
				var r = reports[i];
				var at = AbsTime(day, r.Time);
				if (at is null) { continue; }

				var remark = BestRemark(r.Kind, r.Lat, r.Lon, at.Value, lsrs);
				if (!string.IsNullOrWhiteSpace(remark))
				{
					reports[i] = r with { Comments = remark.Trim() };
				}
			}
			RadarPerfCounters.EndFeed(feedT, "reports");
		}

		// Finds the fullest matching LSR remark for a report: same type group, within tolerance in BOTH time
		// (<=20 min) and location (<=0.3 deg), minimizing a combined time+distance score (the true match sits at
		// ~0 of both). Returns null when nothing matches, so the SPC snippet is kept.
		private static string? BestRemark(string kind, double lat, double lon, DateTime atUtc, List<Lsr> lsrs)
		{
			var types = LsrTypesFor(kind);
			string? best = null;
			var bestScore = double.MaxValue;
			foreach (var l in lsrs)
			{
				if (Array.IndexOf(types, l.Type) < 0) { continue; }
				var dtMin = Math.Abs((l.ValidUtc - atUtc).TotalMinutes);
				if (dtMin > 20) { continue; }
				var dLat = Math.Abs(l.Lat - lat);
				var dLon = Math.Abs(l.Lon - lon);
				if (dLat > 0.3 || dLon > 0.3) { continue; }

				var distKm = Math.Sqrt(dLat * dLat + dLon * dLon) * 111.0;
				var score = dtMin + distKm * 0.25;
				if (score < bestScore)
				{
					bestScore = score;
					best = l.Remark;
				}
			}
			return best;
		}

		// SPC report time is UTC HHMM over the 12Z->12Z convective day: hours >=12 fall on the START date,
		// hours <12 on the next day. Returns the absolute UTC instant, or null if the field isn't HHMM.
		private static DateTime? AbsTime(DateOnly day, string hhmm)
		{
			var t = (hhmm ?? string.Empty).Trim();
			if (t.Length is < 3 or > 4 || !int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out _))
			{
				return null;
			}
			t = t.PadLeft(4, '0');
			if (!int.TryParse(t.AsSpan(0, 2), out var hh) || !int.TryParse(t.AsSpan(2, 2), out var mm) ||
				hh > 23 || mm > 59)
			{
				return null;
			}
			var d = hh >= 12 ? day : day.AddDays(1);
			return new DateTime(d.Year, d.Month, d.Day, hh, mm, 0, DateTimeKind.Utc);
		}

		// Parses the IEM LSR GeoJSON into the subset we match on. Keeps only the types we can match (T/H/G/D)
		// with a non-empty remark, so the match loop stays small.
		private async Task<List<Lsr>> FetchIemLsrsAsync(DateTime startUtc, DateTime endUtc, CancellationToken ct)
		{
			var url = $"{IemLsrBase}?sts={startUtc:yyyy-MM-ddTHH:mm}Z&ets={endUtc:yyyy-MM-ddTHH:mm}Z";
			var list = new List<Lsr>();

			using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
			if (!response.IsSuccessStatusCode) { return list; }

			await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
			using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
			if (!doc.RootElement.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
			{
				return list;
			}

			var feedT = RadarPerfCounters.BeginFeed(); // the national LSR walk (PERF PROBE, see EnsureReportsAsync)
			try
			{
				ReadLsrs(features, list);
			}
			finally { RadarPerfCounters.EndFeed(feedT, "reports"); }
			return list;
		}

		private static void ReadLsrs(JsonElement features, List<Lsr> list)
		{
			foreach (var f in features.EnumerateArray())
			{
				if (!f.TryGetProperty("properties", out var p)) { continue; }
				var type = GetString(p, "type");
				if (type is not ("T" or "H" or "G" or "D")) { continue; }
				var remark = GetString(p, "remark");
				if (string.IsNullOrWhiteSpace(remark)) { continue; }

				if (!TryGetCoords(f, p, out var lat, out var lon)) { continue; }
				var valid = GetString(p, "valid");
				if (valid is null || !DateTimeOffset.TryParse(valid, CultureInfo.InvariantCulture,
						DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var vt))
				{
					continue;
				}

				list.Add(new Lsr(type, lat, lon, vt.UtcDateTime, remark));
			}
		}

		private static string? GetString(JsonElement obj, string name) =>
			obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

		// Coordinates from the geometry (preferred, [lon,lat]) or the properties lat/lon fallback.
		private static bool TryGetCoords(JsonElement feature, JsonElement props, out double lat, out double lon)
		{
			lat = lon = 0;
			if (feature.TryGetProperty("geometry", out var geom) &&
				geom.TryGetProperty("coordinates", out var coords) &&
				coords.ValueKind == JsonValueKind.Array && coords.GetArrayLength() >= 2 &&
				coords[0].TryGetDouble(out lon) && coords[1].TryGetDouble(out lat))
			{
				return true;
			}
			return props.TryGetProperty("lat", out var la) && la.TryGetDouble(out lat) &&
				props.TryGetProperty("lon", out var lo) && lo.TryGetDouble(out lon);
		}

		private readonly record struct Lsr(string Type, double Lat, double Lon, DateTime ValidUtc, string Remark);

		// Parses an SPC filtered-report CSV into points. Layout (torn/wind/hail share it, differing only in
		// the 2nd "magnitude" column name): Time, Mag, Location, County, State, Lat, Lon, Comments. The
		// header row (first field "Time") and any row with an unparseable lat/lon are skipped. Comment fields
		// are quoted when they contain commas, so a quote-aware split is required.
		private static void ParseInto(string csv, string kind, List<ReportPoint> into)
		{
			using var reader = new StringReader(csv);
			string? line;
			while ((line = reader.ReadLine()) is not null)
			{
				if (line.Length == 0) { continue; }
				var fields = SplitCsv(line);
				if (fields.Count < 7) { continue; }
				if (string.Equals(fields[0], "Time", StringComparison.OrdinalIgnoreCase)) { continue; } // header

				if (!double.TryParse(fields[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
					!double.TryParse(fields[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
				{
					continue;
				}

				into.Add(new ReportPoint(
					Kind: kind,
					Lat: lat,
					Lon: lon,
					Time: fields[0],
					Mag: fields[1],
					Location: fields[2],
					County: fields[3],
					State: fields[4],
					Comments: fields.Count > 7 ? fields[7] : string.Empty));
			}
		}

		// Minimal RFC-4180-ish CSV split for a single line: comma-separated, fields may be double-quoted
		// (which lets them contain commas), and "" inside a quoted field is a literal quote. Enough for SPC's
		// files, which quote only the Comments column.
		private static List<string> SplitCsv(string line)
		{
			var fields = new List<string>(8);
			var sb = new StringBuilder();
			var inQuotes = false;
			for (var i = 0; i < line.Length; i++)
			{
				var c = line[i];
				if (inQuotes)
				{
					if (c == '"')
					{
						if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } // escaped quote
						else { inQuotes = false; }
					}
					else { sb.Append(c); }
				}
				else if (c == '"') { inQuotes = true; }
				else if (c == ',') { fields.Add(sb.ToString()); sb.Clear(); }
				else { sb.Append(c); }
			}
			fields.Add(sb.ToString());
			return fields;
		}

		// Writes the point collection atomically (temp + move). Uses Utf8JsonWriter so comment text with
		// quotes/newlines is escaped correctly.
		private static Task WriteGeoJsonAsync(string cacheFile, List<ReportPoint> reports, CancellationToken ct) =>
			AtomicWriteAsync(cacheFile, async stream =>
			{
				await using var writer = new Utf8JsonWriter(stream);
				writer.WriteStartObject();
				writer.WriteString("type", "FeatureCollection");
				writer.WriteStartArray("features");
				foreach (var r in reports)
				{
					writer.WriteStartObject();
					writer.WriteString("type", "Feature");

					writer.WriteStartObject("geometry");
					writer.WriteString("type", "Point");
					writer.WriteStartArray("coordinates");
					writer.WriteNumberValue(r.Lon);
					writer.WriteNumberValue(r.Lat);
					writer.WriteEndArray();
					writer.WriteEndObject();

					writer.WriteStartObject("properties");
					writer.WriteString("kind", r.Kind);
					writer.WriteString("time", r.Time);
					writer.WriteString("mag", r.Mag);
					writer.WriteString("loc", r.Location);
					writer.WriteString("county", r.County);
					writer.WriteString("st", r.State);
					writer.WriteString("com", r.Comments);
					writer.WriteEndObject();

					writer.WriteEndObject();
				}
				writer.WriteEndArray();
				writer.WriteEndObject();
				await writer.FlushAsync(ct).ConfigureAwait(false);
			}, ct);

		// Reads a cached file back into rows (the immutable-reuse and fetch-failure paths) - the SAME fields the
		// writer above puts in, read the way storm-reports.js reads them. A malformed feature is skipped; an
		// unreadable file is an empty day. Internal for tests.
		internal static List<StormReportItem> ReadItems(string cacheFile)
		{
			var items = new List<StormReportItem>();
			try
			{
				using var doc = JsonDocument.Parse(File.ReadAllText(cacheFile));
				if (!doc.RootElement.TryGetProperty("features", out var features) ||
					features.ValueKind != JsonValueKind.Array)
				{
					return items;
				}
				foreach (var f in features.EnumerateArray())
				{
					if (!f.TryGetProperty("properties", out var p) ||
						!f.TryGetProperty("geometry", out var g) ||
						!g.TryGetProperty("coordinates", out var c) || c.ValueKind != JsonValueKind.Array || c.GetArrayLength() < 2)
					{
						continue;
					}
					static string S(JsonElement props, string name) =>
						props.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
					items.Add(new StormReportItem(S(p, "kind"), c[1].GetDouble(), c[0].GetDouble(),
						S(p, "time"), S(p, "mag"), S(p, "loc"), S(p, "county"), S(p, "st")));
				}
			}
			catch
			{
				// Unreadable cache -> an empty day rather than a failure.
			}
			return items;
		}

		private readonly record struct ReportPoint(
			string Kind, double Lat, double Lon, string Time, string Mag,
			string Location, string County, string State, string Comments);
	}
}
