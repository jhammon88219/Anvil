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
	/// `phenom` (TO/SV/FF, which warnings.js colors by), `cap_id` (the CAP URN), `vtec_key` (the event = our merge key),
	/// `expiration`, `prod_type`, and the IBW damage-threat TIER (see <see cref="ThreatTier"/>).
	///
	/// NORTH-STAR CHECK: every cycle we also fetch the WWA mapservice's id set as an independent
	/// cross-check and reconcile displayed-vs-CAP-vs-WWA into <see cref="WarningsHealthLog"/> (persisted
	/// to the cache folder), so divergence between what NWS has and what we show is diagnosable after
	/// the fact.
	///
	/// ROBUSTNESS: the active list is NOT proof that a warning is over. NWS serves outdated and incomplete lists now and
	/// then (2026-12-22, bugs.md S51: live tornado warnings left out for up to 28 s). So we keep our own set, one entry per
	/// NWS EVENT (its VTEC key, the same through every update), and a warning leaves it for two reasons only: its end time
	/// passed, or NWS published its cancellation. One missing from the list is looked up in the alert history (<see cref="HistoryUrl"/>).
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

		// The alert HISTORY (every message, cancellations included): asked only when the active list leaves out a warning still in
		// effect, for the messages sent since that warning's version. ~0.5 MB for an hour of a busy evening. Newest first.
		private const string HistoryUrl =
			"https://api.weather.gov/alerts?event=Tornado%20Warning,Severe%20Thunderstorm%20Warning,Flash%20Flood%20Warning,Special%20Marine%20Warning," +
			"Snow%20Squall%20Warning,Dust%20Storm%20Warning&limit=500&start=";

		// The history only settles whether a warning is over, so it may not hold up the new warnings of the same refresh for long.
		private static readonly TimeSpan HistoryTimeout = TimeSpan.FromSeconds(5);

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
		// How long a cancellation is remembered, so that an outdated list can't bring the warning back. Longer than any of them last.
		private static readonly TimeSpan CancelledMemory = TimeSpan.FromDays(1);

		private readonly WarningsHealthLog _health;
		private readonly Func<DateTimeOffset> _clock;

		// The warnings in effect, keyed by EVENT (EventKey). Mutated only from the (serial) refresh loop - one refresh at a
		// time, so no lock, though since 2026-10-12 a refresh runs on POOL threads (see RefreshAsync's Important:).
		private readonly Dictionary<string, ActiveWarning> _active = new();
		// Cancelled events -> when the cancellation was sent.
		private readonly Dictionary<string, DateTimeOffset> _cancelled = new();

		// One event's newest version. Features = its polygons: one, unless NWS ever sends a version in parts.
		private sealed record ActiveWarning(List<JsonNode> Features, DateTimeOffset Sent, DateTimeOffset Ends);

		private IEnumerable<JsonNode> ActiveFeatures => _active.Values.SelectMany(w => w.Features);

		// A descriptive User-Agent is REQUIRED by api.weather.gov (it 403s a blank UA) and harmless to the
		// WWA service. Accept is set per-request (geo+json for CAP; */* for the Akamai-fronted WWA
		// cross-check, which caches keyed on Accept - a no-Accept request can be served a stale empty).
		// Important: WarningsHealthLog writes ONE warnings-health-{stamp}.jsonl per app run into this same folder
		// (plus a rewritten -latest.md), so this is the one service with per-launch files to bound.
		public WarningService() : this("Warnings", null, () => DateTimeOffset.UtcNow) { }

		/// <summary>For tests: its own cache folder, scripted answers and clock, so a whole refresh runs as the app runs it.</summary>
		internal WarningService(string cacheSubfolder, HttpMessageHandler? handler, Func<DateTimeOffset> clock)
			: base(cacheSubfolder, "Anvil/1.0 (severe-weather app)",
				stampedLogPattern: "warnings-health-*.jsonl", keepStampedNewest: 15, handler: handler)
		{
			_clock = clock;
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
			if (!TryTransformCap(capJson, out var features, out var primaryIds, out var listUpdated))
			{
				RadarPerfCounters.EndFeed(feedT, "warnings");
				WriteFailedHealth("CAP response was not a GeoJSON FeatureCollection.");
				return Failed(cacheExists, "CAP response was not a GeoJSON FeatureCollection.");
			}

			var merge = ApplyFetch(features, _clock());
			RadarPerfCounters.EndFeed(feedT, "warnings");
			await CheckHeldAsync(merge.Held, cancellationToken).ConfigureAwait(false);

			// Write the merged set atomically (temp then move) so a partial write never blanks the cache.
			await WriteCollectionAsync(cacheFile, cancellationToken).ConfigureAwait(false);

			// NORTH-STAR CHECK: independent WWA cross-check (best-effort), then reconcile + persist.
			var crossIds = await WwaCrossCheckIdsAsync(cancellationToken).ConfigureAwait(false);
			feedT = RadarPerfCounters.BeginFeed();
			var health = WarningsHealthLog.Reconcile(
				DateTimeOffset.Now, ActiveIds, primaryIds, crossIds, merge.Summary, merge.Outdated, merge.Ended, listUpdated);
			_health.Write(health);

			var (tornado, severe, flashFlood, marine, snowSquall, dustStorm, threats) = CountByPhenom();
			var result = new WarningFetchResult(WarningFetchStatus.Updated, _active.Count, tornado, severe,
				Message: health.Verdict == "FEED_GAP" ? "The NWS list was outdated or incomplete: " + merge.Summary : null,
				FlashFloodCount: flashFlood, MarineCount: marine, Threats: threats, Targets: TargetsOf(ActiveFeatures),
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
				.Select(w => w.Features[0]["properties"])
				.Select(p => (Phenom: Str(p?["phenom"]), Tier: TierOf(p)))
				.ToList();
			return (tagged.Count(a => a.Phenom == "TO"), tagged.Count(a => a.Phenom == "SV"), tagged.Count(a => a.Phenom == "FF"),
				tagged.Count(a => a.Phenom == "MA"), tagged.Count(a => a.Phenom == "SQ"), tagged.Count(a => a.Phenom == "DS"),
				WarningThreatCounts.From(tagged));
		}

		private static int TierOf(JsonNode? props) =>
			props?["threat_tier"] is JsonValue v && v.TryGetValue<int>(out var t) ? t : 0;

		/// <summary>What one active list did to the set.</summary>
		/// <param name="Held">Events still in effect that the list left out: look them up in the history.</param>
		/// <param name="Outdated">Ids in the list that were ignored: a newer version, or a cancellation, had replaced them.</param>
		/// <param name="Ended">Ids in the list that are past their end time.</param>
		internal sealed record MergeOutcome(IReadOnlyList<string> Held, IReadOnlyList<string> Outdated, IReadOnlyList<string> Ended)
		{
			public string Summary => $"left out={Held.Count}, outdated={Outdated.Count}, ended={Ended.Count}";
		}

		/// <summary>
		/// The robustness core: folds one active list into the set, with <paramref name="now"/> as the clock. Adds what is new,
		/// takes the newest version of each event, removes what is past its end time or cancelled. Important: a warning the list
		/// leaves out STAYS (it is reported in <see cref="MergeOutcome.Held"/>), an empty list included: nothing in the list itself
		/// says whether it is complete. HTTP-free and <c>internal</c> for unit tests.
		/// </summary>
		internal MergeOutcome ApplyFetch(IReadOnlyList<JsonNode> fetched, DateTimeOffset now)
		{
			foreach (var (key, sent) in FullCancellations(fetched)) { Cancel(key, sent); }

			var listed = new HashSet<string>();
			var outdated = new List<string>();
			var warnings = fetched.Where(f => !IsCancellation(f)).ToList();
			foreach (var feature in warnings)
			{
				if (Take(feature, now)) { listed.Add(EventKey(feature)); }
				else { outdated.Add(FeatureId(feature)); }
			}

			Expire(now);
			var ended = warnings.Where(f => listed.Contains(EventKey(f)) && !_active.ContainsKey(EventKey(f))).Select(FeatureId).ToList();
			var held = _active.Keys.Where(k => !listed.Contains(k)).ToList();
			return new MergeOutcome(held, outdated, ended);
		}

		/// <summary>Folds the alert history into the set: cancellations and newer versions of the warnings it already holds.
		/// Important: it adds no event of its own - the history is full of warnings that are over.</summary>
		internal void ApplyHistory(IReadOnlyList<JsonNode> history, DateTimeOffset now)
		{
			foreach (var (key, sent) in FullCancellations(history))
			{
				if (_active.ContainsKey(key)) { Cancel(key, sent); }
			}
			foreach (var feature in history.Where(f => !IsCancellation(f) && _active.ContainsKey(EventKey(f)))) { Take(feature, now); }
			Expire(now);
		}

		// Adds a version, or replaces an older one. False = refused: a newer version or a later cancellation is known.
		private bool Take(JsonNode feature, DateTimeOffset now)
		{
			var key = EventKey(feature);
			var sent = SentAt(feature);
			if (_cancelled.TryGetValue(key, out var cancelled))
			{
				if (sent < cancelled) { return false; }
				// Sent together with the cancellation: only a part of the warning was cancelled, and this is the rest.
				_cancelled.Remove(key);
			}
			var parts = new List<JsonNode>();
			if (_active.TryGetValue(key, out var known))
			{
				if (sent < known.Sent) { return false; }
				if (sent == known.Sent) { parts.AddRange(known.Features.Where(f => FeatureId(f) != FeatureId(feature))); }
			}
			parts.Add(feature.DeepClone());
			_active[key] = new ActiveWarning(parts, sent, EndOf(feature, now));
			return true;
		}

		// A version sent at the same time as the cancellation or later is not what was cancelled.
		private void Cancel(string key, DateTimeOffset sent)
		{
			if (_active.TryGetValue(key, out var known))
			{
				if (known.Sent >= sent) { return; }
				_active.Remove(key);
			}
			_cancelled[key] = sent;
		}

		private void Expire(DateTimeOffset now)
		{
			foreach (var key in _active.Where(kv => now > kv.Value.Ends + ExpirationGrace).Select(kv => kv.Key).ToList()) { _active.Remove(key); }
			foreach (var key in _cancelled.Where(kv => now - kv.Value > CancelledMemory).Select(kv => kv.Key).ToList()) { _cancelled.Remove(key); }
		}

		// The events these messages cancel completely. Important: NWS also cancels PART of a warning (counties the storm has
		// left): that cancellation comes with a continuation (CON) of the same event, sent at the same time, and is not listed here.
		private static List<(string Key, DateTimeOffset Sent)> FullCancellations(IReadOnlyList<JsonNode> messages)
		{
			var continued = messages.Where(f => !IsCancellation(f)).Select(f => (EventKey(f), SentAt(f))).ToHashSet();
			return messages.Where(IsCancellation).Select(f => (EventKey(f), SentAt(f))).Where(c => !continued.Contains(c)).Distinct().ToList();
		}

		// Looks up the warnings the active list left out. When it can't be read they stay, and the next refresh asks again.
		private async Task CheckHeldAsync(IReadOnlyList<string> held, CancellationToken cancellationToken)
		{
			// Without a VTEC key no message can be matched to the warning: it stays until its end time.
			var since = held.Select(k => _active[k]).Where(w => Str(w.Features[0]["properties"]?["vtec_key"]).Length > 0)
				.Select(w => (DateTimeOffset?)w.Sent).Min();
			if (since is not { } start) { return; }
			try
			{
				using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
				limit.CancelAfter(HistoryTimeout);
				var url = HistoryUrl + start.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
				var json = await GetAsync(url, "application/geo+json", limit.Token).ConfigureAwait(false);
				var feedT = RadarPerfCounters.BeginFeed();
				if (TryTransformCap(json, out var messages, out _)) { ApplyHistory(messages, _clock()); }
				RadarPerfCounters.EndFeed(feedT, "warnings");
			}
			// Only a real cancel: running out of time throws this type too, and that is a history that can't be read.
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
			catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { }
		}

		/// <summary>The CAP ids of the warnings in the set.</summary>
		internal IReadOnlyCollection<string> ActiveIds => ActiveFeatures.Select(FeatureId).ToList();

		/// <summary>
		/// Transforms a CAP active-alerts geo+json body into our render-schema features (keyed by cap_id,
		/// carrying phenom/expiration/prod_type + the storm-based geometry) and collects their ids. Skips
		/// alerts without a polygon or a recognized event. Returns false if the body isn't a
		/// FeatureCollection at all (caller keeps last-known-good). Pure + <c>internal</c> for unit tests.
		/// </summary>
		internal static bool TryTransformCap(string capJson, out List<JsonNode> features, out List<string> ids) =>
			TryTransformCap(capJson, out features, out ids, out _);

		/// <inheritdoc cref="TryTransformCap(string, out List{JsonNode}, out List{string})"/>
		/// <param name="updated">The list's own time stamp, when it has one.</param>
		internal static bool TryTransformCap(string capJson, out List<JsonNode> features, out List<string> ids, out DateTimeOffset? updated)
		{
			updated = null;
			features = new List<JsonNode>();
			ids = new List<string>();
			try
			{
				var root = JsonNode.Parse(capJson);
				if (root?["features"] is not JsonArray arr)
				{
					return false;
				}
				if (DateTimeOffset.TryParse(Str(root["updated"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)) { updated = stamp; }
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
							["cap_id"] = id,              // CAP URN, new with every update (matches WWA cap_id)
							["expiration"] = Str(props["expires"]),
							["threat"] = threat,          // the IBW tag verbatim, lowercased ("" = base)
							["threat_tier"] = ThreatTier(threat), // 0/1/2 - warnings.js widens the outline by this
							["sent"] = Str(props["sent"]),     // issue time - the NowCast tiles' step order
							["area"] = Str(props["areaDesc"]), // "Cleveland, OK; McClain, OK" - the tiles' "where"
							["zone"] = FirstZone(props["geocode"]), // "AMZ450" - a marine warning's water (it has no state)
							["vtec_key"] = vtec?.Key ?? string.Empty, // "OUN.TO.W.12" - the merge key + the day list's join key
							["vtec_action"] = vtec?.Action ?? string.Empty, // "CAN" = a cancellation, never drawn
							["ends"] = vtec?.Ends is { } end ? end.ToString("o", CultureInfo.InvariantCulture) : string.Empty,
							// The warning's own text, for the map click (AlertPopup): what it says, what to do.
							["description"] = Str(props["description"]),
							["instruction"] = Str(props["instruction"]),
						},
					});
					if (vtec?.Action != "CAN") { ids.Add(id); }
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
			foreach (var feature in ActiveFeatures)
			{
				features.Add(feature.DeepClone());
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

		// One warning through all its updates: the VTEC key ("OUN.TO.W.116"), else the message's own id.
		private static string EventKey(JsonNode feature)
		{
			var key = Str(feature["properties"]?["vtec_key"]);
			return key.Length > 0 ? key : FeatureId(feature);
		}

		private static bool IsCancellation(JsonNode feature) => Str(feature["properties"]?["vtec_action"]) == "CAN";

		private static DateTimeOffset SentAt(JsonNode feature) => TimeOf(feature, "sent") ?? DateTimeOffset.MinValue;

		// When the warning itself ends (VTEC), else when its message expires, else a default lifetime from now. Important: the two
		// differ: the last statement of a warning ending at 19:15 expires at 19:19.
		private static DateTimeOffset EndOf(JsonNode feature, DateTimeOffset now) =>
			TimeOf(feature, "ends") ?? TimeOf(feature, "expiration") ?? now + DefaultLifetime;

		private static DateTimeOffset? TimeOf(JsonNode feature, string property) =>
			DateTimeOffset.TryParse(Str(feature["properties"]?[property]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
				? time.ToUniversalTime() : null;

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
