using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="IWarningService"/>. Maintains the active, storm-based NWS Tornado / Severe
	/// Thunderstorm / Flash Flood / Special Marine WARNING polygons and caches them on disk as GeoJSON; no WebView2 here - MainWindow
	/// maps the cache folder to the "warnings" virtual host so the page can fetch
	/// https://warnings/warnings.geojson.
	///
	/// Important: SOURCE = the authoritative NWS CAP alerts API (`api.weather.gov/alerts/active`), NOT the WWA
	/// mapservice. We switched after catching the WWA `watch_warn_adv` service reporting ZERO active
	/// warnings while 24 were really out (its wrong-empty episodes were the "everything disappeared"
	/// bug, and same-source corroboration couldn't detect them). CAP is authoritative, stable, and its
	/// active feed already carries the storm-based polygon. We query the three storm-based warning events
	/// (Tornado / Severe Thunderstorm / Flash Flood) and TRANSFORM each alert into our render schema -
	/// `phenom` (TO/SV/FF, which warnings.js colors by), `cap_id` (the CAP URN = our merge key),
	/// `expiration`, `prod_type`, and the IBW damage-threat TIER (see <see cref="ThreatTier"/>).
	///
	/// NORTH-STAR CHECK: every cycle we also fetch the WWA mapservice's id set as an independent
	/// cross-check and reconcile displayed-vs-CAP-vs-WWA into <see cref="WarningsHealthLog"/> (persisted
	/// to the cache folder), so divergence between what NWS has and what we show is diagnosable after
	/// the fact.
	///
	/// ROBUSTNESS: even the authoritative source can blink, so we DON'T replace the display wholesale -
	/// we keep an in-memory set keyed by `cap_id`, MERGE each fetch in (<see cref="ApplyFetch"/>), and
	/// only drop a warning when it's genuinely gone (an authoritative complete snapshot omits it, a
	/// CONFIRMED all-clear, or past its `expiration`). A bad fetch can't lose active warnings.
	/// </summary>
	public sealed class WarningService : CachingHttpService, IWarningService
	{
		/// <summary>WebView virtual host the cached file is served under (shared contract; the
		/// view owns the actual mapping).</summary>
		public const string CacheHostName = "warnings";
		/// <summary>The cached file's name inside <see cref="CachingHttpService.CacheDirectory"/>. Public for the native map,
		/// which reads the file directly instead of through the WebView's virtual host.</summary>
		public const string CacheFileName = "warnings.geojson";

		// PRIMARY / render source: the authoritative CAP active-alerts feed, filtered to the two
		// convective warning events. Returns a geo+json FeatureCollection with storm-based polygons; each
		// alert's properties.id is the CAP URN (== WWA's cap_id). Fetched with Accept: application/geo+json.
		private const string CapUrl =
			"https://api.weather.gov/alerts/active?event=Tornado%20Warning,Severe%20Thunderstorm%20Warning,Flash%20Flood%20Warning,Special%20Marine%20Warning," +
			"Snow%20Squall%20Warning,Dust%20Storm%20Warning";

		// CROSS-CHECK only (never rendered): the WWA mapservice id set for the same warnings, so the
		// health log can compare the two independent NWS systems. cap_id, no geometry (lightweight).
		private const string WwaCrossCheckUrl =
			"https://mapservices.weather.noaa.gov/eventdriven/rest/services/WWA/watch_warn_adv/MapServer/1/query" +
			"?where=sig%3D%27W%27%20AND%20%28phenom%3D%27TO%27%20OR%20phenom%3D%27SV%27%20OR%20phenom%3D%27FF%27%20OR%20phenom%3D%27MA%27" +
			"%20OR%20phenom%3D%27SQ%27%20OR%20phenom%3D%27DS%27%29" +
			"&outFields=cap_id&returnGeometry=false&outSR=4326&f=geojson";

		// A warning may linger this long past its stated expiration before we prune it (clock-skew grace;
		// always the SAFE direction - showing a just-expired polygon briefly beats dropping a live one).
		private static readonly TimeSpan ExpirationGrace = TimeSpan.FromMinutes(2);
		// If a feature arrives with no parseable expiration, assume this lifetime so it can't linger forever.
		private static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(90);
		// Clearing the whole set to zero requires this many CONSECUTIVE "empty" cycles, so a single blink
		// of the authoritative source can't wipe active warnings.
		private const int EmptyConfirmations = 2;

		private readonly WarningsHealthLog _health;

		// The current active warning set, keyed by cap_id. Mutated only from the (serial) refresh loop - one refresh at a
		// time, so no lock, though since 2026-10-12 a refresh runs on POOL threads (see RefreshAsync's Important:).
		private readonly Dictionary<string, ActiveWarning> _active = new();
		private int _consecutiveEmpty;
		private string _lastClassification = "init";

		private readonly record struct ActiveWarning(JsonNode Feature, DateTimeOffset Expires);

		// A descriptive User-Agent is REQUIRED by api.weather.gov (it 403s a blank UA) and harmless to the
		// WWA service. Accept is set per-request (geo+json for CAP; */* for the Akamai-fronted WWA
		// cross-check, which caches keyed on Accept - a no-Accept request can be served a stale empty).
		// Important: WarningsHealthLog writes ONE warnings-health-{stamp}.jsonl per app run into this same folder
		// (plus a rewritten -latest.md), so this is the one service with per-launch files to bound.
		public WarningService() : base("Warnings", "Anvil/1.0 (severe-weather app)",
			stampedLogPattern: "warnings-health-*.jsonl", keepStampedNewest: 15)
		{
			_health = new WarningsHealthLog(CacheDirectory);
		}

		public string WarningsUrl => $"https://{CacheHostName}/{CacheFileName}";

		// Important: OFF THE UI THREAD: every await here (and in the helpers below) is ConfigureAwait(false), so the CAP parse +
		// merge, the cache re-serialize, the WWA cross-check parse, the health log and the fly-to targets all run on pool
		// threads - every 15 s on a storm day they used to land on the UI thread mid-pan (perf audit issue 4, 2026-10-12;
		// fixed WITHOUT a measured before - no warnings were out; perf.ui "feedMs" should read ~0 on the next storm day).
		// Safe because the ONE caller (WarningsViewModel's serial refresh loop) never overlaps two refreshes and hands
		// the result to the UI with _dispatcher.Post; nothing here touches a UI object.
		public async Task<WarningFetchResult> RefreshAsync(CancellationToken cancellationToken = default)
		{
			var cacheFile = Path.Combine(CacheDirectory, CacheFileName);
			var cacheExists = File.Exists(cacheFile);

			string capJson;
			try
			{
				capJson = await GetAsync(CapUrl, "application/geo+json", cancellationToken).ConfigureAwait(false);
			}
			// Only a real cancel: HttpClient's own timeout throws this type too, and that is a failed fetch.
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				// Network failure - leave the set + cache untouched (display persists); log it as a failure.
				WriteFailedHealth(ex.Message);
				return Failed(cacheExists, ex.Message);
			}

			// PERF PROBE (perf.ui "feedMs"): each Begin/EndFeed pair times a parse/merge/serialize stretch, counted only
			// when it ran on the UI thread. Grep RadarPerfCounters.
			RadarPerfCounters.NoteFeedRefresh("warnings");
			var feedT = RadarPerfCounters.BeginFeed();
			if (!TryTransformCap(capJson, out var features, out var primaryIds))
			{
				RadarPerfCounters.EndFeed(feedT, "warnings");
				WriteFailedHealth("CAP response was not a GeoJSON FeatureCollection.");
				return Failed(cacheExists, "CAP response was not a GeoJSON FeatureCollection.");
			}

			// CAP's active feed is the COMPLETE authoritative set (one page comfortably holds every active
			// warning nationwide), so its own feature count is the authoritative count for the merge.
			ApplyFetch(features, features.Count, DateTimeOffset.UtcNow);
			RadarPerfCounters.EndFeed(feedT, "warnings");

			// Write the merged set atomically (temp then move) so a partial write never blanks the cache.
			await WriteCollectionAsync(cacheFile, cancellationToken).ConfigureAwait(false);

			// NORTH-STAR CHECK: independent WWA cross-check (best-effort), then reconcile + persist.
			var crossIds = await WwaCrossCheckIdsAsync(cancellationToken).ConfigureAwait(false);
			feedT = RadarPerfCounters.BeginFeed();
			_health.Write(WarningsHealthLog.Reconcile(
				DateTimeOffset.Now, _active.Keys, primaryIds, crossIds, _lastClassification));

			var (tornado, severe, flashFlood, marine, snowSquall, dustStorm, threats) = CountByPhenom();
			var result = new WarningFetchResult(WarningFetchStatus.Updated, _active.Count, tornado, severe,
				FlashFloodCount: flashFlood, MarineCount: marine, Threats: threats, Targets: TargetsOf(_active.Values.Select(w => w.Feature)),
				SnowSquallCount: snowSquall, DustStormCount: dustStorm);
			RadarPerfCounters.EndFeed(feedT, "warnings");
			return result;
		}

		/// <summary>The active set as fly-to targets (id, phenom, tier, issue time, place, polygon + bbox) for the
		/// NowCast tiles' arrows. A feature with no readable coordinates is skipped - nothing to frame. Pure +
		/// internal for tests.</summary>
		internal static List<Models.WarningTarget> TargetsOf(IEnumerable<JsonNode> features)
		{
			var list = new List<Models.WarningTarget>();
			foreach (var f in features)
			{
				var props = f["properties"];
				var geom = f["geometry"];
				double w = double.MaxValue, s = double.MaxValue, e = double.MinValue, n = double.MinValue;
				void Walk(JsonNode? c)
				{
					if (c is not JsonArray a || a.Count == 0) { return; }
					if (a[0] is JsonValue && a.Count >= 2)
					{
						// A position: [lng, lat].
						var x = a[0]!.GetValue<double>();
						var y = a[1]!.GetValue<double>();
						w = Math.Min(w, x); e = Math.Max(e, x); s = Math.Min(s, y); n = Math.Max(n, y);
						return;
					}
					foreach (var child in a) { Walk(child); }
				}
				try { Walk(geom?["coordinates"]); } catch { continue; }
				if (w > e || s > n) { continue; }

				var sent = DateTimeOffset.TryParse(Str(props?["sent"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
					? t : DateTimeOffset.MinValue;
				var place = Str(props?["area"]).Split(';')[0].Trim();
				var ends = DateTimeOffset.TryParse(Str(props?["ends"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var t1)
					? t1 : default;
				list.Add(new Models.WarningTarget(FeatureId(f), Str(props?["phenom"]), TierOf(props), sent, place,
					geom!.ToJsonString(), w, s, e, n, Str(props?["vtec_key"]), ends, Str(props?["zone"])));
			}
			return list;
		}

		// Tallies the current active set by phenom (TO / SV / FF / MA / SQ / DS) and by damage-threat tier for the UI readout.
		private (int Tornado, int Severe, int FlashFlood, int Marine, int SnowSquall, int DustStorm, WarningThreatCounts Threats) CountByPhenom()
		{
			var tagged = _active.Values
				.Select(w => (Phenom: Str(w.Feature["properties"]?["phenom"]), Tier: TierOf(w.Feature["properties"])))
				.ToList();
			return (tagged.Count(a => a.Phenom == "TO"), tagged.Count(a => a.Phenom == "SV"), tagged.Count(a => a.Phenom == "FF"),
				tagged.Count(a => a.Phenom == "MA"), tagged.Count(a => a.Phenom == "SQ"), tagged.Count(a => a.Phenom == "DS"),
				WarningThreatCounts.From(tagged));
		}

		private static int TierOf(JsonNode? props) =>
			props?["threat_tier"] is JsonValue v && v.TryGetValue<int>(out var t) ? t : 0;

		/// <summary>
		/// The robustness core: folds one fetch (its <paramref name="fetched"/> features and the
		/// <paramref name="authoritative"/> count, -1 = unknown) into the running active set, using
		/// <paramref name="now"/> as the clock. Kept HTTP-free and <c>internal</c> so it can be unit-tested
		/// with scripted empty/partial/full/expired scenarios. Returns the resulting active count.
		/// </summary>
		internal int ApplyFetch(IReadOnlyList<JsonNode> fetched, int authoritative, DateTimeOffset now)
		{
			// 1) MERGE: add/update every fetched feature by id. This alone means a partial fetch never
			//    loses the warnings it omitted - they stay from a previous cycle.
			var fetchedIds = new HashSet<string>();
			foreach (var feature in fetched)
			{
				var id = FeatureId(feature);
				fetchedIds.Add(id);
				_active[id] = new ActiveWarning(feature.DeepClone(), FeatureExpiry(feature, now));
			}

			// 2) RECONCILE: only prune based on absence when we trust this fetch as a COMPLETE snapshot.
			var complete = authoritative >= 0 && fetched.Count == authoritative;
			var bothEmpty = fetched.Count == 0 && authoritative == 0;
			var dropped = 0;
			if (bothEmpty)
			{
				// "Nothing active" - require repeated agreement before wiping, so a one-cycle blink of the
				// source can't clear a live set.
				if (++_consecutiveEmpty >= EmptyConfirmations)
				{
					dropped = _active.Count;
					_active.Clear();
					_lastClassification = "cleared";
				}
				else
				{
					_lastClassification = "blink-held";
				}
			}
			else
			{
				_consecutiveEmpty = 0;
				if (complete && fetched.Count > 0)
				{
					// Trustworthy full snapshot: drop anything the source no longer lists (a cancelled or
					// expired warning) promptly, instead of waiting for its expiration.
					foreach (var goneKey in _active.Keys.Where(k => !fetchedIds.Contains(k)).ToList())
					{
						_active.Remove(goneKey);
						dropped++;
					}
					_lastClassification = $"complete(dropped={dropped})";
				}
				else
				{
					// Partial / spurious-empty / count-unknown: keep the union; step 3 caps staleness.
					_lastClassification = fetched.Count == 0 ? "spurious-empty-held" : "partial-held";
				}
			}

			// 3) EXPIRE: hard cap on staleness - a warning past its own expiration (or a cancelled one that
			//    lingered because we only ever saw partial fetches) is dropped regardless.
			foreach (var kv in _active.Where(kv => now > kv.Value.Expires + ExpirationGrace).ToList())
			{
				_active.Remove(kv.Key);
			}

			return _active.Count;
		}

		/// <summary>Test hook: the ids currently in the active set.</summary>
		internal IReadOnlyCollection<string> ActiveIds => _active.Keys.ToList();

		/// <summary>
		/// Transforms a CAP active-alerts geo+json body into our render-schema features (keyed by cap_id,
		/// carrying phenom/expiration/prod_type + the storm-based geometry) and collects their ids. Skips
		/// alerts without a polygon or a recognized event. Returns false if the body isn't a
		/// FeatureCollection at all (caller keeps last-known-good). Pure + <c>internal</c> for unit tests.
		/// </summary>
		internal static bool TryTransformCap(string capJson, out List<JsonNode> features, out List<string> ids)
		{
			features = new List<JsonNode>();
			ids = new List<string>();
			try
			{
				if (JsonNode.Parse(capJson)?["features"] is not JsonArray arr)
				{
					return false;
				}
				foreach (var f in arr)
				{
					var props = f?["properties"];
					var geom = f?["geometry"];
					if (props is null || geom is null)
					{
						continue; // no polygon -> can't render (rare for storm-based warnings)
					}
					var evt = Str(props["event"]);
					var phenom = PhenomForEvent(evt);
					var id = Str(props["id"]);
					if (phenom is null || string.IsNullOrEmpty(id))
					{
						continue; // not one of our three events, or no id to key on
					}
					var threat = DamageThreat(props["parameters"], phenom);
					var vtec = Models.Vtec.Parse(VtecString(props["parameters"]));
					features.Add(new JsonObject
					{
						["type"] = "Feature",
						["geometry"] = geom.DeepClone(),
						["properties"] = new JsonObject
						{
							["phenom"] = phenom,          // TO/SV/FF - warnings.js colors by this
							["prod_type"] = evt,          // human label
							["cap_id"] = id,              // CAP URN = merge key (matches WWA cap_id)
							["expiration"] = Str(props["expires"]),
							["threat"] = threat,          // the IBW tag verbatim, lowercased ("" = base)
							["threat_tier"] = ThreatTier(threat), // 0/1/2 - warnings.js widens the outline by this
							["sent"] = Str(props["sent"]),     // issue time - the NowCast tiles' step order
							["area"] = Str(props["areaDesc"]), // "Cleveland, OK; McClain, OK" - the tiles' "where"
							["zone"] = FirstZone(props["geocode"]), // "AMZ450" - a marine warning's water (it has no state)
							["vtec_key"] = vtec?.Key ?? string.Empty, // "OUN.TO.W.12" - the Warnings day list's join key
							["ends"] = vtec?.Ends is { } end ? end.ToString("o", CultureInfo.InvariantCulture) : string.Empty,
							// The warning's own text, for the map click (AlertPopup): who issued it, what it says, what to do.
							["sender"] = Str(props["senderName"]),
							["description"] = Str(props["description"]),
							["instruction"] = Str(props["instruction"]),
						},
					});
					ids.Add(id);
				}
				return true;
			}
			catch
			{
				return false;
			}
		}

		// CAP's parameters.VTEC is an array of one string ("/O.CON.KOUN.TO.W.0012.000000T0000Z-261021T1830Z/").
		private static string VtecString(JsonNode? parameters) =>
			parameters?["VTEC"] is JsonArray arr && arr.Count > 0 ? Str(arr[0]) : Str(parameters?["VTEC"]);

		// Maps a CAP event name to our phenom code (the six we query). Important: FF and MA are EXACT matches: "Flood
		// Warning" (areal, river) and "Flash Flood Statement" (a follow-up) are different products, and so is
		// "Marine Weather Statement" (an SMW's follow-up; CAP re-issues the warning itself on a CON/EXT).
		// SQ and DS (2026-12-11) are storm-based polygons too. SQ joined the map and the Warnings list on 2026-12-14; DS
		// still reaches only its NowCast tile (WarningsViewModel.IsListedPhenom).
		private static string? PhenomForEvent(string evt) =>
			evt.StartsWith("Tornado", StringComparison.OrdinalIgnoreCase) ? "TO" :
			evt.StartsWith("Severe Thunderstorm", StringComparison.OrdinalIgnoreCase) ? "SV" :
			evt.Equals("Flash Flood Warning", StringComparison.OrdinalIgnoreCase) ? "FF" :
			evt.Equals("Special Marine Warning", StringComparison.OrdinalIgnoreCase) ? "MA" :
			evt.Equals("Snow Squall Warning", StringComparison.OrdinalIgnoreCase) ? "SQ" :
			evt.Equals("Dust Storm Warning", StringComparison.OrdinalIgnoreCase) ? "DS" :
			null;

		// The Impact-Based Warning damage-threat tag CAP carries in `parameters` (each value an array of one
		// string): tornadoDamageThreat CONSIDERABLE (= PDS) / CATASTROPHIC (= Tornado Emergency);
		// thunderstormDamageThreat CONSIDERABLE / DESTRUCTIVE; flashFloodDamageThreat CONSIDERABLE /
		// CATASTROPHIC (= Flash Flood Emergency). Read ONLY the parameter that belongs to the phenom - an SV
		// warning also carries a tornadoDetection tag, and that is not its damage threat. "" = base tag.
		private static string DamageThreat(JsonNode? parameters, string phenom)
		{
			var key = phenom switch
			{
				"TO" => "tornadoDamageThreat",
				"SV" => "thunderstormDamageThreat",
				"FF" => "flashFloodDamageThreat",
				_ => null,
			};
			if (key is null || parameters?[key] is not JsonNode node) { return string.Empty; }
			var raw = node is JsonArray arr ? (arr.Count > 0 ? Str(arr[0]) : string.Empty) : Str(node);
			return raw.Trim().ToLowerInvariant();
		}

		/// <summary>
		/// The damage-threat tag as a tier the map and the card share: 0 = base, 1 = considerable (a PDS
		/// tornado, a considerable flash flood), 2 = the TOP tier (catastrophic = an Emergency; SV's
		/// "destructive" is its own top tag). Internal for tests.
		/// </summary>
		internal static int ThreatTier(string threat) => threat switch
		{
			"catastrophic" or "destructive" => 2,
			"considerable" => 1,
			_ => 0,
		};

		// Serializes the current active set as a GeoJSON FeatureCollection and moves it over the cache
		// file. Each stored feature is deep-cloned again so the in-memory copies stay parentless (a JsonNode
		// can only be attached to one parent) and reusable next cycle.
		private async Task WriteCollectionAsync(string cacheFile, CancellationToken cancellationToken)
		{
			var feedT = RadarPerfCounters.BeginFeed();
			var features = new JsonArray();
			foreach (var w in _active.Values)
			{
				features.Add(w.Feature.DeepClone());
			}
			var collection = new JsonObject { ["type"] = "FeatureCollection", ["features"] = features };
			var text = collection.ToJsonString();
			RadarPerfCounters.EndFeed(feedT, "warnings");

			await AtomicWriteAsync(cacheFile, text, cancellationToken).ConfigureAwait(false);
		}

		// Fetches the WWA mapservice's active-warning cap_id set for the north-star cross-check. Best-effort:
		// returns null if it fails, so a WWA hiccup never affects the rendered set - only the health log.
		private async Task<IReadOnlyCollection<string>?> WwaCrossCheckIdsAsync(CancellationToken cancellationToken)
		{
			try
			{
				// */* + cache-bust: the WWA endpoint is Akamai-fronted (caches keyed on Accept; a stale edge
				// copy otherwise). ArcGIS ignores the unknown cache-buster.
				var json = await GetAsync(Bust(WwaCrossCheckUrl), "*/*", cancellationToken).ConfigureAwait(false);
				var feedT = RadarPerfCounters.BeginFeed();
				try
				{
					if (JsonNode.Parse(json)?["features"] is JsonArray arr)
					{
						var set = new HashSet<string>();
						foreach (var f in arr)
						{
							var id = Str(f?["properties"]?["cap_id"]);
							if (!string.IsNullOrEmpty(id)) { set.Add(id); }
						}
						return set;
					}
				}
				finally { RadarPerfCounters.EndFeed(feedT, "warnings"); }
			}
			catch
			{
				// Cross-check unavailable this cycle - reported as CrossCheckCount = -1 in the health log.
			}
			return null;
		}

		// GET with an explicit Accept header (the two sources want different ones; see the ctor note).
		private async Task<string> GetAsync(string url, string accept, CancellationToken cancellationToken)
		{
			using var req = new HttpRequestMessage(HttpMethod.Get, url);
			req.Headers.Accept.ParseAdd(accept);
			using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
			resp.EnsureSuccessStatusCode();
			return await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
		}

		private void WriteFailedHealth(string note) =>
			_health.Write(new WarningsHealth(
				DateTimeOffset.Now, _active.Count, -1, -1,
				Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>(),
				"fetch-failed", "FETCH_FAILED", note));

		// Appends a per-request cache-buster so a CDN can't serve a stale edge copy for this real-time feed.
		private static string Bust(string url) => url + "&_=" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

		// Stable per-warning id: the CAP identifier when present, else a composite of identifying fields.
		private static string FeatureId(JsonNode feature)
		{
			var props = feature["properties"];
			var cap = Str(props?["cap_id"]);
			if (!string.IsNullOrEmpty(cap))
			{
				return cap;
			}
			return string.Join('|', Str(props?["phenom"]), Str(props?["prod_type"]), Str(props?["expiration"]));
		}

		// Parses the feature's stated expiration (ISO-8601 with offset, e.g. 2026-07-21T16:15:00-05:00) to
		// UTC; falls back to a default lifetime from now if it's missing/unparseable.
		private static DateTimeOffset FeatureExpiry(JsonNode feature, DateTimeOffset now)
		{
			var expStr = Str(feature["properties"]?["expiration"]);
			if (!string.IsNullOrEmpty(expStr) &&
				DateTimeOffset.TryParse(expStr, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exp))
			{
				return exp.ToUniversalTime();
			}
			return now + DefaultLifetime;
		}

		private static string Str(JsonNode? node)
		{
			if (node is JsonValue v)
			{
				return v.TryGetValue<string>(out var s) ? s : v.ToString();
			}
			return node?.ToString() ?? string.Empty;
		}

		// CAP's geocode.UGC list -> its first code ("AMZ450"); "" when CAP gave none.
		internal static string FirstZone(JsonNode? geocode) =>
			geocode?["UGC"] is JsonArray ugc && ugc.Count > 0 ? Str(ugc[0]).Trim() : string.Empty;

		private static WarningFetchResult Failed(bool cacheExists, string message) =>
			new(cacheExists ? WarningFetchStatus.FailedCacheKept : WarningFetchStatus.FailedNoCache,
				Message: message);
	}
}
