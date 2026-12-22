using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="ISpcOutlookService"/>. Downloads SPC outlook GeoJSON with
	/// HttpClient and caches it on disk; <c>SpcOutlookCatalog</c> holds the editable
	/// source-URL table. No WebView2 here - MainWindow maps the cache folder to the
	/// "spcoutlooks" virtual host so the page can fetch https://spcoutlooks/&lt;id&gt;.geojson.
	/// </summary>
	public sealed class SpcOutlookService : CachingHttpService, ISpcOutlookService
	{
		/// <summary>WebView virtual host the cached files are served under. The page
		/// loads each product from $"https://{CacheHostName}/{product.CacheFileName}".
		/// MainWindow owns the actual mapping; this constant is the shared contract.</summary>
		public const string CacheHostName = "spcoutlooks";

		private readonly IReadOnlyList<SpcOutlookProduct> _products;
		private readonly ILogger _logger;

		// Some NOAA/IEM endpoints reject requests without a User-Agent (the base sends "Anvil/1.0").
		public SpcOutlookService(ILogger<SpcOutlookService>? logger = null) : base("SpcOutlooks")
		{
			_logger = logger ?? (ILogger)NullLogger.Instance;
			ArchiveFetch = FetchArchiveTextAsync;
			// Project the editable endpoint table into the public product list, adding
			// the stable cache filename and local URL for each.
			_products = SpcOutlookCatalog.All
				.Select(e => new SpcOutlookProduct(
					e.Id, e.Day, e.Type, e.DisplayName,
					CacheFileName: e.Id + ".geojson",
					LocalUrl: $"https://{CacheHostName}/{e.Id}.geojson"))
				.ToList();
		}

		public IReadOnlyList<SpcOutlookProduct> Products => _products;

		public IReadOnlyList<int> AvailableDays =>
			_products.Select(p => p.Day).Distinct().OrderBy(d => d).ToList();

		public IReadOnlyList<SpcOutlookProduct> GetProductsForDay(int day) =>
			_products.Where(p => p.Day == day).ToList();

		public SpcOutlookProduct? Resolve(int day, SpcOutlookType type) =>
			_products.FirstOrDefault(p => p.Day == day && p.Type == type);

		// Important: PARSED ONCE PER FILE VERSION: the three cache readers below each parse a whole product file and are called
		// SYNCHRONOUSLY by the outlook VMs on the UI thread, on every legend/header refresh - so each answer is remembered
		// per file version (FileVersionMemo; perf audit issue 5, 2026-10-12). Every write here (download, fire colourize)
		// is a temp + move, which stamps a new time; a 304 leaves the file alone and the answer stands.
		// PERF PROBE (perf.ui "feedBy" outlookRead): still timed, so a remembered answer reads ~0. Grep RadarPerfCounters.
		private readonly FileVersionMemo _reads = new();

		private T Remembered<T>(string kind, SpcOutlookProduct product, Func<T> read) =>
			_reads.Get(kind, Path.Combine(CacheDirectory, product.CacheFileName), read);

		public SpcOutlookTimes? GetTimesForProduct(SpcOutlookProduct product) =>
			RadarPerfCounters.TimeFeed("outlookRead", () => Remembered("times", product, () => ReadTimes(product)));

		private SpcOutlookTimes? ReadTimes(SpcOutlookProduct product)
		{
			var cacheFile = Path.Combine(CacheDirectory, product.CacheFileName);
			if (!File.Exists(cacheFile))
			{
				return null;
			}

			try
			{
				using var doc = JsonDocument.Parse(File.ReadAllText(cacheFile));
				if (!doc.RootElement.TryGetProperty("features", out var features) ||
					features.ValueKind != JsonValueKind.Array ||
					features.GetArrayLength() == 0)
				{
					return null; // no risk areas -> no times to show
				}

				if (!features[0].TryGetProperty("properties", out var props))
				{
					return null;
				}

				// Convective products expose clean ISO fields; fire-weather (ArcGIS) only
				// carries lowercase yyyyMMddHHmm valid/expire (UTC) and no issue time. SPC's older archived
				// files (2024 and before, at least) have the uppercase stamps and no ISO fields.
				var issued = ReadIso(props, "ISSUE_ISO") ?? ReadStamp(props, "ISSUE");
				var valid = ReadIso(props, "VALID_ISO") ?? ReadStamp(props, "VALID") ?? ReadStamp(props, "valid");
				var expire = ReadIso(props, "EXPIRE_ISO") ?? ReadStamp(props, "EXPIRE") ?? ReadStamp(props, "expire");

				return (issued is null && valid is null && expire is null)
					? null
					: new SpcOutlookTimes(issued, valid, expire);
			}
			catch
			{
				return null; // malformed cache is non-fatal; just show no times
			}
		}

		// The FULL canonical scale for the product's family - every SPC-defined level, least-severe first -
		// regardless of what today's issuance actually contains. Comes from the embedded SpcRiskCatalog
		// (NOAA's published symbology), not from the cached file, so it is complete on a quiet day and needs
		// no network. Important: The catalog is also the ONLY colour source for the levels the feed never sends.
		public IReadOnlyList<SpcRiskLevel> GetLegendForProduct(SpcOutlookProduct product) =>
			SpcRiskCatalog.ScaleFor(product.Type).Levels;

		public IReadOnlySet<string> GetHatchGroupsInOutlook(SpcOutlookProduct product) =>
			RadarPerfCounters.TimeFeed("outlookRead", () => Remembered("hatch", product, () => ReadHatchGroupsOf(product)));

		private IReadOnlySet<string> ReadHatchGroupsOf(SpcOutlookProduct product)
		{
			var cacheFile = Path.Combine(CacheDirectory, product.CacheFileName);
			try
			{
				return File.Exists(cacheFile) ? ReadHatchGroups(File.ReadAllText(cacheFile)) : new HashSet<string>();
			}
			catch
			{
				return new HashSet<string>(); // unreadable cache -> nothing claimed "In Outlook"
			}
		}

		// Collects the CIG codes from every feature's LABEL. Important: Mirrors outlook.js sigRank: "CIG<n>" is
		// itself, any other label containing "SIG" (legacy SIGN) is CIG1 - change both or neither, or the
		// legend says "Not In Outlook" for hatching the map is drawing.
		internal static IReadOnlySet<string> ReadHatchGroups(string geojson)
		{
			var groups = new HashSet<string>(StringComparer.Ordinal);
			try
			{
				using var doc = JsonDocument.Parse(geojson);
				if (!doc.RootElement.TryGetProperty("features", out var features) ||
					features.ValueKind != JsonValueKind.Array)
				{
					return groups;
				}

				foreach (var feature in features.EnumerateArray())
				{
					if (!feature.TryGetProperty("properties", out var props) ||
						!props.TryGetProperty("LABEL", out var label) ||
						label.ValueKind != JsonValueKind.String)
					{
						continue;
					}

					var text = label.GetString() ?? string.Empty;
					if (text.StartsWith("CIG", StringComparison.Ordinal))
					{
						groups.Add(text);
					}
					else if (text.Contains("SIG", StringComparison.Ordinal))
					{
						groups.Add("CIG1");
					}
				}
			}
			catch (JsonException)
			{
				// malformed -> whatever was collected (normally nothing)
			}
			return groups;
		}

		public OutlookPeak? GetHighestLevelInOutlook(SpcOutlookProduct product) =>
			RadarPerfCounters.TimeFeed("outlookRead", () => Remembered("peak", product, () => ReadHighestOf(product)));

		private OutlookPeak? ReadHighestOf(SpcOutlookProduct product)
		{
			var cacheFile = Path.Combine(CacheDirectory, product.CacheFileName);
			try
			{
				return File.Exists(cacheFile) ? ReadHighest(File.ReadAllText(cacheFile), product.Type) : null;
			}
			catch
			{
				return null; // unreadable cache -> the header says "No areas"
			}
		}

		// The highest SOLID level among the features (by the catalog's Dn, within the solid kind - the same scoping
		// SpcRiskCatalog.Level(type, dn) explains). Skipped: hatching (CIG), and anything the catalog doesn't know -
		// which includes the DN 0 "no areas" feature. Null = no areas. The feature's own `fill` wins over the catalog's.
		internal static OutlookPeak? ReadHighest(string geojson, SpcOutlookType type)
		{
			OutlookPeak? best = null;
			try
			{
				using var doc = JsonDocument.Parse(geojson);
				if (!doc.RootElement.TryGetProperty("features", out var features) ||
					features.ValueKind != JsonValueKind.Array)
				{
					return null;
				}

				foreach (var feature in features.EnumerateArray())
				{
					if (!feature.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object ||
						!props.TryGetProperty("LABEL", out var label) || label.ValueKind != JsonValueKind.String)
					{
						continue;
					}
					var level = SpcRiskCatalog.Level(type, label.GetString());
					if (level is null || level.Kind != SpcLevelKind.Solid) { continue; }
					if (best is not null && level.Dn <= best.Level.Dn) { continue; }

					var fill = props.TryGetProperty("fill", out var f) && f.ValueKind == JsonValueKind.String &&
						!string.IsNullOrWhiteSpace(f.GetString()) ? f.GetString()! : level.Fill;
					best = new OutlookPeak(level, fill);
				}
			}
			catch (JsonException)
			{
				// malformed -> whatever was found (normally nothing)
			}
			return best;
		}

		private static DateTimeOffset? ReadIso(JsonElement props, string name) =>
			props.TryGetProperty(name, out var el) &&
			el.ValueKind == JsonValueKind.String &&
			DateTimeOffset.TryParse(el.GetString(), CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)
				? dt
				: null;

		private static DateTimeOffset? ReadStamp(JsonElement props, string name) =>
			props.TryGetProperty(name, out var el) &&
			el.ValueKind == JsonValueKind.String &&
			DateTimeOffset.TryParseExact(el.GetString(), "yyyyMMddHHmm",
				CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt)
				? dt
				: null;

		// -- Historical outlooks for PastCast (IEM archive; see SpcOutlookColors + PastOutlookViewModel) --
		// Historical issuances come from the Iowa Environmental Mesonet API (parses SPC's PTS product; polygons back to
		// ~2002), with SPC's own archive as the BACKUP (see FetchFromSpcArchiveAsync). One convective (C)
		// call returns every category for the issuance; a fire (F) call returns fire. IEM ships no colors,
		// so SpcOutlookColors transforms each into the renderer's fill/stroke/LABEL schema and we cache one
		// file per product. Historical data is immutable -> fetch-once, cache-forever (no refresh loop).
		private const string IemOutlookBase = "https://mesonet.agron.iastate.edu/api/1/nws/spc_outlook.geojson";

		// The product types we attempt to extract from a convective issuance (empties are skipped, so
		// attempting all four on a Day-3 issuance that only has Categorical is harmless).
		private static readonly SpcOutlookType[] ConvectiveTypes =
		{
			SpcOutlookType.Categorical, SpcOutlookType.Tornado, SpcOutlookType.Wind, SpcOutlookType.Hail,
			SpcOutlookType.ProbabilisticCombined, // Day 2-3 "ANY SEVERE" (empty on Day 1, skipped)
		};

		/// <summary>Stable cache filename for one historical outlook product (also the basis of its
		/// local URL). Deterministic so the VM can point <see cref="SpcOutlookProduct.LocalUrl"/> at a
		/// file this method wrote.</summary>
		public static string PastCacheName(DateOnly date, int day, int cycle, SpcOutlookType type) =>
			$"past-{date:yyyyMMdd}-d{day}-c{cycle:D2}-{TypeSlug(type)}.geojson";

		/// <summary>The <c>spcoutlooks</c>-host URL a cached historical product is served from.</summary>
		public string PastLocalUrl(DateOnly date, int day, int cycle, SpcOutlookType type) =>
			$"https://{CacheHostName}/{PastCacheName(date, day, cycle, type)}";

		// How long IEM gets to answer before SPC's archive is asked too. IEM is not dropped at this point: when SPC has
		// nothing for the issuance (it goes back to about 2020), IEM's answer is still waited for.
		internal TimeSpan IemPatience { get; set; } = TimeSpan.FromSeconds(2);

		// Important: a RECENT issuance (ForeCast's arrows) asks SPC at once, with no wait for IEM: the map is empty meanwhile,
		// and a 5 s wait read as "nothing there", so the user had stepped away before it drew (docs/bugs.md S49).
		internal static bool AsksSpcAtOnce(DateOnly date, int day, int cycle, DateTimeOffset now) =>
			SpcIssuanceCycles.IssuedAtUtc(day, cycle, date) > now.AddDays(-7);

		// Every archive request goes through here, so a test can stand in for the network. Null = no such file.
		internal Func<string, CancellationToken, Task<string?>> ArchiveFetch { get; set; }

		private async Task<string?> FetchArchiveTextAsync(string url, CancellationToken ct)
		{
			using var response = await Http.GetAsync(url, ct).ConfigureAwait(false);
			// Important: a server error is a FAILURE, not "no such issuance", or an IEM outage reads as "not archived".
			// "Too many requests" is one too: the answer is saved for good, so it must never record a refusal as "none".
			if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests) { response.EnsureSuccessStatusCode(); }
			return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false) : null;
		}

		// What a downloaded issuance held and where it came from, saved beside its product files. Its presence is what
		// makes the files reusable: the files alone can't say whether a missing product was absent or never fetched.
		internal sealed record SavedIssuance(string Source, DateTimeOffset DownloadedAt, IReadOnlyList<SpcOutlookType> Types, SpcOutlookTimes? Times);

		private const string FromSpc = "SPC", FromIem = "IEM";

		// SPC can correct an issuance soon after sending it, so a copy counts as final only when it was downloaded this
		// long after the nominal time. An earlier copy is downloaded again, and used only if that fails.
		private static readonly TimeSpan CorrectionWindow = TimeSpan.FromHours(2);

		private string SavedIssuanceFile(DateOnly date, int day, int cycle) =>
			Path.Combine(CacheDirectory, $"past-{date:yyyyMMdd}-d{day}-c{cycle:D2}-saved.json");

		// The saved copy, or null when there is none, a product file is gone (the storage limits removed it), or fire is
		// wanted and the copy came from SPC, which has no fire.
		private async Task<SavedIssuance?> ReadSavedAsync(DateOnly date, int day, int cycle, bool fireWanted, CancellationToken ct)
		{
			try
			{
				var file = SavedIssuanceFile(date, day, cycle);
				if (!File.Exists(file)) { return null; }
				var saved = JsonSerializer.Deserialize<SavedIssuance>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
				return saved is { Types.Count: > 0 } && (!fireWanted || saved.Source == FromIem) &&
					saved.Types.All(t => File.Exists(Path.Combine(CacheDirectory, PastCacheName(date, day, cycle, t))))
					? saved : null;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
			{
				return null; // unreadable: download it again
			}
		}

		public async Task<PastOutlookResult> EnsurePastOutlookAsync(DateOnly date, int day, int cycle,
			bool fireWanted = false, CancellationToken cancellationToken = default)
		{
			var watch = System.Diagnostics.Stopwatch.StartNew();
			var name = $"Day {day} {SpcIssuanceCycles.Label(cycle)} for {date:yyyy-MM-dd}";
			var saved = await ReadSavedAsync(date, day, cycle, fireWanted, cancellationToken).ConfigureAwait(false);
			PastOutlookResult FromSaved() => new(true, cycle, saved!.Types, saved.Times, null);

			if (saved is not null && saved.DownloadedAt >= SpcIssuanceCycles.IssuedAtUtc(day, cycle, date) + CorrectionWindow)
			{
				_logger.LogInformation("Past outlook {Name}: saved copy (from {Source}), {Ms} ms", name, saved.Source, watch.ElapsedMilliseconds);
				return FromSaved();
			}

			var (result, source, iemProblem) = await DownloadPastOutlookAsync(date, day, cycle, fireWanted, cancellationToken).ConfigureAwait(false);
			var note = iemProblem is null ? "" : $" (IEM: {iemProblem})";
			if (result.Error is not null)
			{
				_logger.LogWarning("Past outlook {Name}: failed after {Ms} ms{Copy}{Note}", name, watch.ElapsedMilliseconds,
					saved is null ? "" : ", using the saved copy", note);
				return saved is null ? result : FromSaved();
			}
			_logger.LogInformation("Past outlook {Name}: {Outcome} from {Source}, {Ms} ms{Note}", name,
				result.Found ? string.Join("/", result.AvailableTypes) : "no areas or not archived", source, watch.ElapsedMilliseconds, note);
			if (result.Found)
			{
				// Written last, so it never vouches for product files that aren't there. Best effort: the result stands.
				try
				{
					await AtomicWriteAsync(SavedIssuanceFile(date, day, cycle), JsonSerializer.Serialize(
						new SavedIssuance(source, DateTimeOffset.UtcNow, result.AvailableTypes, result.Times)), cancellationToken).ConfigureAwait(false);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					_logger.LogWarning(ex, "Past outlook {Name}: could not be saved for reuse", name);
				}
			}
			return result;
		}

		// IemProblem: why IEM's answer was not the one used, for the log; null when it was, or was not waited for.
		private async Task<(PastOutlookResult Result, string Source, string? IemProblem)> DownloadPastOutlookAsync(
			DateOnly date, int day, int cycle, bool fireWanted, CancellationToken cancellationToken)
		{
			var available = new List<SpcOutlookType>();
			SpcOutlookTimes? times = null;
			using var iemCancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

			try
			{
				// Convective: one call yields every category; split + color each into its own cache file.
				var iem = FetchIemAsync(day, date, cycle, "C", iemCancel.Token);
				// SPC archives no fire weather as GeoJSON, so a fire pick has only IEM to wait for.
				if (!fireWanted)
				{
					var patience = AsksSpcAtOnce(date, day, cycle, DateTimeOffset.UtcNow) ? TimeSpan.Zero : IemPatience;
					await Task.WhenAny(iem, Task.Delay(patience, iemCancel.Token)).ConfigureAwait(false);
					cancellationToken.ThrowIfCancellationRequested();
					if (!iem.IsCompletedSuccessfully &&
						await FetchFromSpcArchiveAsync(date, day, cycle, cancellationToken).ConfigureAwait(false) is { } fromSpc)
					{
						var problem = iem.IsFaulted ? iem.Exception!.GetBaseException().Message
							: iem.IsCanceled ? "timed out"
							: patience > TimeSpan.Zero ? $"no answer in {patience.TotalSeconds:0.#} s"
							: null;
						_ = iem.ContinueWith(t => _ = t.Exception, TaskScheduler.Default); // abandoned: its failure is expected
						iemCancel.Cancel();
						return (fromSpc, FromSpc, problem);
					}
				}
				var convective = await iem.ConfigureAwait(false);
				// PERF PROBE (perf.ui "feedBy" pastOutlook): the parse + per-category builds are timed when they run on the UI
				// thread (the cache writes between them are not). Grep RadarPerfCounters.
				RadarPerfCounters.NoteFeedRefresh("pastOutlook");
				if (convective is not null)
				{
					var feedT = RadarPerfCounters.BeginFeed();
					using var doc = JsonDocument.Parse(convective);
					var built = new List<(SpcOutlookType Type, string Gj, SpcOutlookTimes? T)>();
					foreach (var type in ConvectiveTypes)
					{
						if (SpcOutlookColors.TryBuildProduct(doc.RootElement, type, out var gj, out var t))
						{
							built.Add((type, gj, t));
						}
					}
					RadarPerfCounters.EndFeed(feedT, "pastOutlook");
					foreach (var (type, gj, t) in built)
					{
						await WriteCacheAsync(PastCacheName(date, day, cycle, type), gj, cancellationToken).ConfigureAwait(false);
						available.Add(type);
						times ??= t;
					}
				}

				// Fire is a separate outlook_type.
				var fire = await FetchIemAsync(day, date, cycle, "F", cancellationToken).ConfigureAwait(false);
				if (fire is not null)
				{
					var feedT = RadarPerfCounters.BeginFeed();
					using var doc = JsonDocument.Parse(fire);
					var ok = SpcOutlookColors.TryBuildProduct(doc.RootElement, SpcOutlookType.FireWeather, out var gj, out var t);
					RadarPerfCounters.EndFeed(feedT, "pastOutlook");
					if (ok)
					{
						await WriteCacheAsync(PastCacheName(date, day, cycle, SpcOutlookType.FireWeather), gj, cancellationToken).ConfigureAwait(false);
						available.Add(SpcOutlookType.FireWeather);
						times ??= t;
					}
				}
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (OperationCanceledException)
			{
				// Important: HttpClient reports its own TIMEOUT as a cancellation too; nobody cancelled this one.
				return (new PastOutlookResult(false, cycle, Array.Empty<SpcOutlookType>(), null, "IEM's archive isn't answering."), FromIem, "timed out");
			}
			catch (Exception ex)
			{
				return (new PastOutlookResult(false, cycle, Array.Empty<SpcOutlookType>(), null, ex.Message), FromIem, ex.Message);
			}

			return (new PastOutlookResult(available.Count > 0, cycle, available, times, null), FromIem, null);
		}

		// Fetches one IEM outlook GeoJSON, or null when IEM has none (so the caller can try another cycle).
		// Empty-but-valid collections parse fine and simply yield no products above.
		private Task<string?> FetchIemAsync(int day, DateOnly date, int cycle, string outlookType, CancellationToken ct) =>
			ArchiveFetch($"{IemOutlookBase}?day={day}&valid={date:yyyy-MM-dd}&cycle={cycle}&outlook_type={outlookType}", ct);

		// The BACKUP: SPC's own archived files, beside the discussion pages PastNarrativeUrls names. They are the live
		// feed's format, colours included, so they are cached as they come. Null when SPC has no such issuance or can't
		// be reached either: the caller then goes by IEM's answer.
		private async Task<PastOutlookResult?> FetchFromSpcArchiveAsync(DateOnly date, int day, int cycle, CancellationToken ct)
		{
			try
			{
				foreach (var page in PastNarrativeUrls(date, day, cycle))
				{
					string UrlOf(SpcOutlookType type) => page[..^".html".Length] + $"_{TypeSlug(type)}.lyr.geojson";

					// Every issuance has a categorical file, so it settles which stamp this one was archived under.
					var categorical = await ArchiveFetch(UrlOf(SpcOutlookType.Categorical), ct).ConfigureAwait(false);
					if (categorical is null) { continue; }

					var others = day == 3
						? new[] { SpcOutlookType.ProbabilisticCombined }
						: new[] { SpcOutlookType.Tornado, SpcOutlookType.Wind, SpcOutlookType.Hail };
					var texts = await Task.WhenAll(others.Select(t => ArchiveFetch(UrlOf(t), ct))).ConfigureAwait(false);

					var available = new List<SpcOutlookType>();
					SpcOutlookTimes? times = null;
					foreach (var (type, text) in others.Zip(texts).Prepend((SpcOutlookType.Categorical, categorical)))
					{
						// A "Less Than 2% All Areas" file has no shapes: not carried, the same as IEM leaving it out.
						if (text is null || !HasRiskAreas(text)) { continue; }
						var file = PastCacheName(date, day, cycle, type);
						await WriteCacheAsync(file, text, ct).ConfigureAwait(false);
						available.Add(type);
						times ??= ReadTimes(new SpcOutlookProduct(file, day, type, file, file, file));
					}
					return new PastOutlookResult(available.Count > 0, cycle, available, times, null);
				}
			}
			catch (OperationCanceledException) when (ct.IsCancellationRequested)
			{
				throw;
			}
			catch
			{
				// SPC is unreachable as well - IEM's own answer or error is the one to report.
			}
			return null;
		}

		// Whether an SPC file holds a real area: its "no areas" placeholder is one feature with DN 0.
		private static bool HasRiskAreas(string geojson)
		{
			using var doc = JsonDocument.Parse(geojson);
			return doc.RootElement.TryGetProperty("features", out var features) &&
				features.EnumerateArray().Any(f => f.TryGetProperty("properties", out var p) &&
					p.TryGetProperty("DN", out var dn) && dn.TryGetInt32(out var n) && n > 0);
		}

		// Atomic write into the shared cache dir (temp + move), so a failed write never corrupts a cache file.
		private Task WriteCacheAsync(string fileName, string content, CancellationToken ct) =>
			AtomicWriteAsync(Path.Combine(CacheDirectory, fileName), content, ct);

		private static string TypeSlug(SpcOutlookType type) => type switch
		{
			SpcOutlookType.Categorical => "cat",
			SpcOutlookType.Tornado => "torn",
			SpcOutlookType.Wind => "wind",
			SpcOutlookType.Hail => "hail",
			SpcOutlookType.ProbabilisticCombined => "prob",
			_ => "fire",
		};

		public async Task<IReadOnlyList<SpcOutlookFetchResult>> RefreshAllAsync(CancellationToken cancellationToken = default)
		{
			// Sequential keeps it gentle on NOAA and easy to reason about. A future
			// scheduled refresh (timer/background task) would call this same method -
			// hook the scheduler in at the call site, not here.
			var results = new List<SpcOutlookFetchResult>(SpcOutlookCatalog.All.Count);
			// PERF PROBE (perf.ui "feedBy" outlook): validators + the fire-colour rewrite are timed when on the UI thread
			// (the bodies stream straight to disk, unparsed). Grep RadarPerfCounters.
			RadarPerfCounters.NoteFeedRefresh("outlook");
			foreach (var endpoint in SpcOutlookCatalog.All)
			{
				cancellationToken.ThrowIfCancellationRequested();
				results.Add(await RefreshOneAsync(endpoint, cancellationToken).ConfigureAwait(false));
			}
			return results;
		}

		public async Task<IReadOnlyList<SpcOutlookFetchResult>> RefreshEndpointsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default)
		{
			var results = new List<SpcOutlookFetchResult>(ids.Count);
			RadarPerfCounters.NoteFeedRefresh("outlook");
			foreach (var endpoint in SpcOutlookCatalog.All)
			{
				if (!ids.Contains(endpoint.Id)) { continue; }
				cancellationToken.ThrowIfCancellationRequested();
				results.Add(await RefreshOneAsync(endpoint, cancellationToken, bypassCdn: true).ConfigureAwait(false));
			}
			return results;
		}

		// "?anvil=<ticks>" (or "&..." after an existing query): a URL the CDN has never cached, so it goes to SPC itself.
		internal static string BypassCdn(string url) =>
			url + (url.Contains('?') ? "&" : "?") + "anvil=" + DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

		private async Task<SpcOutlookFetchResult> RefreshOneAsync(SpcOutlookEndpoint endpoint, CancellationToken ct, bool bypassCdn = false)
		{
			var cacheFile = Path.Combine(CacheDirectory, endpoint.Id + ".geojson");
			var cacheExists = File.Exists(cacheFile);

			try
			{
				// Try primary, then fallback (if any). 304 short-circuits to NotModified. Important: The validators are keyed by the
				// CACHE FILE, not the URL, so a cache-busted ask is still a conditional GET.
				var outcome = await TryFetchAsync(bypassCdn ? BypassCdn(endpoint.PrimaryUrl) : endpoint.PrimaryUrl, cacheFile, ct).ConfigureAwait(false);
				if (outcome is null && endpoint.FallbackUrl is not null)
				{
					outcome = await TryFetchAsync(endpoint.FallbackUrl, cacheFile, ct).ConfigureAwait(false);
				}

				// Important: Runs on 304 TOO, not just Updated. Whether a cache needs colouring is a property of
				// the FILE, never of the fetch that happened to touch it. Gating on Updated left every
				// cache written before this existed grey forever: conditional GETs keep returning 304
				// until SPC republishes, so the repair never fired. Skipping styled features (see
				// TryColorizeByDn) makes running it every cycle free and idempotent.
				if (outcome is not null)
				{
					var feedT = RadarPerfCounters.BeginFeed();
					ColorizeIfUnstyled(endpoint, cacheFile);
					RadarPerfCounters.EndFeed(feedT, "outlook");
				}

				return outcome switch
				{
					FetchOutcome.Updated => new SpcOutlookFetchResult(endpoint.Id, SpcOutlookFetchStatus.Updated),
					FetchOutcome.NotModified => new SpcOutlookFetchResult(endpoint.Id, SpcOutlookFetchStatus.NotModified),
					_ => Failed(endpoint.Id, cacheExists, "All sources failed."),
				};
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				// Never let one product abort the batch; keep last-known-good on disk.
				return Failed(endpoint.Id, cacheExists, ex.Message);
			}
		}

		/// <summary>
		/// Bakes official colours into a freshly-fetched product whose SOURCE publishes none.
		/// <para>
		/// Only the fire-weather products need this: they come from NOAA's ArcGIS MapServer, whose
		/// GeoJSON query returns attributes (a numeric <c>dn</c>) and never symbology - so every risk
		/// level arrived unstyled and <c>outlook.js</c> drew all of them as one flat grey. The convective
		/// products ship SPC's own <c>fill</c>/<c>stroke</c> per feature and are left ALONE, which is the
		/// precedence rule stated on <see cref="SpcRiskCatalog"/>: the feed wins where it speaks.
		/// </para>
		/// <para>
		/// Important: Best-effort by design. A failure here must not fail the refresh - the uncoloured cache
		/// still renders (greyly, as before), which beats reporting a fetch that actually succeeded as
		/// failed. The rewrite goes through the same atomic temp+move as the download, so a crash
		/// mid-write can't leave a half-written cache.
		/// </para>
		/// </summary>
		private static void ColorizeIfUnstyled(SpcOutlookEndpoint endpoint, string cacheFile)
		{
			if (endpoint.Type is not (SpcOutlookType.FireWeather or SpcOutlookType.ExtendedFireWeather))
			{
				return;
			}

			try
			{
				var raw = File.ReadAllText(cacheFile);
				if (SpcOutlookColors.TryColorizeByDn(raw, endpoint.Type, out var colorized))
				{
					var temp = cacheFile + "." + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N") + ".tmp";
					File.WriteAllText(temp, colorized);
					File.Move(temp, cacheFile, overwrite: true);
				}
			}
			catch
			{
				// Leave the cache as fetched; the map still draws, just without official colours.
			}
		}

		private static SpcOutlookFetchResult Failed(string id, bool cacheExists, string message) =>
			new(id, cacheExists ? SpcOutlookFetchStatus.FailedCacheKept : SpcOutlookFetchStatus.FailedNoCache, message);

		private enum FetchOutcome { Updated, NotModified }

		// Returns the outcome on success/304, or null if THIS url failed (so the caller
		// can try a fallback). Writes the cache file atomically and persists validators.
		private async Task<FetchOutcome?> TryFetchAsync(string url, string cacheFile, CancellationToken ct)
		{
			using var request = new HttpRequestMessage(HttpMethod.Get, url);

			// Conditional GET from persisted ETag / Last-Modified, but only if we still
			// have the cache file they describe.
			var feedT = RadarPerfCounters.BeginFeed();
			var haveCache = File.Exists(cacheFile);
			var validators = haveCache ? ReadValidators(cacheFile) : default;
			RadarPerfCounters.EndFeed(feedT, "outlook");
			if (validators.ETag is not null)
			{
				request.Headers.IfNoneMatch.ParseAdd(validators.ETag);
			}
			if (validators.LastModified is not null &&
				DateTimeOffset.TryParse(validators.LastModified, out var lm))
			{
				request.Headers.IfModifiedSince = lm;
			}

			using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

			if (response.StatusCode == HttpStatusCode.NotModified)
			{
				return FetchOutcome.NotModified;
			}
			if (!response.IsSuccessStatusCode)
			{
				return null; // let the caller try a fallback
			}

			// Atomic write (temp + move), so a partial or failed download never blanks the last-known-good cache.
			await AtomicWriteAsync(cacheFile, async dst =>
			{
				await using var src = new StallDeadlineStream(await response.Content.ReadAsStreamAsync(ct));
				await src.CopyToAsync(dst, ct);
			}, ct).ConfigureAwait(false);

			feedT = RadarPerfCounters.BeginFeed();
			WriteValidators(cacheFile, new Validators(
				ETag: response.Headers.ETag?.Tag,
				LastModified: response.Content.Headers.LastModified?.ToString("O")));
			RadarPerfCounters.EndFeed(feedT, "outlook");

			return FetchOutcome.Updated;
		}

		// Validators are stored next to each cache file as "<id>.geojson.meta".
		private readonly record struct Validators(string? ETag, string? LastModified);

		private static Validators ReadValidators(string cacheFile)
		{
			var meta = cacheFile + ".meta";
			if (!File.Exists(meta))
			{
				return default;
			}
			try
			{
				return JsonSerializer.Deserialize<Validators>(File.ReadAllText(meta));
			}
			catch
			{
				return default;
			}
		}

		private static void WriteValidators(string cacheFile, Validators validators)
		{
			try
			{
				File.WriteAllText(cacheFile + ".meta", JsonSerializer.Serialize(validators));
			}
			catch
			{
				// Validators are an optimization; failing to persist them is non-fatal.
			}
		}

		public async Task<string?> GetNarrativeAsync(SpcOutlookProduct product, CancellationToken cancellationToken = default)
		{
			var url = NarrativeUrlFor(product);
			if (url is null)
			{
				return null; // no supported narrative page (e.g. fire weather, for now)
			}

			var cacheFile = NarrativeCacheFileFor(product);
			try
			{
				var html = await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
				var text = ExtractPreText(html);
				if (text is not null)
				{
					try
					{
						await File.WriteAllTextAsync(cacheFile, text, cancellationToken).ConfigureAwait(false);
						await WriteRiskAreasAsync(RiskFile(cacheFile), html, cancellationToken).ConfigureAwait(false);
					}
					catch { /* cache write is best effort */ }
					return text;
				}
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch
			{
				// Fall through to the last-known-good cached copy below.
			}

			try
			{
				if (File.Exists(cacheFile))
				{
					return await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);
				}
			}
			catch { /* non-fatal */ }
			return null;
		}

		public string? NarrativePageUrl(SpcOutlookProduct product) => NarrativeUrlFor(product);

		// -- SPC's categorical risk-area table, read from the same page as the text (SpcRiskTableParser) --
		// Saved as JSON beside the text's cache file ("....risk.json") - ALWAYS written on a fetch, empty when the page
		// had no table, so a past discussion knows it has been looked at and is never refetched for it again.

		public IReadOnlyList<OutlookRiskArea> NarrativeRiskAreas(SpcOutlookProduct product) =>
			ReadRiskAreas(RiskFile(NarrativeCacheFileFor(product)));

		public IReadOnlyList<OutlookRiskArea> PastNarrativeRiskAreas(DateOnly validDay, int day, int cycle) =>
			ReadRiskAreas(RiskFile(PastNarrativeCacheFile(validDay, day, cycle)));

		private static string RiskFile(string textCacheFile) => Path.ChangeExtension(textCacheFile, ".risk.json");

		// The categorical areas the map draws - the live refresh caches "day{N}-categorical.geojson", a past issuance
		// PastCacheName(..., Categorical).
		public string? CategoricalFile(int day) => Existing(Path.Combine(CacheDirectory, $"day{day}-categorical.geojson"));

		public string? PastCategoricalFile(DateOnly date, int day, int cycle) =>
			Existing(Path.Combine(CacheDirectory, PastCacheName(date, day, cycle, SpcOutlookType.Categorical)));

		private static string? Existing(string path) => File.Exists(path) ? path : null;

		private string PastNarrativeCacheFile(DateOnly validDay, int day, int cycle) =>
			Path.Combine(CacheDirectory, $"narrative-past-{validDay:yyyyMMdd}-d{day}-c{cycle:D2}.txt");

		private static async Task WriteRiskAreasAsync(string file, string html, CancellationToken cancellationToken) =>
			await File.WriteAllTextAsync(file, JsonSerializer.Serialize(SpcRiskTableParser.Parse(html)), cancellationToken).ConfigureAwait(false);

		private static IReadOnlyList<OutlookRiskArea> ReadRiskAreas(string file)
		{
			try
			{
				return File.Exists(file)
					? JsonSerializer.Deserialize<List<OutlookRiskArea>>(File.ReadAllText(file)) ?? new List<OutlookRiskArea>()
					: Array.Empty<OutlookRiskArea>();
			}
			catch
			{
				return Array.Empty<OutlookRiskArea>(); // unreadable -> no numbers, never a crash
			}
		}

		public string? PastNarrativePageUrl(DateOnly validDay, int day, int cycle)
		{
			try
			{
				var sidecar = PastNarrativeUrlFile(validDay, day, cycle);
				if (File.Exists(sidecar) && File.ReadAllText(sidecar).Trim() is { Length: > 0 } recorded) return recorded;
			}
			catch { /* fall back to the likeliest stamp */ }
			return PastNarrativeUrls(validDay, day, cycle).FirstOrDefault();
		}

		// Beside each cached past discussion: the archive page it came from (a cycle can try several stamps).
		private string PastNarrativeUrlFile(DateOnly validDay, int day, int cycle) =>
			Path.Combine(CacheDirectory, $"narrative-past-{validDay:yyyyMMdd}-d{day}-c{cycle:D2}.url");

		public async Task<string?> GetPastNarrativeAsync(DateOnly validDay, int day, int cycle, CancellationToken cancellationToken = default)
		{
			var cacheFile = PastNarrativeCacheFile(validDay, day, cycle);
			try
			{
				// Important: A hit needs the RISK TABLE file too: a copy cached before the table was read (2026-10-02) is
				// fetched once more so its cards get numbers; the write below always leaves the file behind.
				if (File.Exists(cacheFile) && File.Exists(RiskFile(cacheFile)))
				{
					return await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);
				}
			}
			catch (OperationCanceledException) { throw; }
			catch { /* a bad cache file is refetched below */ }

			foreach (var url in PastNarrativeUrls(validDay, day, cycle))
			{
				try
				{
					var html = await Http.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
					var text = ExtractPreText(html);
					if (text is null)
					{
						continue;
					}
					try
					{
						await File.WriteAllTextAsync(cacheFile, text, cancellationToken).ConfigureAwait(false);
						await File.WriteAllTextAsync(PastNarrativeUrlFile(validDay, day, cycle), url, cancellationToken).ConfigureAwait(false);
						await WriteRiskAreasAsync(RiskFile(cacheFile), html, cancellationToken).ConfigureAwait(false);
					}
					catch { /* cache write is best effort */ }
					return text;
				}
				catch (OperationCanceledException) { throw; }
				catch
				{
					// 404 (not this stamp) or a network failure - try the next candidate.
				}
			}
			// The refetch for a missing risk table failed (offline?): the text cached earlier is still good.
			try
			{
				if (File.Exists(cacheFile)) return await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false);
			}
			catch (OperationCanceledException) { throw; }
			catch { /* nothing usable */ }
			return null;
		}

		/// <summary>
		/// SPC's archive page(s) for one historical issuance, most likely first. The file is named by the
		/// ISSUANCE's UTC date and an HHmm stamp, and the first page that exists wins. The date comes from the
		/// cycle TABLE (<see cref="SpcIssuanceCycles.IssuedAtUtc"/>), so Day 1's 01Z lands on the day after its
		/// valid day.
		/// <para>Important: THE STAMP IS NOT ALWAYS THE CYCLE'S NAME - probed against the archive, 2005-2026 (2026-10-02):
		/// Day 1's 06Z page is stamped <c>1200</c> (its valid start) in every year, never 0600, so a 0600-only
		/// lookup never loaded. Day 2's morning page is <c>0600</c> and Day 3's <c>0730</c> in every year from
		/// 2012 on; their old first guesses (0700, 0830) never matched and stay only as fallbacks.</para>
		/// </summary>
		internal static IEnumerable<string> PastNarrativeUrls(DateOnly validDay, int day, int cycle)
		{
			var issued = DateOnly.FromDateTime(SpcIssuanceCycles.IssuedAtUtc(day, cycle, validDay).UtcDateTime);
			string[] stamps = (day, cycle) switch
			{
				(1, 6) => new[] { "1200", "0600" },
				(1, 13) => new[] { "1300" },
				(1, 16) => new[] { "1630" },
				(1, 20) => new[] { "2000" },
				(1, 1) => new[] { "0100" },
				(2, 7) => new[] { "0600", "0700" },
				(2, 17) => new[] { "1730", "1700" },
				(3, 8) => new[] { "0730", "0830" },
				(3, 20) => new[] { "1930", "2000" },
				_ => Array.Empty<string>(),
			};
			foreach (var hhmm in stamps)
			{
				yield return $"https://www.spc.noaa.gov/products/outlook/archive/{issued:yyyy}/day{day}otlk_{issued:yyyyMMdd}_{hhmm}.html";
			}
		}

		// Maps a product to its SPC forecast-discussion HTML page. One page per day group covers
		// all of that day's hazard sub-products (the Day-1 convective text discusses tornado,
		// wind, and hail together). Fire-weather pages use a different layout - deferred for now.
		private static string? NarrativeUrlFor(SpcOutlookProduct product)
		{
			if (product.Type is SpcOutlookType.FireWeather or SpcOutlookType.ExtendedFireWeather)
			{
				return null;
			}
			return product.Day switch
			{
				1 => "https://www.spc.noaa.gov/products/outlook/day1otlk.html",
				2 => "https://www.spc.noaa.gov/products/outlook/day2otlk.html",
				3 => "https://www.spc.noaa.gov/products/outlook/day3otlk.html",
				>= 4 and <= 8 => "https://www.spc.noaa.gov/products/outlook/day48otlk.html",
				_ => null
			};
		}

		// One cached narrative per day group (shared by that day's hazard sub-products).
		private string NarrativeCacheFileFor(SpcOutlookProduct product)
		{
			var key = product.Day >= 4 ? "day4-8" : $"day{product.Day}";
			return Path.Combine(CacheDirectory, $"narrative-{key}.txt");
		}

		// Pulls the text out of the page's &lt;pre&gt; block (where SPC puts the product), strips
		// any inline tags (e.g. related-product &lt;a&gt; links), and decodes HTML entities.
		private static string? ExtractPreText(string html)
		{
			var open = html.IndexOf("<pre", StringComparison.OrdinalIgnoreCase);
			if (open < 0)
			{
				return null;
			}
			var contentStart = html.IndexOf('>', open);
			if (contentStart < 0)
			{
				return null;
			}
			contentStart++;
			var close = html.IndexOf("</pre>", contentStart, StringComparison.OrdinalIgnoreCase);
			if (close < 0)
			{
				return null;
			}

			var inner = html.Substring(contentStart, close - contentStart);
			inner = System.Text.RegularExpressions.Regex.Replace(inner, "<[^>]+>", string.Empty);
			inner = System.Net.WebUtility.HtmlDecode(inner);
			inner = inner.Trim('\r', '\n', ' ', '\t');
			return inner.Length > 0 ? inner : null;
		}
	}
}
