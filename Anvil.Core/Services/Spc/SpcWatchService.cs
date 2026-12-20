using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="ISpcWatchService"/>. Downloads the active Tornado / Severe Thunderstorm
	/// Watch polygons (plus NWS Flood Watches, zone-filled) and caches them on disk as GeoJSON; no WebView2 here - MainWindow maps the
	/// cache folder to the "spcwatches" virtual host so the page can fetch
	/// https://spcwatches/watches.geojson.
	///
	/// Source: the NWS WWA event-driven map service (`watch_warn_adv` MapServer, the
	/// `WatchesWarnings` layer 1). It serves the **official county-aggregated** watch geometry - the
	/// polygon is the union of the watch's counties, so it FOLLOWS COUNTY LINES (matching RadarScope)
	/// rather than the older SPC parallelogram box. We query only watches (`sig='A'`) of the two
	/// convective phenomena (`phenom` TO = tornado, SV = severe thunderstorm), as GeoJSON. The
	/// service is current-events-only, so everything returned is active - no client-side expiry
	/// filtering needed. Each feature carries `prod_type` (label), `phenom` (TO/SV - the page colors
	/// by this), and `expiration`.
	/// </summary>
	public sealed class SpcWatchService : CachingHttpService, ISpcWatchService
	{
		/// <summary>WebView virtual host the cached file is served under (shared contract; the
		/// view owns the actual mapping).</summary>
		public const string CacheHostName = "spcwatches";
		/// <summary>The cached file's name inside <see cref="CachingHttpService.CacheDirectory"/>. Public for the native map,
		/// which reads the file directly instead of through the WebView's virtual host.</summary>
		public const string CacheFileName = "watches.geojson";

		// WWA MapServer, layer 1 = "WatchesWarnings" (county-aggregated polygons), filtered to WATCHES (sig
		// 'A') of phenom TO/SV + the flood family: FA (Flood Watch, one feature PER ZONE), FL (river Flood
		// Watch) and FF (Flash Flood Watch - rare but STILL ISSUED, so keep it: Grand Junction put one out on
		// 2026-12-18 for an ice jam), WGS84 (outSR=4326). `wfo` + `event` (the ETN) are what count flood watches per WATCH
		// rather than per zone. Split into a base + format so we can also ask for JUST the count to
		// corroborate a suspicious empty GeoJSON - see the RefreshAsync guard.
		private const string QueryBase =
			"https://mapservices.weather.noaa.gov/eventdriven/rest/services/WWA/watch_warn_adv/MapServer/1/query" +
			"?where=sig%3D%27A%27%20AND%20phenom%20IN%20%28%27TO%27%2C%27SV%27%2C%27FA%27%2C%27FL%27%2C%27FF%27%29" +
			"&outFields=prod_type%2Cphenom%2Cexpiration%2Cwfo%2Cevent&returnGeometry=true&outSR=4326";
		private const string GeoJsonUrl = QueryBase + "&f=geojson";
		private const string CountUrl = QueryBase + "&returnCountOnly=true&f=json";

		// How long a run of (count-corroborated) empty fetches must last before "no watches" is believed -
		// see the hold in RefreshAsync. Longest spurious run seen was 3 cycles (~6 min).
		private static readonly TimeSpan EmptyHold = TimeSpan.FromMinutes(15);
		private DateTimeOffset? _emptySince;

		// The cache file holds an answer from THIS run. Until then it is an earlier run's, hours or days old: watches in it
		// may have been cancelled since (a cancelled one keeps its future `expiration`), so it is never shown or held.
		private bool _cacheIsThisRuns;

		public SpcWatchService() : base("SpcWatches")
		{
			// Important: MUST send an Accept header - this NOAA endpoint (Akamai-fronted) caches keyed on Accept
			// (Vary: Accept). HttpClient sends none by default, landing in a rarely-populated cache
			// partition that can serve a stale EMPTY FeatureCollection for a whole TTL after an origin
			// republish, while browsers (Accept: */*) get real data. See WarningService for the full story.
			Http.DefaultRequestHeaders.Accept.ParseAdd("*/*");
		}

		public string WatchesUrl => $"https://{CacheHostName}/{CacheFileName}";

		public async Task<SpcWatchFetchResult> RefreshAsync(CancellationToken cancellationToken = default)
		{
			var cacheFile = Path.Combine(CacheDirectory, CacheFileName);
			var cacheExists = File.Exists(cacheFile);

			try
			{
				var json = await Http.GetStringAsync(GeoJsonUrl, cancellationToken).ConfigureAwait(false);

				// Only cache a real FeatureCollection. An ArcGIS error object lacks a features array; in
				// that case keep the last-known-good cache instead of blanking it.
				// PERF PROBE (perf.ui "feedBy"): the parse is timed when it runs on the UI thread. Grep RadarPerfCounters.
				RadarPerfCounters.NoteFeedRefresh("watches");
				var feedT = RadarPerfCounters.BeginFeed();
				var parsed = TryGetFeatureCounts(json, out var features, out var count, out var tornado, out var severe, out var flood);
				RadarPerfCounters.EndFeed(feedT, "watches");
				if (!parsed)
				{
					return Failed(cacheExists, "Response was not a GeoJSON FeatureCollection.");
				}

				// Important: An EMPTY GeoJSON is SUSPECT, not trusted - this event-driven origin intermittently
				// emits a spurious empty set while the count endpoint still reports active features.
				// Corroborate before caching an empty (which would blank the map): only accept it if the
				// lighter count endpoint AGREES the set is really zero. See WarningService for the story.
				if (features == 0 && await RemoteCountAsync(cancellationToken).ConfigureAwait(false) is > 0)
				{
					return Failed(cacheExists, "Empty GeoJSON contradicted by a non-zero count — kept last-known-good.");
				}

				// Important: ...and an empty the count AGREES with is still not trusted at once: the origin flaps to a
				// whole-service empty (GeoJSON AND count both 0) for 1-3 cycles at a time, every 10-20 min on a
				// busy day (measured 2026-10-09: 64 -> 0 -> 64, runs up to 6 min) - every watch on the map blinked.
				// Hold the last-known-good set until the empty has lasted EmptyHold, pruning watches whose own
				// `expiration` has passed so a real expiry still clears on time; only an early cancellation of
				// the LAST watches lingers, by at most EmptyHold.
				var now = DateTimeOffset.UtcNow;
				if (features > 0)
				{
					_emptySince = null;
				}
				else if (cacheExists && now - (_emptySince ??= now) < EmptyHold)
				{
					var cached = await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);

					// An earlier run's file is too old to show, but it can still cast doubt: if it names watches that
					// should be in effect now, this empty may be the flap above, so say "failed" (tried again in
					// seconds) rather than "no watches".
					if (!_cacheIsThisRuns && AnyStillInEffect(cached, now))
					{
						return Failed(cacheExists, "The feed is empty, but watches from the last run have not expired. Checking again.");
					}

					feedT = RadarPerfCounters.BeginFeed();
					var held = PruneExpired(cached, now);
					int heldFeatures = 0, hc = 0, ht = 0, hs = 0, hf = 0;
					var heldOk = held is not null && TryGetFeatureCounts(held, out heldFeatures, out hc, out ht, out hs, out hf);
					RadarPerfCounters.EndFeed(feedT, "watches");
					if (held is not null && heldOk && heldFeatures > 0)
					{
						await AtomicWriteAsync(cacheFile, held, cancellationToken).ConfigureAwait(false);
						return new SpcWatchFetchResult(SpcWatchFetchStatus.Updated, hc, ht, hs, hf,
							Message: $"Feed empty since {_emptySince:HH:mm:ss}Z — held last-known-good.");
					}
				}

				// Atomic write (temp then move) so a partial/failed write never blanks the last-known-good cache.
				await AtomicWriteAsync(cacheFile, json, cancellationToken).ConfigureAwait(false);
				_cacheIsThisRuns = true;

				return new SpcWatchFetchResult(SpcWatchFetchStatus.Updated, count, tornado, severe, flood);
			}
			// Only OUR cancel: HttpClient reports its 30 s timeout as a cancellation too, and that is a failed fetch.
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				// Never throw to the caller: keep last-known-good on disk and report it.
				return Failed(cacheExists, ex.Message);
			}
		}

		// Asks the server for JUST the matching feature count (returnCountOnly, Esri JSON - a different,
		// lighter code path than the GeoJSON export). Used to sanity-check a suspiciously-empty GeoJSON.
		// Returns the count, or -1 if the check itself failed (so "unknown" doesn't block accepting empty).
		private async Task<int> RemoteCountAsync(CancellationToken cancellationToken)
		{
			try
			{
				var json = await Http.GetStringAsync(CountUrl, cancellationToken).ConfigureAwait(false);
				if (JsonNode.Parse(json)?["count"] is JsonValue v && v.TryGetValue<int>(out var n))
				{
					return n;
				}
			}
			catch
			{
				// Count check failed - fall through to -1 ("unknown"); the caller won't block on it.
			}
			return -1;
		}

		private static SpcWatchFetchResult Failed(bool cacheExists, string message) =>
			new(cacheExists ? SpcWatchFetchStatus.FailedCacheKept : SpcWatchFetchStatus.FailedNoCache,
				Message: message);

		// Confirms the body is a GeoJSON FeatureCollection and returns its raw feature count, plus the
		// WATCH counts by `phenom` for the per-type NowCast rows and the card's total. A missing "features"
		// array (e.g. an ArcGIS {"error":...} object) returns false.
		// Important: A FLOOD WATCH IS ONE FEATURE PER ZONE (one watch today = dozens of features), so flood counts
		// DISTINCT wfo+phenom+event; TO/SV stay one per feature as before. The total is the rows' sum plus any
		// unexpected phenomenon per feature, so a stray type still shows as a total the rows don't add to.
		internal static bool TryGetFeatureCounts(string geoJson, out int features, out int count, out int tornado, out int severe, out int flood)
		{
			features = 0;
			count = 0;
			tornado = 0;
			severe = 0;
			flood = 0;
			try
			{
				if (JsonNode.Parse(geoJson)?["features"] is not JsonArray list)
				{
					return false;
				}

				features = list.Count;
				var other = 0;
				var floods = new System.Collections.Generic.HashSet<string>();
				foreach (var feature in list)
				{
					// Important: TryGetValue, not GetValue: a feature carrying a non-string phenom would THROW, and
					// the catch below turns any throw into "not a FeatureCollection" - i.e. one odd
					// property would discard a perfectly good fetch. An unreadable phenom just goes
					// uncounted.
					var props = feature?["properties"];
					if (props?["phenom"] is not JsonValue value ||
						!value.TryGetValue<string>(out var phenom))
					{
						continue;
					}

					if (phenom == "TO") { tornado++; }
					else if (phenom == "SV") { severe++; }
					else if (phenom is "FA" or "FL" or "FF") { floods.Add($"{Str(props, "wfo")}.{phenom}.{Str(props, "event")}"); }
					else { other++; }
				}
				flood = floods.Count;
				count = tornado + severe + flood + other;
				return true;
			}
			catch
			{
				// Malformed JSON - treat as a failed fetch (keep last-known-good).
			}
			return false;
		}

		// The cached FeatureCollection minus every feature whose `expiration` (ISO-8601 with offset, or epoch
		// ms) is at or before `now`; a feature with no readable expiration is kept. Null if unparseable.
		internal static string? PruneExpired(string geoJson, DateTimeOffset now)
		{
			try
			{
				if (JsonNode.Parse(geoJson) is not JsonObject root || root["features"] is not JsonArray list)
				{
					return null;
				}

				for (var i = list.Count - 1; i >= 0; i--)
				{
					if (list[i]?["properties"]?["expiration"] is JsonValue v && ExpiresAt(v) is { } exp && exp <= now)
					{
						list.RemoveAt(i);
					}
				}
				return root.ToJsonString();
			}
			catch
			{
				return null;
			}
		}

		/// <summary>Whether a cached FeatureCollection names any watch that has not expired by <paramref name="now"/>.</summary>
		internal static bool AnyStillInEffect(string geoJson, DateTimeOffset now) =>
			PruneExpired(geoJson, now) is { } left && TryGetFeatureCounts(left, out var features, out _, out _, out _, out _) && features > 0;

		private static DateTimeOffset? ExpiresAt(JsonValue v)
		{
			if (v.TryGetValue<string>(out var s))
			{
				return DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
					System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
			}
			return v.TryGetValue<long>(out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
		}

		private static string Str(JsonNode? props, string name) =>
			props?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : string.Empty;
	}
}
