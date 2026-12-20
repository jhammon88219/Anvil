using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;
using Anvil.Models;
using static Anvil.Services.Level2Format;

namespace Anvil.Services
{
	/// <summary>
	/// Default <see cref="ILevel2RadarService"/>. Lists, downloads, and caches NEXRAD Level
	/// II volumes from the public AWS archive bucket <c>unidata-nexrad-level2</c>, extracting
	/// only the lowest-elevation reflectivity records (native bzip2, off the UI thread) so the
	/// WebView gets a small single-tilt buffer. Caches one file per volume timestamp so a loop
	/// only fetches volumes it doesn't already have. No WebView2 here - MainWindow maps the
	/// cache folder to the "radarlevel2" virtual host.
	/// </summary>
	public sealed class Level2RadarService : ILevel2RadarService
	{
		public const string CacheHostName = "radarlevel2";

		/// <summary>The first UTC day the archive holds a loadable volume, for ANY site - KTLX 1991-06-05
		/// 16:21:26Z, found by <c>tools/check_archive_start.py</c> (re-run it if this is questioned). The ONE
		/// floor for the PastCast calendar and saved-event legs. It's the whole NETWORK's first day: most sites
		/// start 1994-1998, and a date before a site's first day simply lists nothing.
		/// Important: The bucket also has a <c>1970/01/01</c> folder: TDWR volumes with an unset clock, not a real day.</summary>
		public static readonly DateOnly ArchiveFirstDay = new(1991, 6, 5);

		internal const string BucketBase = "https://unidata-nexrad-level2.s3.amazonaws.com/";
		// Near-real-time chunk bucket: per-volume folders of S/I/E chunks streamed via LDM as
		// each completes (see GetLiveFrameAsync). Keys: <SITE>/<VOLUME#>/<yyyyMMdd>-<HHmmss>-<seq>-<S|I|E>.
		private const string ChunksBase = "https://unidata-nexrad-level2-chunks.s3.amazonaws.com/";
		internal static readonly XNamespace S3 = "http://s3.amazonaws.com/doc/2006-03-01/";

		// -- Cache retention knobs (startup sweep) - THE spot to tune disk usage --------------------
		// The per-site PruneCache (below) only trims the ONE site you're actively loading, so cached
		// volumes for every OTHER site you've ever clicked accumulate forever. SweepCacheOnStartup runs
		// ONCE at launch across the WHOLE folder to bound it, independent of what's loaded. Startup runs
		// before any loop loads so the sweep can never delete a volume an active loop still needs.
		// NOTE: ALL FOUR limits are user settings now (Settings -> Storage, user OK'd the engine edit 2026-11-15), read LIVE
		// through the properties below: volumes RadarCacheMaxGb + RadarCacheKeepDays, diagnostics RadarDiagnosticsMaxGb +
		// RadarDiagnosticsKeepDays. The Default* consts are only the fallbacks for an unset/nonsensical value. A change
		// re-runs the matching sweep at once (OnSettingChanged), not only at the next launch.
		private const int DefaultCacheMaxGb = 5;            // size-cap fallback (see RadarCacheMaxGb)
		private const int DefaultCacheKeepDays = 5;         // delete volumes older than this
		private const int DefaultDiagnosticsKeepDays = 180; // diagnostics files kept this long ...
		private const int DefaultDiagnosticsMaxGb = 2;      // ... unless the folder passes this

		private TimeSpan CacheMaxAge => TimeSpan.FromDays(Positive(_settings.Settings.RadarCacheKeepDays, DefaultCacheKeepDays));
		private TimeSpan DiagnosticsMaxAge => TimeSpan.FromDays(Positive(_settings.Settings.RadarDiagnosticsKeepDays, DefaultDiagnosticsKeepDays));
		private long DiagnosticsMaxBytes => Positive(_settings.Settings.RadarDiagnosticsMaxGb, DefaultDiagnosticsMaxGb) * 1024L * 1024 * 1024;
		private static int Positive(int value, int fallback) => value > 0 ? value : fallback;

		// FOLDERS (2026-11-15, the user's call): RadarLevel2\Volumes = the volume cache (= CacheDirectory, which MainWindow
		// maps to the radarlevel2 host, so page URLs are unchanged) beside RadarLevel2\Diagnostics. Volumes used to sit
		// loose in RadarLevel2 itself; MoveLooseVolumes carries them in once at launch.
		/// <summary><c>%LocalAppData%\Anvil\RadarLevel2</c>: holds <c>Volumes\</c> and <c>Diagnostics\</c>.</summary>
		public static string RootDirectory { get; } = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Anvil", "RadarLevel2");
		/// <summary>Where <see cref="RadarDiagnostics"/> writes (MainWindow inits it here; Settings -> Storage reads it).</summary>
		public static string DiagnosticsDirectory { get; } = Path.Combine(RootDirectory, "Diagnostics");

		// The active size cap in bytes = the persisted setting, or the fallback when it's unset/nonsensical.
		private long SizeCapBytes
		{
			get
			{
				var gb = _settings.Settings.RadarCacheMaxGb;
				if (gb <= 0) gb = DefaultCacheMaxGb;
				return (long)gb * 1024 * 1024 * 1024;
			}
		}

		private readonly HttpClient _http;
		private readonly ILogger<Level2RadarService> _logger;
		private readonly ISettingsService _settings;
		private readonly NonStandardVcpLog _nonStandardVcps;

		public Level2RadarService(ILogger<Level2RadarService> logger, ISettingsService settings, NonStandardVcpLog nonStandardVcps)
		{
			_logger = logger;
			_settings = settings;
			_nonStandardVcps = nonStandardVcps;
			CacheDirectory = Path.Combine(RootDirectory, "Volumes");
			Directory.CreateDirectory(CacheDirectory);

			_http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
			_http.DefaultRequestHeaders.UserAgent.ParseAdd("Anvil/1.0");

			SweepCacheOnStartup();
			_settings.Settings.PropertyChanged += OnSettingChanged;
		}

		// Settings -> Storage changed a limit: apply it now (off the UI thread), not at the next launch. The volume sweep
		// keeps the mid-session protection, so a loop on screen is never trimmed under you.
		private void OnSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
		{
			switch (e.PropertyName)
			{
				case nameof(AppSettings.RadarCacheMaxGb):
				case nameof(AppSettings.RadarCacheKeepDays):
					_ = Task.Run(() =>
					{
						try { SweepVolumeCache(SizeCapBytes, SweepProtectWindow); }
						catch (Exception ex) { _logger.LogWarning(ex, "Cache sweep after a limit change failed"); }
					});
					break;
				case nameof(AppSettings.RadarDiagnosticsMaxGb):
				case nameof(AppSettings.RadarDiagnosticsKeepDays):
					_ = Task.Run(() =>
					{
						try { TrimDiagnostics(); }
						catch (Exception ex) { _logger.LogWarning(ex, "Diagnostics trim after a limit change failed"); }
					});
					break;
			}
		}

		public string CacheDirectory { get; }

		public async Task<IReadOnlyList<string>> GetRecentKeysAsync(RadarSite site, int count, CancellationToken cancellationToken = default)
		{
			var now = DateTimeOffset.UtcNow;
			var keys = await KeysForDayAsync(site.Id, now, cancellationToken);

			// Early in the UTC day there may be fewer than `count` today; prepend yesterday.
			if (keys.Count < count)
			{
				var prev = await KeysForDayAsync(site.Id, now.AddDays(-1), cancellationToken);
				prev.AddRange(keys);
				keys = prev;
			}

			var recent = keys.Count > count ? keys.GetRange(keys.Count - count, count) : keys;
			PruneCache(site.Id, recent);
			return recent;
		}

		public async Task<RadarScanInfo?> GetLatestScanAsync(RadarSite site, CancellationToken cancellationToken = default)
		{
			// Newest ARCHIVE volume for the site (listing only), then ensure its lowest tilt is cached -
			// EnsureCachedAsync fills VolumeTime + ModeText (the VCP, parsed from the tilt's metadata).
			// Use the window listing (last few hours) rather than GetRecentKeysAsync so we DON'T prune the
			// site's cache: browsing a detail must never disturb a loop running on the same site.
			var now = DateTimeOffset.UtcNow;
			var keys = await GetKeysForWindowAsync(site, now.AddHours(-6), now, cancellationToken);
			if (keys.Count == 0)
			{
				return null; // no recent data in the feed for this site
			}

			var archive = await EnsureCachedAsync(site, keys[^1], tiltAngle: null, cancellationToken: cancellationToken);
			if (archive is null)
			{
				return null;
			}

			// The archive runs ~5-10 min behind, but the loop's LIVE frame comes from the near-real-time
			// chunks bucket (~1-2 min) - so reporting the archive alone made this read minutes staler than
			// the loop showing the same site. Take the newest chunks volume's start when it's fresher. This
			// is a LISTING only (no chunk downloads, no _liveVolKey/_liveBlocks mutation), so it can't
			// disturb the live-frame cache of a loop polling a different site.
			var scanTime = archive.VolumeTime;
			try
			{
				if (await FindNewestChunkVolumeAsync(site.Id, cancellationToken) is { } newest
					&& newest.start > scanTime && newest.start <= now)
				{
					scanTime = newest.start;
				}
			}
			catch (OperationCanceledException) { throw; }
			catch { /* chunks are best-effort: fall back to the archive time */ }

			return new RadarScanInfo(scanTime, archive.ModeText);
		}

		public async Task<IReadOnlyList<string>> GetKeysForWindowAsync(RadarSite site, DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken cancellationToken = default)
		{
			if (endUtc < startUtc)
			{
				(startUtc, endUtc) = (endUtc, startUtc);
			}

			// List every UTC day the window touches (the bucket paths are <y>/<m>/<d>/<SITE>/), then
			// keep only the volumes whose scan time lands inside the window. Unlike the live path we do
			// NOT prune the cache here - past frames the user loaded shouldn't be deleted by a later
			// live loop's prune (and vice-versa); the cache simply accumulates.
			var all = new List<string>();
			for (var day = startUtc.UtcDateTime.Date; day <= endUtc.UtcDateTime.Date; day = day.AddDays(1))
			{
				cancellationToken.ThrowIfCancellationRequested();
				all.AddRange(await KeysForDayAsync(site.Id, new DateTimeOffset(day, TimeSpan.Zero), cancellationToken));
			}

			return all
				.Select(k => (key: k, time: ParseVolumeTime(k)))
				.Where(x => x.time is { } t && t >= startUtc && t <= endUtc)
				.OrderBy(x => x.time)
				.Select(x => x.key)
				.ToList();
		}

		// Size of the leading range-request used to grab just the lowest tilt of a raw (modern) volume.
		// The 0.5 deg cut sits at the FILE START (metadata + surveillance + its Doppler companion + the
		// first radial of the next tilt, which proves the tilt is complete), so a few MB usually holds
		// it. 5 MB clears the biggest super-res split-cut tilts while being a fraction of a full
		// ~10-30 MB volume; if a tilt somehow doesn't fit, EnsureCachedAsync falls back to a full GET.
		private const int LowestTiltPrefixBytes = 5 * 1024 * 1024;

		// Parallel full-volume downloads during the tilt raw-prefetch. Deliberately lower than the live
		// chunk concurrency (8): these are ~10-30 MB each and run speculatively in the background, so they
		// must not starve the live-frame poll or the archive backfill the user is actually watching.
		private const int RawPrefetchConcurrency = 3;

		// Scan-mode line for an archive/replay frame, parsed from its cached single-tilt buffer's leading
		// metadata - the live SelectLatestSweep path doesn't run for archive frames, so this is how a
		// past-event loop gets its scan readout. Emits the SAME format as live ("VCP 212, precip,
		// MESO-SAILS x2, 0.5 degx3"), including the designed sweep count from the Message 5 elevation table and
		// MRLE from its supplemental word; falls back to VCP + regime alone if that count didn't parse. Null (rendered as "-") when
		// the VCP itself can't be read (a raw-fallback or legacy volume). (A 2011-era VCP 12 correctly
		// reads 0.5 degx1 - no SAILS existed pre-2014 - and the RDA build in Message 2 says so: "pre-SAILS".)
		private static (string? mode, int vcp) ModeTextFromTilt(byte[] tilt, DateTimeOffset volumeTime)
		{
			var (vcp, sweeps) = ReadModeFromExtractedTilt(tilt);
			if (!IsUsableVcp(vcp))
			{
				return (null, 0);
			}
			// Clamp mirrors the live path (SAILS tops out at x3 = 4 base scans); an out-of-range count
			// means a misparse, so drop to VCP + regime rather than show a bogus "0.5 degx9".
			return (sweeps is >= 1 and <= 6
				? DescribeMode(vcp, sweeps, SailsExisted(ReadRdaBuildFromExtractedTilt(tilt), volumeTime),
					ReadMrleTiltsFromExtractedTilt(tilt))
				: DescribeVcp(vcp), vcp);
		}

		// Every frame leaving this service passes here: a pattern VcpCatalog doesn't list is written to the
		// non-standard log (a no-op for a catalogued one). All three return paths - cached, fetched, live.
		private RadarVolume Noted(RadarVolume volume, int vcp)
		{
			if (IsUsableVcp(vcp) && !IsKnownVcp(vcp))
			{
				_nonStandardVcps.Record(volume.Site.Id, vcp, volume.VolumeTime, volume.Tilts);
			}
			return volume;
		}

		// Extracts ONE tilt from a decompressed AR2V volume: the base (lowest) tilt when tiltAngle is
		// null, else the cut at that angle. Two paths rather than one because they answer different
		// questions - the base path anchors on the first radial and needs no VCP table (so it works on a
		// legacy volume whose Message 5 won't parse), while targeting a specific tilt inherently requires
		// that table. Both yield the same KIND of buffer, so nothing downstream knows which ran.
		// Important: TWO WALKERS, TRIED IN ORDER - the LDM one first, ALWAYS, so the battle-hardened modern path is
		// bit-for-bit unchanged and cannot regress. It returns null on a legacy volume (its control-word walk
		// finds no bzip2 blocks in an uncompressed AR2V and bails with records=0), and only THEN does the
		// uncompressed walker get a turn. Additive by construction: nothing modern reaches the second call.
		//
		// Important: Higher tilts still return null on a legacy volume, exactly as before - the caller then falls back
		// to the base tilt honestly (see LoadLoopCoreAsync). Legacy tilt SELECTION is reachable from the same
		// walker and is deliberately not wired up in this change; do that as its own step, with its own
		// TiltCheck run, rather than smuggling it in behind a perf fix.
		private static byte[]? ExtractTilt(byte[] data, string siteId, float? tiltAngle)
		{
			var ldm = tiltAngle is null
				? TryExtractLowestTilt(data, siteId)
				: TryExtractTiltByAngle(data, siteId, tiltAngle.Value, out _);
			if (ldm is not null || tiltAngle is not null)
			{
				return ldm;
			}
			return TryExtractLowestTiltUncompressed(data, siteId, out _);
		}

		// -- EVERY download body comes through here (the load-time log's bytes; the Dev speed cap) ------------------
		// The current frame's meter rides an AsyncLocal BOX set by EnsureCachedAsync: the parallel sub-range tasks it
		// starts inherit the same box and add to it, so a frame's bytes are counted whichever path fetched them.
		// Expected = the sizes of every body this frame's fetch has started (a response's Content-Length is added when its
		// read begins), so Bytes / Expected is how far through what it has asked for so far - the loading screen's
		// per-download fill. A fallback (prefix -> whole file) asks for more, so the fill can step back: that is true.
		private sealed class FetchMeter { public long Bytes; public long Expected; }
		private static readonly AsyncLocal<FetchMeter?> Meter = new();
		private static long _totalBytesDownloaded;

		// The frames being fetched right now, by archive key - read by the loading screen (TryGetDownloadProgress).
		private readonly ConcurrentDictionary<string, FetchMeter> _inFlight = new();

		/// <summary>Every Level II byte this process has downloaded - frames, the background raw prefetch, live chunks.
		/// The load-time log takes the difference across a load (it catches the prefetch, which no frame owns).</summary>
		public static long TotalBytesDownloaded => Interlocked.Read(ref _totalBytesDownloaded);

		public bool TryGetDownloadProgress(string key, out long bytes, out long expectedBytes)
		{
			if (_inFlight.TryGetValue(key, out var meter))
			{
				bytes = Interlocked.Read(ref meter.Bytes);
				expectedBytes = Interlocked.Read(ref meter.Expected);
				return true;
			}
			bytes = expectedBytes = 0;
			return false;
		}

		// A body of this many bytes is about to be read for the current frame (null = the server didn't say).
		private static void ExpectBytes(long? length)
		{
			if (Meter.Value is { } meter && length is > 0 and { } n) Interlocked.Add(ref meter.Expected, n);
		}

		// Important: STREAMED in chunks, each charged as it lands - not ReadAsByteArrayAsync, which charged the whole body at the
		// end: the loading screen's per-download fill would only ever jump from empty to full (2026-10-04).
		// Important: ConfigureAwait(false) on EVERY await in the download helpers (this one, the sub-range / prefix / whole-object
		// readers below, StreamGzBaseTiltAsync): the loop engine calls in from the UI thread, and without it each 64 KB
		// chunk resumed there - ~9,300 UI-thread wakeups per cold Derecho seeding pass (perf.ui svcHops, 2026-10-12).
		// Safe: they touch only locals, the AsyncLocal Meter (flows across threads), Interlocked counters and the locked
		// Dev cap. Their CALLERS still await without it, so anything touching VM state resumes on the UI thread as before.
		// Important: read through StallDeadlineStream - HttpClient.Timeout stops at the headers (docs/bugs.md S48).
		internal static async Task<byte[]> ReadBodyAsync(HttpContent content, CancellationToken ct, TimeSpan? stallAfter = null)
		{
			var length = content.Headers.ContentLength;
			ExpectBytes(length);
			await using var stream = new StallDeadlineStream(await content.ReadAsStreamAsync(ct).ConfigureAwait(false), stallAfter);
			using var body = length is > 0 and <= int.MaxValue ? new MemoryStream((int)length.Value) : new MemoryStream();
			var chunk = System.Buffers.ArrayPool<byte>.Shared.Rent(BodyChunkBytes);
			try
			{
				int read;
				while ((read = await stream.ReadAsync(chunk.AsMemory(0, BodyChunkBytes), ct).ConfigureAwait(false)) > 0)
				{
					RadarPerfCounters.NoteHop(); // perf.ui: a chunk that woke the UI thread
					body.Write(chunk, 0, read);
					await ChargeChunkAsync(read, ct).ConfigureAwait(false);
				}
			}
			finally
			{
				System.Buffers.ArrayPool<byte>.Shared.Return(chunk);
			}
			return body.Length == body.Capacity ? body.GetBuffer() : body.ToArray();
		}

		private const int BodyChunkBytes = 64 * 1024;

		// Every downloaded byte, whole body or streamed chunk: the frame's meter, the process total, the Dev cap.
		private static Task ChargeChunkAsync(int bytes, CancellationToken ct)
		{
			if (Meter.Value is { } meter) Interlocked.Add(ref meter.Bytes, bytes);
			Interlocked.Add(ref _totalBytesDownloaded, bytes);
			return DevBandwidthLimit.ChargeAsync(bytes, ct); // DEV-ONLY: a no-op unless the Dev tab set a cap
		}

		public int ForgetCachedRange(string siteId, DateTimeOffset startUtc, DateTimeOffset endUtc)
		{
			// +/- 15 min: a window's listing can reach a volume just outside it, and deleting a neighbour only costs a refetch.
			var from = startUtc.AddMinutes(-15);
			var to = endUtc.AddMinutes(15);
			var removed = 0;
			foreach (var file in Directory.EnumerateFiles(CacheDirectory, siteId + "_*"))
			{
				if (!IsCachedInRange(Path.GetFileName(file), siteId, from, to)) continue;
				try { File.Delete(file); removed++; }
				catch (IOException) { } // in use by a decode right now - the run's cold pass reports the count
				catch (UnauthorizedAccessException) { }
			}
			return removed;
		}

		// "KTLX_19990503_233012_e024.V06" / ".raw" / "_vwp.V06" -> its volume time is inside [from, to]. Another site's file
		// ("KTLXX_..." can't happen - ids are 4 letters - but the "_" after the id is checked anyway) or no stamp -> false.
		internal static bool IsCachedInRange(string fileName, string siteId, DateTimeOffset from, DateTimeOffset to)
		{
			if (fileName.Length < siteId.Length + 16 || !fileName.StartsWith(siteId + "_", StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			return DateTimeOffset.TryParseExact(fileName.Substring(siteId.Length + 1, 15), "yyyyMMdd_HHmmss",
					CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
				&& t >= from && t <= to;
		}

		public async Task<RadarVolume?> EnsureCachedAsync(RadarSite site, string key, float? tiltAngle = null, bool prioritized = false, CancellationToken cancellationToken = default)
		{
			var meter = Meter.Value = new FetchMeter();
			var clock = System.Diagnostics.Stopwatch.StartNew();
			// Base tilts only: those are the loop's frames (a tilt switch or the storm-motion volume isn't on the screen).
			var tracked = tiltAngle is null;
			if (tracked) _inFlight[key] = meter; // a second fetch of the same key (the motion reference) takes over the readout
			try
			{
				var volume = await EnsureCachedCoreAsync(site, key, tiltAngle, prioritized, cancellationToken);
				return volume is null ? null : volume with { NetworkBytes = Interlocked.Read(ref meter.Bytes), FetchMs = clock.ElapsedMilliseconds };
			}
			finally
			{
				if (tracked) _inFlight.TryRemove(new KeyValuePair<string, FetchMeter>(key, meter));
			}
		}

		private async Task<RadarVolume?> EnsureCachedCoreAsync(RadarSite site, string key, float? tiltAngle, bool prioritized, CancellationToken cancellationToken)
		{
			// A SAILS / MRLE RESCAN frame (RadarFrameKey pass >= 2) has its own path; everything below is pass 1 - the
			// volume start, exactly as before. Rescans are a BASE-tilt thing (a higher tilt has one cut per volume), so a
			// tilt request reads the volume key alone.
			if (RadarFrameKey.Pass(key) is > 1 and var pass && tiltAngle is null)
			{
				return await EnsurePassCachedAsync(site, RadarFrameKey.VolumeKey(key), pass, prioritized, cancellationToken);
			}
			key = RadarFrameKey.VolumeKey(key);
			// Pass 1 of a volume whose rescans are LOOP FRAMES joins that volume's one whole download (its rescans need it
			// anyway - the 5 MB prefix would be a second fetch of the same bytes: 216 -> ~165 MB cold on the Enid window). Not
			// the first-paint frame (prioritized): it keeps the fast prefix, since nothing is on screen until it lands.
			// Important: PLANNING rescans is not enough (2026-12-06): an overview window shows one frame per volume, and joining the
			// whole download there cost a 3 h KTLX load 449 MB and every volume decompressed whole, 40 s, for frames the
			// prefix gives in about 1 s each. NoteLoopFrames says which volumes' rescans the loop shows.
			if (tiltAngle is null && !prioritized && _rescanFrameVolumes.ContainsKey(key)
				&& _passCounts.TryGetValue(key, out var planned) && planned > 1
				&& !File.Exists(CacheFileFor(site.Id, ParseVolumeTime(key) ?? DateTimeOffset.UtcNow)))
			{
				return await EnsurePassCachedAsync(site, key, 1, prioritized, cancellationToken);
			}
			var time = ParseVolumeTime(key) ?? DateTimeOffset.UtcNow;
			var cacheFile = CacheFileFor(site.Id, time, tiltAngle);
			var localUrl = LocalUrlFor(site.Id, time, tiltAngle);

			// Reuse a tilt we've already fetched + extracted.
			if (File.Exists(cacheFile))
			{
				// Re-derive the scan mode + tilt list from the cached bytes (parse off the UI thread) so a
				// replay reload / site revisit still shows the VCP and offers tilts, though extraction is
				// skipped.
				(string? mode, int vcp) cachedMode = (null, 0);
				IReadOnlyList<float>? cachedTilts = null;
				var recut = false;
				try
				{
					var cachedBytes = await File.ReadAllBytesAsync(cacheFile, cancellationToken);
					recut = LacksLeadingMetadata(cachedBytes);
					if (!recut)
					{
						(cachedMode, cachedTilts) = await RadarCpuWork.Run(
							() => (ModeTextFromTilt(cachedBytes, time), ReadElevationAnglesFromExtractedTilt(cachedBytes)),
							cancellationToken, urgent: true); // a cache hit: tiny, and a frame is waiting on it
					}
				}
				catch (OperationCanceledException) { throw; }
				catch { /* both are best-effort; a bad read shows "-" and offers no tilt choice */ }
				// A pre-S25 cut without its metadata: drop it and cut again below (from the kept raw when there is one).
				if (!recut || tiltAngle is not null || !DropMetadatalessCut(site, time))
				{
					return Noted(new RadarVolume(localUrl, site, time, cachedMode.mode, cachedTilts, tiltAngle, RadarVolumeSource.CachedTilt), cachedMode.vcp);
				}
				if (tiltAngle is null && File.Exists(RawCacheFileFor(site.Id, time)))
				{
					return await EnsurePassCachedAsync(site, key, 1, prioritized, cancellationToken);
				}
			}

			try
			{
				// A dropped connection is retried (RetryTransientAsync): one reset from S3 used to lose the frame for good
				// (Rainsville 3 h cold seeding load, 2026-10-02: 38 of 39 frames).
				return await RetryTransientAsync(
					() => FetchAndCacheAsync(site, key, tiltAngle, prioritized, time, cacheFile, localUrl, cancellationToken),
					(ex, attempt) =>
					{
						_logger.LogInformation("{Site} fetch {Key} attempt {Attempt} failed, retrying: {Error}", site.Id, key, attempt, ex.Message);
						RadarDiagnostics.Log("svc", "fetch.retry", ("site", site.Id), ("key", key), ("attempt", attempt),
							("msg", $"{ex.GetType().Name}: {ex.Message}"));
					},
					cancellationToken);
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "{Site} fetch {Key} failed", site.Id, key);
				// Into the radar diagnostics too: a frame that never lands is otherwise silent there (the caller just
				// skips it), and that is where a dropped-frame hunt starts.
				RadarDiagnostics.Log("svc", "fetch.fail", ("site", site.Id), ("lvl", "warn"), ("key", key),
					("msg", $"{ex.GetType().Name}: {ex.Message}"));
				return null;
			}
		}

		// One attempt at fetching an uncached volume, extracting its tilt and caching it. Throws on any failure -
		// EnsureCachedCoreAsync retries the transient ones and turns the rest into a logged null.
		private async Task<RadarVolume?> FetchAndCacheAsync(RadarSite site, string key, float? tiltAngle, bool prioritized,
			DateTimeOffset time, string cacheFile, string localUrl, CancellationToken cancellationToken)
		{
			// Archived volumes (older dates) are gzip-wrapped (key ends ".gz"); the underlying
			// bytes are the same AR2V format the extractor expects, so gunzip first. Recent volumes
			// are stored raw, so the gunzip only runs for the historical Past Event Viewer fetches.
			var isGz = key.EndsWith(".gz", StringComparison.Ordinal);

			byte[]? toWrite = null;
			byte[]? fullVolume = null; // set only when we downloaded the whole thing (-> retain as .raw)
			var fromLocalRaw = false;  // the tilt came out of a prefetched raw on disk (the load-time log's source)
			// FIRST-PAINT TIMING (read-only) -> fetch.tilt: which path produced the tilt, and its network vs CPU split
			// (cpu INCLUDES the wait for a RadarCpuWork slot). The pass-1 twin of fetch.passes.
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var path = "";
			long netMs = 0, cpuMs = 0, netBytes = 0;

			// PREFETCHED RAW: one volume download holds EVERY tilt, so if the background prefetch has
			// already pulled this volume, any tilt is a local decompress - no network at all. This is
			// what makes switching tilts feel like switching products (see PrefetchRawVolumesAsync).
			var rawFile = RawCacheFileFor(site.Id, time);
			if (File.Exists(rawFile))
			{
				try
				{
					path = "raw";
					var rawBytes = await File.ReadAllBytesAsync(rawFile, cancellationToken);
					var cpuAt = clock.ElapsedMilliseconds;
					toWrite = await RadarCpuWork.Run(() => ExtractTilt(rawBytes, site.Id, tiltAngle), cancellationToken, urgent: prioritized, wide: prioritized);
					cpuMs += clock.ElapsedMilliseconds - cpuAt;
					fromLocalRaw = toWrite is not null;

					// The raw IS the whole volume (and it's written atomically, so a file on disk is
					// complete). If the tilt isn't in it, the tilt does not exist - re-downloading the
					// same bytes to rediscover that would be pure waste. Say so now.
					if (toWrite is null && tiltAngle is not null)
					{
						RadarDiagnostics.Log("svc", "extract", ("site", site.Id), ("lvl", "warn"),
							("msg", $"tilt {tiltAngle:0.00}° not in cached volume {key}"));
						return null;
					}
				}
				catch (OperationCanceledException) { throw; }
				catch { /* a corrupt/unreadable raw just falls through to the network paths below */ }
			}

			// FAST PATH (base tilt, raw/modern volumes): the lowest tilt lives at the START of the
			// file, so range-GET just a leading prefix and extract from that - a few MB instead of the
			// whole ~10-30 MB volume, cutting download time for both first paint and every backfill
			// frame. Only when that prefix doesn't already hold a COMPLETE tilt (completedTilt) do we
			// fall back to the full download below. (.gz historical/legacy files aren't range-friendly
			// - a partial gzip stream can't be relied on - so they always take the full path.)
			//
			// A HIGHER tilt can't use this: it isn't at the file start, so the prefix wouldn't contain
			// it. Higher tilts go straight to the full download (or, above, the prefetched raw).
			if (toWrite is null && tiltAngle is null && !isGz)
			{
				// The newest frame (prioritized) parallelizes the prefix download - a single S3 stream is
				// throughput-limited/variable, so the newest-alone fetch (the first-paint gate) was hitting
				// ~3.7 s for 5 MB; parallel sub-ranges make it a reliable ~0.8 s. Backfill stays single (it
				// already runs many frames concurrently = multi-stream across frames).
				// 2026-12-06: the backfill splits too, into 2. One single-stream prefix in a NowCast KTLX fill took 3.3 s while
				// the rest took 0.2-0.4 s, and set the whole loop's finish (4.7 s). Two half-size streams halve a slow one.
				path = prioritized ? "prefix-parallel" : "prefix-2";
				var netAt = clock.ElapsedMilliseconds;
				var prefix = await TryGetRangePrefixParallelAsync(key, LowestTiltPrefixBytes, cancellationToken,
					prioritized ? PrefixParallelism : BackfillPrefixStreams);
				netMs += clock.ElapsedMilliseconds - netAt;
				netBytes += prefix?.Length ?? 0;
				if (prefix is not null)
				{
					var cpuAt = clock.ElapsedMilliseconds;
					toWrite = await RadarCpuWork.Run(() =>
					{
						try
						{
							var tilt = TryExtractLowestTilt(prefix, site.Id, out var completedTilt);
							return completedTilt ? tilt : null; // truncated prefix -> trigger a full download
						}
						catch
						{
							return null;
						}
					}, cancellationToken, urgent: prioritized, wide: prioritized);
					cpuMs += clock.ElapsedMilliseconds - cpuAt;
				}
			}

			// STREAMED .gz (base tilt): a gzip stream DOES decode front to back - only its trailing CRC needs the
			// whole file - and the base tilt sits at the start. So stream it, gunzip what has arrived every few
			// hundred KB, and stop the download the moment a COMPLETE base tilt comes out. Measured 2026-10-02
			// (TiltCheck --gzprefix, real 2011/2013 KTLX/KHTX/KSGF volumes): 18-25% of the download, the tilt
			// byte-identical to the whole file's. No complete tilt by end of file (pre-2008 volumes cut no tilt)
			// -> the bytes already downloaded go to the FULL DOWNLOAD path below, unchanged: nothing fetches twice.
			byte[]? streamedGz = null;
			if (toWrite is null && tiltAngle is null && isGz)
			{
				path = "gz-stream"; // download + gunzip interleave here: all of it lands in netMs
				var netAt = clock.ElapsedMilliseconds;
				using var response = await _http.GetAsync(BucketBase + key, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
				response.EnsureSuccessStatusCode();
				ExpectBytes(response.Content.Headers.ContentLength); // the whole file: the fill stops early when the tilt is in
				await using var body = new StallDeadlineStream(await response.Content.ReadAsStreamAsync(cancellationToken));
				(toWrite, streamedGz) = await StreamGzBaseTiltAsync(body, site.Id, ChargeChunkAsync, prioritized, cancellationToken);
				netMs += clock.ElapsedMilliseconds - netAt;
			}

			// FULL DOWNLOAD: a higher tilt with no prefetched raw, a .gz file, a prefix too short to
			// hold the whole tilt, or a failed range request. Extract on a worker thread.
			//
			// On extraction failure the BASE tilt falls back to caching the whole volume - the JS
			// decoder reads that fine and its Math.min(elevations) still lands on the base tilt, so the
			// result is correct, just slower. That fallback is WRONG for a higher tilt and must not be
			// taken: the whole volume would decode to Math.min = the BASE tilt, silently painting 0.5 deg
			// while the combo reads 2.4 deg. Returning null instead lets the caller fall back to the base
			// tilt honestly (see LoadLoopCoreAsync). This is the path legacy .gz volumes take - they
			// gunzip to a fully-uncompressed AR2V with no bzip2 LDM records, which no tilt extraction
			// can walk, so they have no tilt selection at all.
			if (toWrite is null)
			{
				// Important: The first-paint frame splits this whole-object download across parallel sub-ranges;
				// the backfill deliberately does NOT. Same rule as the prefix path above: a replay backfill
				// runs up to 12 frames at once, so splitting each into 4 would open ~48 S3 connections and
				// over-subscribe the link without adding bandwidth. Only the frame nothing else is waiting
				// behind gets its own streams.
				// Important: A LEGACY .gz reaches this only when the STREAMED path above found no complete base tilt in
				// the whole file (streamedGz = those bytes, reused) or wants a higher tilt. (This comment used to
				// say a partial gzip stream isn't decompressible - it is, front to back; it can't be RANGE-read
				// from the middle, which is a different thing.) Measured 2026-09-08: a cold site sat 13 s before
				// its first extract event, the whole of a 16 s first paint - fetch dominates a replay.
				path = path.Length == 0 ? "full" : path + "+full"; // "prefix+full" = the prefix didn't hold a whole tilt
				var netAt = clock.ElapsedMilliseconds;
				byte[]? raw = streamedGz ?? (prioritized
					? await GetFullParallelAsync(key, cancellationToken)
					: null);
				if (raw is null)
				{
					using var response = await _http.GetAsync(BucketBase + key, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
					response.EnsureSuccessStatusCode();
					raw = await ReadBodyAsync(response.Content, cancellationToken);
				}
				if (streamedGz is null) { netMs += clock.ElapsedMilliseconds - netAt; netBytes += raw.Length; }
				var cpuAt = clock.ElapsedMilliseconds;
				var (extracted, volume) = await RadarCpuWork.Run<(byte[]?, byte[]?)>(() =>
				{
					try
					{
						var data = isGz ? Gunzip(raw) : raw;
						var tilt = ExtractTilt(data, site.Id, tiltAngle);
						return (tilt ?? (tiltAngle is null ? data : null), data);
					}
					catch (Exception ex)
					{
						_logger.LogWarning(ex, "{Site} tilt extract failed, caching raw volume", site.Id);
						return (tiltAngle is null ? raw : null, null);
					}
				}, cancellationToken, urgent: prioritized, wide: prioritized);
				cpuMs += clock.ElapsedMilliseconds - cpuAt;
				toWrite = extracted;
				fullVolume = volume;
			}

			if (toWrite is null)
			{
				// The volume genuinely has no cut at this angle (a VCP whose table and radials
				// disagree). Report it rather than caching a bogus file.
				RadarDiagnostics.Log("svc", "extract", ("site", site.Id), ("lvl", "warn"),
					("msg", $"no tilt {tiltAngle:0.00}° in {key}"));
				return null;
			}

			await WriteCacheFileAsync(cacheFile, toWrite, cancellationToken);
			var syncAt = RadarPerfCounters.BeginSync(); // perf.ui: the tail below runs on the caller's context
			MaybeSweepAfterWrite(); // the folder just grew - see the note over MaybeSweepAfterWrite

			// Having paid for the whole volume, keep it: every OTHER tilt is now a local extract. This
			// is the same bytes the prefetch would fetch, so retaining costs disk we'd have spent
			// anyway, and it means a tilt switch that outran the prefetch doesn't re-download. Skipped
			// for .gz (legacy volumes predate dual-pol/tilt interest and often don't extract at all).
			if (fullVolume is not null && !isGz)
			{
				RadarPerfCounters.EndSync(syncAt);
				await WriteRawAsync(rawFile, fullVolume, cancellationToken);
				syncAt = RadarPerfCounters.BeginSync();
			}

			var (mode, vcp) = ModeTextFromTilt(toWrite, time); // VCP + regime for the archive/replay scan line
			var tilts = ReadElevationAnglesFromExtractedTilt(toWrite);
			RadarPerfCounters.EndSync(syncAt);
			RadarDiagnostics.Log("svc", "fetch.tilt", ("site", site.Id), ("key", key), ("urgent", prioritized),
				("tilt", tiltAngle), ("path", path), ("mb", Math.Round(netBytes / 1048576.0, 1)), ("netMs", netMs), ("cpuMs", cpuMs),
				("totalMs", clock.ElapsedMilliseconds));
			return Noted(new RadarVolume(localUrl, site, time, mode, tilts, tiltAngle,
				fromLocalRaw ? RadarVolumeSource.LocalRaw : RadarVolumeSource.Network), vcp);
		}

		// -- SAILS / MRLE RESCANS: every 0.5 deg pass of a volume is a frame ---------------------------------------------
		// A rescan sits deep in the file (measured: the last of 4 pairs ends ~94% in), so it costs the WHOLE volume -
		// fetched once per volume however many of its passes ask (_passWork), every pass extracted and cached in one go,
		// the raw retained (any tilt is then a local extract, as after any full download). Pass 1 keeps its own prefix
		// fast path above; the files share the volume stamp, so PruneCache keeps or drops a volume's passes together.

		// In-flight whole-volume pass extractions, by volume key: passes 2-4 of one volume asked at once share one download,
		// and its meter (the frames that joined it show that download filling on the loading screen).
		// OnlyPass: the first-paint frame's work cuts just its own pass (TryExtractBasePasses' onlyPass); a frame of another
		// pass that joined it starts its own work afterwards, from the raw that work kept.
		private readonly ConcurrentDictionary<string, (Lazy<Task> Work, FetchMeter Meter, int? OnlyPass)> _passWork = new(StringComparer.Ordinal);

		// Planned pass counts already read (a volume's Message 5 never changes), by volume key.
		private readonly ConcurrentDictionary<string, int> _passCounts = new(StringComparer.Ordinal);

		// Volumes with a rescan among some loop's frames (NoteLoopFrames): only their pass 1 joins the whole download.
		// Never cleared: a volume once looped with its rescans keeps the old rule, which is only ever the slower one.
		private readonly ConcurrentDictionary<string, byte> _rescanFrameVolumes = new(StringComparer.Ordinal);

		public void NoteLoopFrames(IEnumerable<string> frameKeys)
		{
			foreach (var volume in RescanFrameVolumes(frameKeys)) _rescanFrameVolumes[volume] = 0;
		}

		/// <summary>The volumes that have a rescan (pass 2 or later) among <paramref name="frameKeys"/>, once each.</summary>
		internal static IEnumerable<string> RescanFrameVolumes(IEnumerable<string> frameKeys) =>
			frameKeys.Where(f => RadarFrameKey.Pass(f) > 1).Select(RadarFrameKey.VolumeKey).Distinct(StringComparer.Ordinal);

		public async Task<IReadOnlyDictionary<string, int>> GetBasePassCountsAsync(RadarSite site, IReadOnlyList<string> volumeKeys,
			CancellationToken cancellationToken = default)
		{
			using var gate = new SemaphoreSlim(PassProbeConcurrency);
			await Task.WhenAll(volumeKeys.Distinct(StringComparer.Ordinal).Select(async key =>
			{
				if (_passCounts.ContainsKey(key)) return;
				await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
				try
				{
					_passCounts[key] = await ReadPlannedPassesAsync(site, key, cancellationToken).ConfigureAwait(false);
				}
				catch (OperationCanceledException) { throw; }
				catch (Exception ex)
				{
					// One frame per volume for this one - the loop still loads, it just doesn't gain this volume's rescans.
					RadarDiagnostics.Log("svc", "passes.probe", ("site", site.Id), ("lvl", "warn"), ("key", key), ("msg", ex.Message));
				}
				finally
				{
					gate.Release();
				}
			})).ConfigureAwait(false);
			return volumeKeys.ToDictionary(k => k, k => _passCounts.TryGetValue(k, out var n) ? n : 1, StringComparer.Ordinal);
		}

		// A volume's PLANNED 0.5 deg passes (Level2Format.PlannedBasePasses): from its cached base tilt when there is one (every
		// tilt carries the leading metadata), else an 8 KB range read of the metadata record (ArchiveVolumeLister.ReadVcpAsync's
		// read). A legacy .gz can't be range-read and stays one frame per volume.
		private async Task<int> ReadPlannedPassesAsync(RadarSite site, string key, CancellationToken ct)
		{
			if (key.EndsWith(".gz", StringComparison.Ordinal)) return 1;
			if (ParseVolumeTime(key) is { } time && File.Exists(CacheFileFor(site.Id, time)))
			{
				var records = await ReadTiltRecordsAsync(CacheFileFor(site.Id, time), ct).ConfigureAwait(false);
				if (records.Length > 0) return PlannedBasePasses(new List<(byte[] block, int elev)> { (records, 0) });
			}
			var prefix = await TryGetRangeAsync(key, PassProbeBytes, ct).ConfigureAwait(false);
			if (prefix is null || prefix.Length < 28) return 1;
			var recordBytes = Math.Abs((prefix[24] << 24) | (prefix[25] << 16) | (prefix[26] << 8) | prefix[27]);
			if (recordBytes is <= 0 or > 512 * 1024) return 1;
			if (28 + recordBytes > prefix.Length)
			{
				prefix = await TryGetRangeAsync(key, 28 + recordBytes, ct).ConfigureAwait(false);
				if (prefix is null) return 1;
			}
			var metadata = DecompressChunk(prefix, isS: true);
			return metadata is null ? 1 : PlannedBasePasses(new List<(byte[] block, int elev)> { (metadata, 0) });
		}

		// A cached tilt's records: the file without its 24-byte header, or empty when it holds nothing more. Read from past
		// the header rather than read whole and sliced, which would make a second ~10 MB copy (bugs.md U20).
		internal static async Task<byte[]> ReadTiltRecordsAsync(string path, CancellationToken ct)
		{
			const int headerSize = 24;
			await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, useAsync: true);
			if (file.Length <= headerSize) return Array.Empty<byte>();
			var records = new byte[file.Length - headerSize];
			file.Position = headerSize;
			await file.ReadExactlyAsync(records, ct).ConfigureAwait(false);
			return records;
		}

		private const int PassProbeBytes = 8 * 1024; // the metadata record is 2.3-3.9 KB compressed (ArchiveVolumeLister)
		private const int PassProbeConcurrency = 12;   // tiny reads; the replay backfill's parallelism

		private async Task<RadarVolume?> EnsurePassCachedAsync(RadarSite site, string volumeKey, int pass, bool prioritized, CancellationToken ct)
		{
			var volumeTime = ParseVolumeTime(volumeKey) ?? DateTimeOffset.UtcNow;
			var source = RadarVolumeSource.CachedTilt;
			// A pre-S25 cut without its metadata goes, so the whole-volume cut below writes it again (from the kept raw).
			if (FindPassFile(site.Id, volumeTime, pass) is { } old && LacksLeadingMetadata(await ReadHeadAsync(old.Path, ct)))
			{
				DropMetadatalessCut(site, volumeTime);
			}
			if (FindPassFile(site.Id, volumeTime, pass) is null)
			{
				var mine = Meter.Value ?? new FetchMeter();
				// The first-paint frame (prioritized) cuts only its own pass: on a SAILS volume that is a quarter of the unpack.
				int? onlyPass = prioritized ? pass : null;
				var entry = _passWork.GetOrAdd(volumeKey, _ => (new Lazy<Task>(() =>
				{
					Meter.Value = mine; // the download charges the meter of the frame that started it
					return CachePassesWithRetryAsync(site, volumeKey, volumeTime, prioritized, onlyPass, ct);
				}), mine, onlyPass));
				var frameKey = RadarFrameKey.Of(volumeKey, pass);
				var joined = !ReferenceEquals(entry.Meter, mine);
				if (joined) _inFlight[frameKey] = entry.Meter; // this frame fills with the volume's one download
				try
				{
					await entry.Work.Value.ConfigureAwait(false);
				}
				catch (OperationCanceledException) { throw; }
				catch (Exception ex)
				{
					_logger.LogWarning(ex, "{Site} rescan fetch {Key} failed", site.Id, volumeKey);
					RadarDiagnostics.Log("svc", "fetch.fail", ("site", site.Id), ("lvl", "warn"), ("key", RadarFrameKey.Of(volumeKey, pass)),
						("msg", $"{ex.GetType().Name}: {ex.Message}"));
					return null;
				}
				finally
				{
					if (joined) _inFlight.TryRemove(new KeyValuePair<string, FetchMeter>(frameKey, entry.Meter));
					_passWork.TryRemove(new KeyValuePair<string, (Lazy<Task>, FetchMeter, int?)>(volumeKey, entry));
				}
				source = RadarVolumeSource.Network;
				// Joined a first-paint work that cut another pass only: cut this one now (from the raw it kept, no download).
				if (entry.OnlyPass is { } cutOnly && cutOnly != pass && FindPassFile(site.Id, volumeTime, pass) is null)
				{
					return await EnsurePassCachedAsync(site, volumeKey, pass, false, ct).ConfigureAwait(false);
				}
			}

			if (FindPassFile(site.Id, volumeTime, pass) is not { } file)
			{
				// Message 5 planned it, the volume didn't scan it (a VCP change or a restart mid-volume): no frame here.
				RadarDiagnostics.Log("svc", "extract", ("site", site.Id), ("lvl", "warn"),
					("msg", $"pass {pass} planned but not in {volumeKey}"));
				return null;
			}
			var bytes = await File.ReadAllBytesAsync(file.Path, ct);
			var ((mode, vcp), tilts) = await RadarCpuWork.Run(
				() => (ModeTextFromTilt(bytes, file.Time), ReadElevationAnglesFromExtractedTilt(bytes)), ct, urgent: true);
			return Noted(new RadarVolume($"https://{CacheHostName}/{Path.GetFileName(file.Path)}", site, file.Time, mode, tilts, null, source), vcp);
		}

		private Task CachePassesWithRetryAsync(RadarSite site, string volumeKey, DateTimeOffset volumeTime, bool prioritized,
			int? onlyPass, CancellationToken ct) =>
			RetryTransientAsync<bool>(
				async () => { await CachePassesAsync(site, volumeKey, volumeTime, prioritized, onlyPass, ct); return true; },
				(ex, attempt) => RadarDiagnostics.Log("svc", "fetch.retry", ("site", site.Id), ("key", volumeKey), ("attempt", attempt),
					("msg", $"{ex.GetType().Name}: {ex.Message}")),
				ct);

		// A cached cut the pre-S25 whole-volume extractor wrote WITHOUT its leading metadata (no VCP / mode / rescans for the
		// scan readout - bugs.md S25). Drops that VOLUME's base cut + every pass cut together, so ONE whole-volume cut (from
		// the kept raw) rewrites them all - one at a time, each rescan frame re-decompressed the volume. Higher-tilt files
		// (_eNNN) are left alone. False if the base file couldn't go (it's then served as is).
		private bool DropMetadatalessCut(RadarSite site, DateTimeOffset volumeTime)
		{
			var stamp = volumeTime.ToUniversalTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
			var dropped = 0;
			try
			{
				foreach (var pass in Directory.EnumerateFiles(CacheDirectory, $"{site.Id}_{stamp}_p*.V06").ToList())
				{
					try { File.Delete(pass); dropped++; } catch { /* best effort: FindPassFile re-checks it */ }
				}
				File.Delete(CacheFileFor(site.Id, volumeTime));
				RadarDiagnostics.Log("svc", "cache.recut", ("site", site.Id), ("vol", stamp), ("passFiles", dropped), ("why", "no metadata"));
				return true;
			}
			catch (Exception ex)
			{
				RadarDiagnostics.Log("svc", "cache.recut", ("site", site.Id), ("lvl", "warn"), ("vol", stamp), ("error", ex.GetType().Name));
				return false;
			}
		}

		// The first bytes of a cached cut - enough for LacksLeadingMetadata (header + the first record's first radial).
		private static async Task<byte[]> ReadHeadAsync(string path, CancellationToken ct)
		{
			await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
				4096, useAsync: true);
			var head = new byte[(int)Math.Min(stream.Length, 64 * 1024)];
			await stream.ReadExactlyAsync(head, ct).ConfigureAwait(false);
			return head;
		}

		// One whole volume -> every pass's file (pass 1 under the base name, byte-identical to its prefix extraction), and
		// the raw kept.
		private async Task CachePassesAsync(RadarSite site, string volumeKey, DateTimeOffset volumeTime, bool prioritized,
			int? onlyPass, CancellationToken ct)
		{
			// FIRST-PAINT TIMING (read-only): a SAILS newest frame waits on this whole method - KEVX 2026-10-09 sat 5.5 s
			// here before its first decode - so split it: fetch (network or cached raw), cpuWait (queued for a RadarCpuWork
			// slot), cpu (decompress + cut, split further in extract.passes), write. Logged as fetch.passes.
			var clock = System.Diagnostics.Stopwatch.StartNew();
			var rawFile = RawCacheFileFor(site.Id, volumeTime);
			var haveRaw = File.Exists(rawFile);
			var how = haveRaw ? "raw" : "single";
			byte[] raw;
			if (haveRaw)
			{
				raw = await File.ReadAllBytesAsync(rawFile, ct);
			}
			else
			{
				// Every whole volume splits now (2026-12-06): the backfill's single streams ran 0.2-4.6 s for the same 7-20 MB,
				// and the slowest one set when the loop finished. The first-paint frame, fetched alone, takes the most streams.
				var parallel = await GetFullParallelAsync(volumeKey, ct, prioritized ? FirstPaintDownloadStreams : BackfillDownloadStreams);
				if (parallel is not null)
				{
					raw = parallel;
					how = "parallel";
				}
				else
				{
					using var response = await _http.GetAsync(BucketBase + volumeKey, HttpCompletionOption.ResponseHeadersRead, ct);
					response.EnsureSuccessStatusCode();
					raw = await ReadBodyAsync(response.Content, ct);
				}
			}
			var fetchMs = clock.ElapsedMilliseconds;

			long cpuMs = 0;
			var queuedAt = clock.ElapsedMilliseconds;
			var passes = await RadarCpuWork.Run(() =>
			{
				var work = System.Diagnostics.Stopwatch.StartNew();
				var result = TryExtractBasePasses(raw, site.Id, onlyPass);
				cpuMs = work.ElapsedMilliseconds;
				return result;
			}, ct, urgent: prioritized, wide: prioritized); // the SAILS first-paint decompress: every core (RadarCpuWork)
			var cpuWaitMs = clock.ElapsedMilliseconds - queuedAt - cpuMs;
			var writeAt = clock.ElapsedMilliseconds;
			// Important: Written by the pass's OWN number (its place in the plan), not its position in the list: a pass the volume lacks
			// must leave its number empty, not hand it to the next pass (KTLH 2026-10-10: #2 showed SAILS 2's scan).
			foreach (var p in passes)
			{
				var file = p.Pass == 1
					? CacheFileFor(site.Id, volumeTime)
					: PassCacheFileFor(site.Id, volumeTime, p.Pass, p.Time ?? volumeTime);
				if (!File.Exists(file)) await WriteCacheFileAsync(file, p.Data, ct);
				if (p.Pass > 1) RemoveStalePassFiles(site.Id, volumeTime, p.Pass, file);
			}
			MaybeSweepAfterWrite();
			if (!haveRaw && passes.Count > 0) await WriteRawAsync(rawFile, raw, ct);
			RadarDiagnostics.Log("svc", "fetch.passes", ("site", site.Id), ("key", volumeKey), ("urgent", prioritized),
				("how", how), ("mb", Math.Round(raw.Length / 1048576.0, 1)), ("fetchMs", fetchMs), ("cpuWaitMs", cpuWaitMs),
				("cpuMs", cpuMs), ("writeMs", clock.ElapsedMilliseconds - writeAt), ("totalMs", clock.ElapsedMilliseconds));
			// The volume's REAL pass count beats Message 5's plan (a plan the volume didn't scan - a VCP change, a restart, a
			// counting miss - would otherwise keep phantom frames that never arrive): the next frame list (NowCast's archive
			// refresh, the next PastCast load) uses it.
			// The highest pass it really has: frame keys run #1..#N, so a missing MIDDLE pass stays a (null) frame between the
			// real ones rather than the last real pass falling off the end.
			// Not from a one-pass cut (onlyPass): it holds only the pass it was asked for.
			if (passes.Count > 0 && onlyPass is null) _passCounts[volumeKey] = passes.Max(p => p.Pass);
		}

		// "KVNX_20260424_011707_p2_012455.V06" = pass 2 of the 01:17:07 volume, scanned at 01:24:55. The pass's own time
		// rides in the name, so a cache hit knows it without parsing the bytes; the volume stamp leads, so StampOf /
		// IsCachedInRange / PruneCache treat it as that volume's file.
		private string PassCacheFileFor(string siteId, DateTimeOffset volumeTime, int pass, DateTimeOffset passTime) =>
			Path.Combine(CacheDirectory, $"{siteId}_{volumeTime:yyyyMMdd_HHmmss}_p{pass}_{passTime.ToUniversalTime():HHmmss}.V06");

		// Another file for this volume's pass N (a different scan time in the name) was cut by the pre-2026-10-10 extractor,
		// which numbered passes by position - after a missed pass 1, "p2" held SAILS 2's scan. FindPassFile takes the first
		// match, so the stale one must go once the right one is written. Best effort.
		private void RemoveStalePassFiles(string siteId, DateTimeOffset volumeTime, int pass, string keep)
		{
			var stamp = volumeTime.ToUniversalTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
			try
			{
				foreach (var stale in Directory.EnumerateFiles(CacheDirectory, $"{siteId}_{stamp}_p{pass}_*.V06").ToList())
				{
					if (string.Equals(stale, keep, StringComparison.OrdinalIgnoreCase)) continue;
					try { File.Delete(stale); } catch { /* best effort */ }
					RadarDiagnostics.Log("svc", "extract", ("site", siteId), ("msg", $"removed mis-numbered {Path.GetFileName(stale)}"));
				}
			}
			catch (IOException) { }
		}

		private (string Path, DateTimeOffset Time)? FindPassFile(string siteId, DateTimeOffset volumeTime, int pass)
		{
			if (pass <= 1)
			{
				var baseFile = CacheFileFor(siteId, volumeTime); // pass 1 IS the volume's base tilt file
				return File.Exists(baseFile) ? (baseFile, volumeTime) : null;
			}
			var stamp = volumeTime.ToUniversalTime().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
			string? path;
			try
			{
				path = Directory.EnumerateFiles(CacheDirectory, $"{siteId}_{stamp}_p{pass}_*.V06").FirstOrDefault();
			}
			catch (IOException) { return null; }
			if (path is null) return null;
			var name = Path.GetFileNameWithoutExtension(path);
			if (!TimeSpan.TryParseExact(name[^6..], "hhmmss", CultureInfo.InvariantCulture, out var tod)) return (path, volumeTime);
			var t = new DateTimeOffset(volumeTime.UtcDateTime.Date, TimeSpan.Zero) + tod;
			return (path, t < volumeTime ? t.AddDays(1) : t); // a volume that crosses midnight
		}

		// -- Transient fetch failures ------------------------------------------------------------------------------
		// A replay pulls dozens of volumes at once; on a long run one connection WILL drop now and then. Retrying is safe:
		// every attempt starts from scratch and the cache write is atomic. A file that isn't there (404/403) is not retried.
		internal const int FetchAttempts = 3;

		internal static async Task<T> RetryTransientAsync<T>(Func<Task<T>> fetch, Action<Exception, int> onRetry,
			CancellationToken ct, Func<int, TimeSpan>? delay = null)
		{
			for (var attempt = 1; ; attempt++)
			{
				try
				{
					return await fetch();
				}
				catch (Exception ex) when (attempt < FetchAttempts && IsTransientFetchFailure(ex, ct))
				{
					onRetry(ex, attempt);
					await Task.Delay(delay?.Invoke(attempt) ?? TimeSpan.FromMilliseconds(500 * attempt), ct);
				}
			}
		}

		internal static bool IsTransientFetchFailure(Exception ex, CancellationToken ct)
		{
			if (ct.IsCancellationRequested) return false; // the load was cancelled - never fight it
			return ex switch
			{
				HttpRequestException { StatusCode: null } => true, // reset, refused, TLS or DNS: no response at all
				HttpRequestException { StatusCode: { } status } => (int)status >= 500
					|| status is System.Net.HttpStatusCode.RequestTimeout or System.Net.HttpStatusCode.TooManyRequests,
				TaskCanceledException { InnerException: TimeoutException } => true, // HttpClient's own timeout, not ours
				IOException => true, // the body stream dropped mid-read
				_ => false,
			};
		}

		// How many velocity tilts (base + higher) to feed the full-volume storm-motion VAD, and the angle
		// ceiling.
		// Important: THE CUTS ARE CHOSEN BY TARGET HEIGHT, NOT BY TAKING THE LOWEST N (see SelectVwpTargets). The
		// WebView merges every cut's ring points into ONE profile spanning 0-6 km, so what matters is that
		// the SET covers that column - not that the angles are small.
		// Important: The ceiling was 7.0 deg while selection took the lowest 8, which in VCP 212 topped out at 5.1 deg. A
		// 5.1 deg beam reaches the 5.5-6 km Bunkers shear head only at r = 60 km EXACTLY - the outer edge of the
		// VAD's legal fit window - so it yielded ~0 usable rings there and the profile reported 'noHead'.
		// 6.4 deg puts that same layer at r = 48-52 km, mid-window, with several rings. Hence 12 deg.
		private const int VwpMaxTilts = 8;
		private const float VwpMaxTiltDeg = 12.0f;

		// Heights (m above radar level) the merged VWP profile must cover, spanning the Bunkers layers: the
		// 0-500 m shear tail, the 0-6 km mean, and the 5.5-6 km shear head.
		private static readonly double[] VwpTargetHeightsM = { 250, 1250, 2250, 3250, 4250, 5750 };

		// Important: MUST MATCH radar-decode.js VAD_MIN_RANGE_M / VAD_MAX_RANGE_M - the window the VAD actually fits
		// rings in (docs/radar/02-vad-spec.md section 3.3). A cut is only useful for a target height if its beam
		// passes through that height INSIDE this window.
		private const double VwpFitMinRangeM = 10000;
		// Important: DELIBERATELY UNREFERENCED - kept as the record of the JS constant it must match, and because
		// VwpSelectMaxRangeM below is defined by stopping short of it (the "exactly 60 km" in its comment
		// is THIS number). Selection uses VwpSelectMaxRangeM; don't "clean up" this one.
		private const double VwpFitMaxRangeM = 60000;

		// Selection stops short of the fit window's outer edge so a chosen cut has real rings ABOVE the
		// target, not one marginal ring at maximum range. This is the whole fix: 5.1 deg "reaches" 5500 m at
		// exactly 60 km and is useless; requiring the target by 55 km picks 6.4 deg instead.
		private const double VwpSelectMaxRangeM = 55000;

		private const double EarthEffectiveRadiusM = 8494667.0;

		// How many of the VWP's higher-tilt extractions to run concurrently. Extracting each cut bzip2-decodes
		// the raw volume, so doing all ~7 SEQUENTIALLY was the SRV long pole (~16 s measured; the download is
		// only ~13 MB). These are CPU-bound, so keep it modest - it overlaps the JS dual-pol decode.
		private const int VwpExtractConcurrency = 4;

		/// <summary>Beam height (m above radar level) at slant range <paramref name="rangeM"/> and elevation
		/// <paramref name="elevationDeg"/>, under the 4/3-earth model. Mirrors radar-decode.js.</summary>
		private static double BeamHeightM(double rangeM, double elevationDeg)
			=> (rangeM * Math.Sin(elevationDeg * Math.PI / 180.0))
				+ (rangeM * rangeM / (2 * EarthEffectiveRadiusM));

		/// <summary>
		/// Picks the higher cuts to extract for the storm-motion VAD, so their beams TOGETHER sample the whole
		/// 0-6 km column inside the VAD's legal fit window.
		/// </summary>
		/// <remarks>
		/// Important: THIS REPLACED "take the lowest N cuts". Read before reverting. The WebView merges every cut's
		/// ring points into ONE profile (a per-cut Bunkers estimate is impossible under the fit window - the
		/// 0-500 m tail needs phi <= 2.83 deg and the 5.5-6 km head needs phi >= 5.06 deg), so the SET has to cover the
		/// column. Taking the lowest 8 gave 0.5-5.1 deg in VCP 212: eight cuts crowded into the bottom 5 km,
		/// none of which sampled the shear head anywhere useful, so the profile reported 'noHead' and storm
		/// motion fell back to a plain mean wind. Measured at KBGM and KBUF.
		///
		/// <para>Greedy by ascending target height: for each target not already covered by a chosen cut, take
		/// the LOWEST available angle whose beam passes through it inside the window - lowest because a
		/// shallower beam needs a smaller 1/cos phi correction and its rings are larger, so azimuthal coverage
		/// is better.</para>
		///
		/// <para>Important: A volume can lack tilts its VCP advertises (KTLX VCP 212 designs 17 cuts and has shipped
		/// 12). Selection is best-effort: an uncovered target is skipped, and the set is topped up with the
		/// next unused low angles so an odd VCP degrades to roughly the old behaviour instead of returning a
		/// near-empty set.</para>
		/// </remarks>
		internal static List<float> SelectVwpTargets(IReadOnlyList<float> availableAscending)
		{
			var budget = VwpMaxTilts - 1; // the base cut is already in the list
			var chosen = new List<float>();
			if (availableAscending.Count == 0)
			{
				return chosen;
			}

			var baseAngle = availableAscending[0];
			bool Covers(double angle, double target)
				=> BeamHeightM(VwpFitMinRangeM, angle) <= target
					&& BeamHeightM(VwpSelectMaxRangeM, angle) >= target;

			foreach (var target in VwpTargetHeightsM)
			{
				if (chosen.Count >= budget)
				{
					break;
				}

				// Already covered by the base cut or something we picked for a lower target?
				if (Covers(baseAngle, target) || chosen.Any(a => Covers(a, target)))
				{
					continue;
				}

				foreach (var angle in availableAscending)
				{
					if (angle <= baseAngle || angle > VwpMaxTiltDeg || chosen.Contains(angle))
					{
						continue;
					}

					if (Covers(angle, target))
					{
						chosen.Add(angle);
						break;
					}
				}
			}

			// Top up with the next unused low angles: more well-conditioned rings in the lower profile, and a
			// graceful floor when a volume simply doesn't carry the cuts its VCP advertises.
			foreach (var angle in availableAscending)
			{
				if (chosen.Count >= budget)
				{
					break;
				}

				if (angle > baseAngle && angle <= VwpMaxTiltDeg && !chosen.Contains(angle))
				{
					chosen.Add(angle);
				}
			}

			chosen.Sort();
			return chosen;
		}

		public async Task<IReadOnlyList<string>> EnsureVwpTiltsAsync(RadarSite site, string key, CancellationToken cancellationToken = default)
		{
			key = RadarFrameKey.VolumeKey(key); // the motion reference may be a rescan frame; the VAD wants its whole volume
			// One raw download up front (idempotent; skips .gz + already-present) so each tilt then extracts
			// LOCALLY - otherwise a higher tilt (not in the cheap base prefix) would force a full download each.
			// This raw is SRV's long pole, so pull it over parallel sub-range streams (GetFullParallelAsync)
			// instead of one throughput-limited S3 stream (docs/radar-loop-flow.md honest-gap #1). Identical
			// bytes -> the same full .raw the display tilt-switch path reads, so no correctness change; falls
			// back to the single-stream prefetch if ranges aren't honored / a sub-range fails.
			var isGz = key.EndsWith(".gz", StringComparison.Ordinal); // also read by the legacy branch below
			var swDownload = System.Diagnostics.Stopwatch.StartNew();
			try
			{
				var time = ParseVolumeTime(key);
				var rawFile = time is null ? null : RawCacheFileFor(site.Id, time.Value);
				if (!isGz && rawFile is not null && !File.Exists(rawFile))
				{
					var raw = await GetFullParallelAsync(key, cancellationToken);
					if (raw is not null)
					{
						await WriteRawAsync(rawFile, raw, cancellationToken);
					}
					else
					{
						await PrefetchRawVolumesAsync(site, new[] { key }, cancellationToken); // fall back to single-stream
					}
				}
				// else: .gz is range-unfriendly (EnsureCachedAsync(base) downloads it), or the raw is already cached.
			}
			catch (OperationCanceledException) { throw; }
			catch { /* best-effort; EnsureCachedAsync still works via its own download path */ }
			swDownload.Stop();

			// The base tilt carries the VCP elevation table (Tilts), so ensure it first and read the angles off it.
			var swExtract = System.Diagnostics.Stopwatch.StartNew();
			var baseVol = await EnsureCachedAsync(site, key, tiltAngle: null, cancellationToken: cancellationToken);
			if (baseVol is null)
			{
				return System.Array.Empty<string>();
			}

			var urls = new List<string> { baseVol.LocalUrl };

			// Important: LEGACY .gz NEEDS ITS OWN WHOLE-VOLUME FILE FOR THE VAD, AND THIS IS A REGRESSION FIX.
			// It used to be free: a legacy volume could not be tilt-extracted, so EnsureCachedAsync cached the
			// WHOLE multi-elevation volume as the base .V06, and decodeVwp read all ~17 cuts straight out of
			// that one buffer. Single-tilt extraction (TryExtractLowestTiltUncompressed, 2026-09-08) removed
			// that side effect - the base is now ONE cut - and PastCast storm motion silently died with it:
			// the merged profile topped out at ~700 m instead of 6 km, decodeVwp returned INSUFFICIENT, and per
			// the churn-free rule SRV fell back to rendering base velocity. Symptom: Velocity and SRV look
			// IDENTICAL in replay (measured: cuts=9 "63 deg@35kt Bunkers R" before, "INSUFFICIENT top=705" after).
			// NowCast was unaffected - modern volumes still extract several cuts, and live usually hits NVW.
			// Important: So fetch the whole volume ONCE PER LOOP for this path only, gunzipped, under its own name.
			// Important: It returns ONLY that url, not the base as well: decodeVwp iterates every cut in every buffer,
			// so passing both would feed the base cut twice.
			// Important: The higher-tilt extraction below still does not apply - TryExtractTiltsByAngles walks LDM
			// blocks, which an uncompressed AR2V does not have. Teaching the uncompressed walker to cut several
			// tilts (the deferred "legacy tilt selection") is what would let this drop back to ~8 MB a cut.
			if (isGz)
			{
				var whole = await EnsureLegacyWholeVolumeAsync(site, key, cancellationToken);
				return whole is not null ? new List<string> { whole } : urls;
			}

			var tilts = baseVol.Tilts;
			if (tilts is null || tilts.Count == 0)
			{
				return urls; // no elevation table -> base only (the WebView reads whatever cuts the buffer holds)
			}

			// The higher cuts to extract, chosen so the MERGED profile spans 0-6 km. See SelectVwpTargets.
			var sorted = tilts.Where(a => a > 0f).Distinct().OrderBy(a => a).ToList();
			var targets = SelectVwpTargets(sorted);

			// Extract the higher cuts in ONE decompression pass over the raw (TryExtractTiltsByAngles) rather
			// than a per-tilt EnsureCachedAsync that re-read + re-bzip2-decompressed the WHOLE volume for each
			// (O(N^2) over the same bytes - ~11 s for 8 tilts, SRV's long pole). The cut buffers are byte-
			// identical to the per-tilt path's, so the display tilt-switch reuses these cache files. Falls back
			// to the per-tilt path if the raw isn't on disk (a .gz is returned above; a failed prefetch), so
			// nothing regresses. URL order stays ascending-by-angle.
			if (targets.Count > 0)
			{
				var volTime = ParseVolumeTime(key);
				var rawFile2 = volTime is null ? null : RawCacheFileFor(site.Id, volTime.Value);
				var singlePassOk = false;
				if (rawFile2 is not null && File.Exists(rawFile2))
				{
					try
					{
						var rawBytes = await File.ReadAllBytesAsync(rawFile2, cancellationToken);
						var extracted = await RadarCpuWork.Run(
							() => TryExtractTiltsByAngles(rawBytes, site.Id, targets), cancellationToken);
						foreach (var angle in targets) // ascending-by-angle
						{
							if (!extracted.TryGetValue(angle, out var tiltBytes)) continue; // absent in this volume
							var cacheFile = CacheFileFor(site.Id, volTime!.Value, angle);
							if (!File.Exists(cacheFile))
							{
								await WriteCacheFileAsync(cacheFile, tiltBytes, cancellationToken);
							}
							urls.Add(LocalUrlFor(site.Id, volTime.Value, angle));
						}
						singlePassOk = true;
					}
					catch (OperationCanceledException) { throw; }
					catch (Exception ex)
					{
						RadarDiagnostics.Log("svc", "vwp.provision", ("site", site.Id), ("lvl", "warn"),
							("msg", $"single-pass extract failed, per-tilt fallback: {ex.Message}"));
					}
				}
				if (!singlePassOk)
				{
					await ExtractHigherTiltsPerTiltAsync(site, key, targets, urls, cancellationToken);
				}
			}
			swExtract.Stop();

			RadarDiagnostics.Log("svc", "vwp.provision", ("site", site.Id),
				("tilts", urls.Count), ("downloadMs", (int)swDownload.ElapsedMilliseconds),
				("extractMs", (int)swExtract.ElapsedMilliseconds));
			return urls;
		}

		// The original per-tilt higher-cut extraction - each a bounded-concurrent EnsureCachedAsync - retained
		// as EnsureVwpTiltsAsync's fallback for when the single-pass raw input isn't on disk. Appends the
		// extracted tilt URLs (ascending-by-angle) to <paramref name="urls"/>; a tilt the volume doesn't carry
		// extracts to null and is skipped.
		private async Task ExtractHigherTiltsPerTiltAsync(RadarSite site, string key, IReadOnlyList<float> targets, List<string> urls, CancellationToken cancellationToken)
		{
			var extracted = new string?[targets.Count];
			using var gate = new SemaphoreSlim(VwpExtractConcurrency);
			await Task.WhenAll(Enumerable.Range(0, targets.Count).Select(async idx =>
			{
				await gate.WaitAsync(cancellationToken);
				try
				{
					var v = await EnsureCachedAsync(site, key, tiltAngle: targets[idx], cancellationToken: cancellationToken);
					if (v is not null)
					{
						extracted[idx] = v.LocalUrl;
					}
				}
				finally
				{
					gate.Release();
				}
			}));
			foreach (var u in extracted)
			{
				if (u is not null)
				{
					urls.Add(u);
				}
			}
		}

		// Writes a prefetched raw volume atomically (temp + move), best-effort: it's a pure optimization,
		// so a full disk or a lost race just means the next tilt extract re-downloads.
		private static async Task WriteRawAsync(string rawFile, byte[] volume, CancellationToken ct)
		{
			try
			{
				await WriteCacheFileAsync(rawFile, volume, ct);
			}
			catch (OperationCanceledException) { throw; }
			catch { /* the raw cache is an optimization; failing to write it costs only a re-download */ }
		}

		/// <summary>
		/// Downloads each volume in full and retains it as a <c>.raw</c> cache entry, so that extracting
		/// any tilt later is a local decompress rather than a download. See the interface for the cost
		/// model and why this prefetches VOLUMES rather than tilts.
		/// </summary>
		public async Task PrefetchRawVolumesAsync(RadarSite site, IReadOnlyList<string> keys, CancellationToken cancellationToken = default)
		{
			var pending = keys.Select(RadarFrameKey.VolumeKey).Distinct(StringComparer.Ordinal) // frame keys -> one fetch per volume
				.Where(k => !k.EndsWith(".gz", StringComparison.Ordinal)).ToList();
			if (pending.Count == 0)
			{
				return;
			}

			using var gate = new SemaphoreSlim(RawPrefetchConcurrency);
			var sw = System.Diagnostics.Stopwatch.StartNew();
			var fetched = 0;
			var bytes = 0L;

			await Task.WhenAll(pending.Select(async key =>
			{
				var time = ParseVolumeTime(key);
				if (time is null)
				{
					return;
				}
				var rawFile = RawCacheFileFor(site.Id, time.Value);
				if (File.Exists(rawFile))
				{
					return; // already prefetched (or retained by an earlier full download)
				}

				await gate.WaitAsync(cancellationToken);
				try
				{
					byte[] raw;
					using (var response = await _http.GetAsync(BucketBase + key, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
					{
						response.EnsureSuccessStatusCode();
						raw = await ReadBodyAsync(response.Content, cancellationToken);
					}
					await WriteRawAsync(rawFile, raw, cancellationToken);
					Interlocked.Increment(ref fetched);
					Interlocked.Add(ref bytes, raw.LongLength);
				}
				catch (OperationCanceledException) { throw; }
				catch (Exception ex)
				{
					// Per-volume and non-fatal: a missed raw just means that frame's tilt switch downloads.
					_logger.LogWarning(ex, "{Site} raw prefetch {Key} failed", site.Id, key);
				}
				finally
				{
					gate.Release();
				}
			}));

			RadarDiagnostics.Log("svc", "tilt.prefetch", ("site", site.Id),
				("volumes", fetched), ("mb", bytes / (1024 * 1024)), ("ms", (int)sw.ElapsedMilliseconds));
		}

		// How many parallel sub-range streams to split the newest frame's prefix download into. A single S3
		// stream is throughput-limited + highly variable (measured 0.4-3.7 s for 5 MB); 4 streams aggregate
		// bandwidth and reliably finish ~0.8 s. Only the newest frame (fetched alone) uses this - the backfill
		// already has parallelism ACROSS its 6 concurrent frames, so per-frame splitting would over-subscribe.
		private const int PrefixParallelism = 4;

		// A backfill frame's prefix: 2 streams (see FetchAndCacheAsync). Up to 12 frames run at once, so 24 connections.
		private const int BackfillPrefixStreams = 2;

		// Downloads the leading <paramref name="count"/> bytes as PrefixParallelism concurrent sub-range GETs
		// and concatenates them, so first paint isn't hostage to one slow S3 stream. Falls back to the single
		// TryGetRangeAsync if any sub-range doesn't return partial content - e.g. a small object whose tail
		// sub-range starts past EOF (416), or a transient error - which handles small objects/partials cleanly.
		// (NEXRAD volumes are ~10-30 MB, so the 5 MB prefix's sub-ranges almost always all land inside.)
		private async Task<byte[]?> TryGetRangePrefixParallelAsync(string key, int count, CancellationToken ct, int streams = PrefixParallelism)
		{
			var per = (count + streams - 1) / streams;
			var parts = new byte[streams][];
			var ok = true;

			await Task.WhenAll(Enumerable.Range(0, streams).Select(async i =>
			{
				long from = (long)i * per;
				long to = Math.Min(from + per, count) - 1;
				if (from > to) { parts[i] = Array.Empty<byte>(); return; }
				var bytes = await GetSubRangeAsync(key, from, to, ct).ConfigureAwait(false);
				if (bytes is null) { ok = false; }
				else { parts[i] = bytes; }
			})).ConfigureAwait(false); // the 5 MB assembly below runs off the UI thread (see ReadBodyAsync's Important:)

			if (!ok)
			{
				return await TryGetRangeAsync(key, count, ct).ConfigureAwait(false); // single-stream handles the small-object / error case
			}

			var syncAt = RadarPerfCounters.BeginSync(); // perf.ui: the assembly copy, when it lands on the UI thread
			var total = 0;
			foreach (var p in parts) { total += p.Length; }
			var result = new byte[total];
			var offset = 0;
			foreach (var p in parts) { Buffer.BlockCopy(p, 0, result, offset, p.Length); offset += p.Length; }
			RadarPerfCounters.EndSync(syncAt);
			return result;
		}

		// How many parallel sub-range streams to split a WHOLE-OBJECT download into. TWO callers now: the VWP
		// raw, and the first-paint frame of a LEGACY (.gz) volume - which cannot use the 5 MB prefix path at
		// all, because a partial gzip stream is not decompressible, so it always pays for the whole ~43 MB.
		// The VWP raw is the biggest single download in the pipeline and SRV's long pole (docs/radar-loop-flow.md honest-gap #1):
		// the storm motion needs the whole volume's bottom tilts, and a single S3 stream is throughput-limited
		// + bimodal (measured 0.4-3.7 s for just 5 MB), so an ~86 MB single stream is the slow tail SRV waits
		// on. Splitting it aggregates bandwidth. Kept modest so it doesn't over-subscribe the link while it
		// OVERLAPS the archive backfill (Rule 4: the motion computes in parallel with the backfill) - the trio
		// (Ref/Vel) latency the console measures is the guardrail if this needs tuning.
		private const int FullDownloadStreams = 4;

		// A SAILS first-paint frame's whole volume (nothing else downloading yet) and a backfill volume's (several at
		// once, so fewer each). Measured 2026-12-06 before the split: KGSP's 19.7 MB first-paint volume took 2.96 s, half
		// of it an 8 MB opening read on one stream; a backfill KLVX volume 4.6 s on one stream.
		private const int FirstPaintDownloadStreams = 8, BackfillDownloadStreams = 3;

		// The opening read of a split download, which learns the object's size. Small, so the bulk goes over the parallel
		// streams; it was 8 MB (on one stream, before any other started).
		private const int SizeProbeBytes = 512 * 1024;

		// Downloads a full S3 object over FullDownloadStreams concurrent sub-range streams and concatenates
		// them - the multi-stream analogue of PrefetchRawVolumesAsync's single GET, for the one download big
		// enough to matter (the VWP raw). Probes the first chunk to learn the total size from Content-Range,
		// then fetches the remainder in parallel. Returns null (caller falls back to the single-stream path)
		// if ranges aren't honored or any sub-range fails; returns the whole object if the server sent 200.
		private async Task<byte[]?> GetFullParallelAsync(string key, CancellationToken ct, int streams = FullDownloadStreams)
		{
			// First chunk: the response teaches us the object's total length. It used to be 8 MB, "useful on its own
			// for the VWP caller", but nothing reads it before the whole object is assembled, so it only delayed the
			// parallel streams (2026-12-06). Important: For a LEGACY .gz caller these bytes are just compressed stream, so the
			// probe is purely a size query there too.
			const int probeBytes = SizeProbeBytes;
			long total;
			byte[] head;
			using (var req = new HttpRequestMessage(HttpMethod.Get, BucketBase + key))
			{
				req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, probeBytes - 1);
				using var timed = FirstPaintTrace.Request("size probe"); // log only
				using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
				timed?.Answered();
				if (resp.StatusCode == System.Net.HttpStatusCode.OK)
				{
					return await ReadBodyAsync(resp.Content, ct).ConfigureAwait(false); // range ignored -> this IS the whole object
				}
				if (resp.StatusCode != System.Net.HttpStatusCode.PartialContent)
				{
					return null; // ranges not honored -> let the caller fall back
				}
				total = resp.Content.Headers.ContentRange?.Length ?? 0;
				head = await ReadBodyAsync(resp.Content, ct).ConfigureAwait(false);
				timed?.Received(head.LongLength);
			}
			if (total <= 0 || head.LongLength >= total)
			{
				return head; // small object fully in the probe
			}

			var start = head.LongLength;
			var remaining = total - start;
			var per = (remaining + streams - 1) / streams;
			var parts = new byte[streams][];
			var ok = true;
			await Task.WhenAll(Enumerable.Range(0, streams).Select(async i =>
			{
				var from = start + (long)i * per;
				var to = Math.Min(from + per, total) - 1;
				if (from > to) { parts[i] = Array.Empty<byte>(); return; }
				var bytes = await GetSubRangeAsync(key, from, to, ct).ConfigureAwait(false);
				if (bytes is null) { ok = false; } else { parts[i] = bytes; }
			})).ConfigureAwait(false); // the whole-object assembly below runs off the UI thread (see ReadBodyAsync's Important:)
			if (!ok)
			{
				return null; // a sub-range failed -> single-stream fallback in the caller
			}

			var syncAt = RadarPerfCounters.BeginSync(); // perf.ui: the assembly copy, when it lands on the UI thread
			long size = head.LongLength;
			foreach (var p in parts) { size += p.Length; }
			var result = new byte[size];
			Buffer.BlockCopy(head, 0, result, 0, head.Length);
			var offset = head.Length;
			foreach (var p in parts) { Buffer.BlockCopy(p, 0, result, offset, p.Length); offset += p.Length; }
			RadarPerfCounters.EndSync(syncAt);
			return result;
		}

		// One sub-range GET: the bytes on 206 (Partial Content), null on anything else (416 past EOF, a 200
		// whole-object response, or an error) so the caller falls back to a clean single-stream fetch.
		private async Task<byte[]?> GetSubRangeAsync(string key, long from, long to, CancellationToken ct)
		{
			try
			{
				using var req = new HttpRequestMessage(HttpMethod.Get, BucketBase + key);
				req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(from, to);
				using var timed = FirstPaintTrace.Request("part"); // log only
				using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
				timed?.Answered();
				if (resp.StatusCode != System.Net.HttpStatusCode.PartialContent) return null;
				var bytes = await ReadBodyAsync(resp.Content, ct).ConfigureAwait(false);
				timed?.Received(bytes.LongLength);
				return bytes;
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch
			{
				return null;
			}
		}

		// GETs the first <paramref name="count"/> bytes of an S3 object via a Range request. Returns the
		// bytes (FEWER than count if the object is smaller - S3 then returns the whole object), or null
		// if the range request failed (server didn't honor it, network error) so the caller can fall back
		// to a full GET. 206 = partial (range honored); 200 = whole object (small file) - both usable.
		private async Task<byte[]?> TryGetRangeAsync(string key, int count, CancellationToken ct)
		{
			try
			{
				using var req = new HttpRequestMessage(HttpMethod.Get, BucketBase + key);
				req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, count - 1);
				using var timed = FirstPaintTrace.Request("start of file"); // log only
				using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
				timed?.Answered();
				if (resp.StatusCode != System.Net.HttpStatusCode.PartialContent &&
					resp.StatusCode != System.Net.HttpStatusCode.OK)
				{
					return null;
				}
				var bytes = await ReadBodyAsync(resp.Content, ct).ConfigureAwait(false);
				timed?.Received(bytes.LongLength);
				return bytes;
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch
			{
				return null; // fall back to a full GET
			}
		}

		// Safety cap on chunks decoded per live build. A plain volume is ~67 chunks, but a SAILS
		// precip VCP (extra 0.5 deg re-scans mid-volume) runs well past 90 - capping at 90 froze the
		// in-progress volume before its latest sweep's Doppler completed (the stuck partial-velocity
		// wedge). 160 covers a SAILS-heavy VCP 12/212/215 volume; decode stays cheap (incremental -
		// only NEW chunks are pulled/decompressed each poll).
		//
		// This cap is SAFE for tilt selection, and not by accident: chunks are taken in SEQUENCE order,
		// and the radar scans bottom-up, so the chunks this drops are always the END of the volume - the
		// HIGH tilts. Those are the ones we never serve live anyway (their best-case age has already
		// converged on the archive's). The low tilts a live loop offers are the earliest chunks and are
		// always inside the cap. If it ever needs raising, it's for SAILS, not for tilts.
		private const int LiveChunkCap = 160;

		// Live-frame build was the slowest radar op (~8-12 s) because each chunk was downloaded AND
		// bzip2-decoded serially - a fresh volume is dozens-to-hundreds of separate S3 GETs. They're
		// independent (order-independent: blocks are keyed by sequence), so overlap the round-trips +
		// the CPU-bound decode across this many workers, collapsing the build to network/decode-bound.
		private const int LiveDownloadConcurrency = 8;

		// Per-volume decoded-chunk cache so repeated polls of the same in-progress volume only
		// download + decompress the NEW chunks (bounds bandwidth to ~one volume's worth). Keyed
		// by site/volume; reset when the newest volume changes.
		private string? _liveVolKey;
		private byte[]? _liveHeader;
		// The actual per-radial ICAO of the current live volume, once resolved - a few radars write their
		// radials under a different callsign than the AWS key (the ROC test bed KCRI uses "NOK5"). Reset
		// with the volume; lets later polls tag chunk elevations with the right id from the start.
		private byte[]? _liveIcao;
		private readonly SortedDictionary<int, (byte[] block, int elev)> _liveBlocks = new();
		// The live volume's PLAN (Message 5, read once per volume) - regime-aware polling (docs/regime-aware-polling.md).
		private (int vcp, List<PlannedCut> cuts)? _livePlan;
		// The previous volume's start (one folder listing, once per live volume) - the volume length from the first poll.
		private DateTimeOffset? _livePrevStart;
		private bool _livePrevLooked;

		public LiveScanSchedule? LiveSchedule { get; private set; }

		// One-shot cache of the previous-volume fallback frame (used while the newest volume is
		// still mid-scan). That volume is finished and immutable, so we build it once and reuse it
		// across the repeated polls instead of re-downloading ~a volume's worth of chunks each time.
		private string? _fallbackKey;
		private RadarVolume? _fallbackVolume;

		public async Task<RadarVolume?> GetLiveFrameAsync(RadarSite site, float? tiltAngle = null, CancellationToken cancellationToken = default,
			IProgress<(int Done, int Total)>? progress = null)
		{
			try
			{
				var newest = await FindNewestChunkVolumeAsync(site.Id, cancellationToken);
				if (newest is null)
				{
					RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("msg", "no chunk volumes found"));
					return null;
				}

				var (vol, start) = newest.Value;
				RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("vol", vol),
					("startZ", start.ToUniversalTime().ToString("HH:mm:ss")),
					("ageMin", Math.Round((DateTimeOffset.UtcNow - start).TotalMinutes, 1)));

				// Build from the newest volume, accumulating its chunks across polls (it's the
				// growing in-progress one).
				var frame = await BuildLiveFrameAsync(site, vol, start, useCache: true, tiltAngle, cancellationToken, progress);
				if (frame is not null)
				{
					return frame;
				}

				// The newest volume has no usable single tilt yet - it's still mid-scan and hasn't
				// finished its first 0.5 deg sweep. That can be a minute or two on slow clear-air VCPs
				// (a volume is ~10 min), during which we'd otherwise return nothing and the mode +
				// live frame stay "awaiting". Fall back to the PREVIOUS volume, which IS finished:
				// its sweep is a bit older but usually still fresher than (or equal to) the archive
				// newest, and it surfaces the scan mode right away. That volume is immutable, so we
				// build it once and reuse it for the repeated polls until the newest catches up.
				if (int.TryParse(vol, out var n) && n > 1)
				{
					var prevVol = (n - 1).ToString(CultureInfo.InvariantCulture);
					var prevStart = await NewestVolumeStartAsync(site.Id, n - 1, cancellationToken);
					if (prevStart is { } ps)
					{
						// Keyed by TILT as well as volume: the same previous volume yields a different
						// frame per elevation, so without the tilt a switch would be served the previous
						// tilt's cached frame.
						var fbKey = $"{site.Id}/{prevVol}/{ps:yyyyMMddHHmmss}{TiltSuffix(tiltAngle)}";
						if (_fallbackKey == fbKey && _fallbackVolume is not null)
						{
							return _fallbackVolume;
						}
						RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("vol", vol),
							("msg", $"newest not ready -> fall back to finished vol={prevVol}"));
						var fb = await BuildLiveFrameAsync(site, prevVol, ps, useCache: false, tiltAngle, cancellationToken, progress);
						if (fb is not null)
						{
							_fallbackKey = fbKey;
							_fallbackVolume = fb;
						}
						return fb;
					}
				}
				return null;
			}
			// Only the CALLER's cancel rethrows - HttpClient's Timeout is a TaskCanceledException too, and it is a failure.
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				throw;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "{Site} live frame failed", site.Id);
				RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("error", ex.Message));
				return null;
			}
		}

		// Builds a single-tilt live frame from one chunk volume's latest complete sweep at tiltAngle
		// (null = the 0.5 deg base). When useCache, accumulates chunks across polls in the _liveVol* cache
		// (for the growing newest volume); otherwise it's a one-shot download into locals (for the
		// previous-volume fallback). Returns null if the volume has no S header chunk, or no complete
		// sweep at that tilt yet - normal early in a volume for a tilt the antenna hasn't reached.
		//
		// A higher tilt costs no extra network: the chunks for the whole in-progress volume are already
		// downloaded and decoded into _liveBlocks (that's the ~8-12 s build), so tilts 2-4 are extracted
		// from bytes we already hold.
		private async Task<RadarVolume?> BuildLiveFrameAsync(RadarSite site, string vol, DateTimeOffset start, bool useCache, float? tiltAngle, CancellationToken ct,
			IProgress<(int Done, int Total)>? progress = null)
		{
			// The folder can hold chunks from several volumes (it's reused as the number cycles), so
			// keep only the chunks of the target volume (matching start stamp).
			var landedByKey = useCache ? new Dictionary<string, DateTimeOffset>() : null;
			var chunks = (await ListChunkObjectsAsync(site.Id, vol, ct, landedByKey))
				.Where(c => ParseChunkStart(c.key) == start)
				.ToList();
			if (chunks.Count == 0 || !chunks.Any(c => c.kind == 'S'))
			{
				RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("vol", vol),
					("msg", $"no S chunk ({chunks.Count} chunks) -> can't decode"));
				return null; // no header chunk (older volume, partially expired) -> can't decode
			}
			chunks.Sort((a, b) => a.seq.CompareTo(b.seq));

			// The newest (in-progress) volume reuses the cross-poll cache; the fallback uses locals.
			SortedDictionary<int, (byte[] block, int elev)> blocks;
			byte[]? header;
			if (useCache)
			{
				// Switch volumes -> drop the cache and start accumulating the new one. Keyed by
				// start too, since the same folder number is reused across cycles.
				var cacheKey = $"{site.Id}/{vol}/{start:yyyyMMddHHmmss}";
				if (_liveVolKey != cacheKey)
				{
					_liveVolKey = cacheKey;
					_liveHeader = null;
					_liveIcao = null;
					_liveBlocks.Clear();
					_livePlan = null;
					_livePrevStart = null;
					_livePrevLooked = false;
				}
				blocks = _liveBlocks;
				header = _liveHeader;
			}
			else
			{
				blocks = new SortedDictionary<int, (byte[] block, int elev)>();
				header = null;
			}

			// Download + decompress only chunks we don't already have. Each chunk is one LDM
			// record: S = [24-byte header][control word][BZh...], I/E = [control word][BZh...].
			var siteIcao = System.Text.Encoding.ASCII.GetBytes(site.Id);
			// Reuse the resolved data ICAO across polls of the same live volume (the newest-volume path);
			// the fallback (previous finished volume) resolves fresh below. See _liveIcao.
			var icao = (useCache ? _liveIcao : null) ?? siteIcao;

			// Pick the missing chunks to pull this pass, in sequence order, bounded by the cap (the
			// cross-poll cache in `blocks` already holds prior polls' chunks). These are independent,
			// so we fetch + decode them in PARALLEL below instead of one HTTP round-trip at a time.
			var toFetch = new List<(string key, int seq, char kind)>();
			for (int i = 0; i < chunks.Count && blocks.Count + toFetch.Count < LiveChunkCap; i++)
			{
				if (!blocks.ContainsKey(chunks[i].seq)) toFetch.Add(chunks[i]);
			}

			// Fetch + bzip2-decode in parallel (bounded). Results land in a thread-safe bag and the
			// S chunk's 24-byte header is captured; the SortedDictionary `blocks` is NOT thread-safe,
			// so all mutation of it happens AFTER the parallel batch, back on this thread.
			var results = new ConcurrentBag<(int seq, byte[] block, int elev)>();
			byte[]? parsedHeader = null;
			var headerVanished = false;
			// Chunks done of this pass's chunks - the bar's activity slot draws it as the poll's download line.
			var fetched = 0;
			progress?.Report((0, toFetch.Count));
			await Parallel.ForEachAsync(toFetch,
				new ParallelOptions { MaxDegreeOfParallelism = LiveDownloadConcurrency, CancellationToken = ct },
				async (c, token) =>
				{
					byte[] bytes;
					using (var resp = await _http.GetAsync(ChunksBase + c.key, HttpCompletionOption.ResponseHeadersRead, token))
					{
						if (!resp.IsSuccessStatusCode)
						{
							if (c.kind == 'S') headerVanished = true; // header chunk gone -> bail after the batch
							return; // a later chunk expired; use what we have
						}
						bytes = await ReadBodyAsync(resp.Content, token);
					}

					var isS = c.kind == 'S';
					if (isS && bytes.Length >= 24) parsedHeader = bytes[..24]; // single S chunk -> no race

					progress?.Report((Interlocked.Increment(ref fetched), toFetch.Count));
					var block = DecompressChunk(bytes, isS);
					if (block is null) return;
					results.Add((c.seq, block, ElevationOf(block, icao)));
				});

			// Header vanished mid-read and we have no cached one -> can't decode (matches the old bail).
			if (headerVanished && header is null && parsedHeader is null) return null;

			// Merge the parallel results into the (possibly shared) block map on this thread.
			foreach (var r in results) blocks[r.seq] = (r.block, r.elev);
			var added = results.Count;
			if (parsedHeader is not null)
			{
				header = parsedHeader;
				if (useCache) _liveHeader = header;
			}

			if (header is null)
			{
				RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("vol", vol),
					("msg", "header chunk missing -> can't decode"));
				return null;
			}

			// Resolve the real per-radial ICAO once. If the site id isn't present in a radial block, the
			// radar writes under a different callsign (KCRI -> "NOK5"); ElevationOf/SelectLatestSweep key on
			// it, so without this every block reads elev 0 and no cut is found (the "refl=False vel=False"
			// live fallback that leaves KCRI stuck ~10-13 min behind on archive frames). Detect it, cache it
			// for later polls, and recompute the blocks' elevations (they were tagged with the site id at
			// decode time). Normal sites contain the site id, so this never runs.
			if (icao.AsSpan().SequenceEqual(siteIcao))
			{
				foreach (var b in blocks.Values)
				{
					if (!HasMoment(b.block, Dref)) continue;
					if (IndexOf(b.block, siteIcao) < 0 && TryDetectIcao(b.block, out var real))
					{
						icao = real;
						if (useCache) _liveIcao = real;
						foreach (var k in blocks.Keys.ToList())
						{
							blocks[k] = (blocks[k].block, ElevationOf(blocks[k].block, icao));
						}
						RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("vol", vol),
							("msg", $"data ICAO differs: using '{System.Text.Encoding.ASCII.GetString(real)}'"));
					}
					break; // probed one radial block - resolved (or the site id is genuinely present)
				}
			}

			var ordered = blocks.Values.ToList();
			if (useCache)
			{
				// The newest volume's progress, for regime-aware polling: its plan (Message 5 rides the S chunk) + the
				// highest cut its chunks reach + whether its end chunk is in. Published even when no sweep is complete
				// yet - that's exactly when the poll needs to know how long to wait.
				if (_livePlan is null && ScanPlan.TryRead(ordered, out var planVcp, out var planCuts)) _livePlan = (planVcp, planCuts);
				if (!_livePrevLooked && int.TryParse(vol, out var volNum) && volNum > 1)
				{
					_livePrevLooked = true; // once per volume, success or not - best effort, never fails the build
					try
					{
						if (await NewestVolumeStartAsync(site.Id, volNum - 1, ct) is { } prev && prev < start) _livePrevStart = prev;
					}
					catch (OperationCanceledException) { throw; }
					catch { /* no length this volume: the planner learns it at the next volume change */ }
				}
				if (_livePlan is { } p)
				{
					// When each cut's LAST chunk landed in the bucket (S3 LastModified, keyed by the cut's elevation number) -
					// the timing log's ground truth for "when was this frame really there to fetch".
					var landed = new Dictionary<int, DateTimeOffset>();
					foreach (var c in chunks)
					{
						if (blocks.TryGetValue(c.seq, out var b) && b.elev > 0 && landedByKey!.TryGetValue(c.key, out var at)
							&& (!landed.TryGetValue(b.elev, out var seen) || at > seen))
						{
							landed[b.elev] = at;
						}
					}
					LiveSchedule = new LiveScanSchedule(site.Id, start, p.vcp, p.cuts,
						ordered.Count == 0 ? 0 : ordered.Max(b => b.elev), chunks.Any(c => c.kind == 'E'), _livePrevStart, landed);
				}
			}
			var hdr = header;
			var sel = await RadarCpuWork.Run(() => SelectLatestSweep(hdr, ordered, icao, tiltAngle), ct, urgent: true); // the live frame: visibly waited on
			if (!sel.complete || sel.data is null || !sel.velComplete)
			{
				RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("vol", vol),
					("msg", $"no complete sweep yet at {(tiltAngle is { } ta ? $"{ta:0.00}°" : "base")} " +
						$"(refl={sel.complete} vel={sel.velComplete}, {blocks.Count} chunks, +{added}) -> fall back"));
				return null;
			}

			// Trust the parsed radial time only if it's plausibly within this volume's life
			// (>= volume start, <= now); otherwise fall back to the volume-start timestamp so
			// a bad parse can never produce a bogus age.
			var nowUtc = DateTimeOffset.UtcNow;
			var ts = sel.dataTime is { } dt && dt >= start.AddMinutes(-2) && dt <= nowUtc.AddMinutes(2)
				? dt
				: start;
			var cacheFile = LiveCacheFileFor(site.Id, ts, tiltAngle);
			if (!File.Exists(cacheFile))
			{
				await WriteCacheFileAsync(cacheFile, sel.data, ct);
			}
			PruneLiveCache(site.Id, cacheFile);

			var mode = DescribeMode(sel.vcp, sel.sweeps, SailsExisted(ReadRdaBuildFromExtractedTilt(sel.data), ts),
				ReadMrleTiltsFromExtractedTilt(sel.data));
			var tilts = ReadElevationAnglesFromExtractedTilt(sel.data);
			RadarDiagnostics.Log("svc", "live", ("site", site.Id), ("vol", vol),
				("builtZ", ts.ToUniversalTime().ToString("HH:mm:ss")),
				("ageMin", Math.Round((DateTimeOffset.UtcNow - ts).TotalMinutes, 1)),
				("mode", mode),
				("msg", $"BUILT latest {(tiltAngle is { } tb ? $"{tb:0.00}°" : "0.5°")} sweep ({blocks.Count} chunks)"));
			return Noted(new RadarVolume(LiveUrlFor(site.Id, ts, tiltAngle), site, ts, mode, tilts, tiltAngle), sel.vcp);
		}

		// Decompresses one chunk's single LDM record. S chunks carry the 24-byte volume header +
		// a 4-byte control word before the bzip2 stream; I/E chunks just the control word.
		// Important: A volume FILE's first bytes have the S-chunk layout too, which is how ArchiveVolumeLister reads a
		// VCP from an 8 KB range prefix - both callers must keep meaning the same bytes.
		internal static byte[]? DecompressChunk(byte[] chunk, bool isS)
		{
			var offset = isS ? 28 : 4;
			if (chunk.Length <= offset)
			{
				return null;
			}
			try
			{
				return Bzip2Records.Decompress(chunk, offset, chunk.Length - offset); // reuses its tables: see Bzip2Records
			}
			catch
			{
				return null; // a partial/truncated trailing chunk of an in-progress volume
			}
		}


		// Finds the newest volume folder in the chunks bucket for a site, returning its number
		// and start time. Volume numbers cycle 1..999 and wrap, AND stale orphans span the whole
		// 1..999 range (each site sits at a different point in its cycle), so the number tells us
		// nothing reliable about recency - the newest can be anywhere (e.g. KVNX=383, KFDR=240).
		// A full key scan to read every timestamp costs ~40 list requests, so instead we exploit
		// structure: present numbers form a few contiguous RUNS separated by gaps, and the newest
		// volume always ends one run. We collect the ends of the substantial runs (plus the run
		// holding the lowest number, to catch a freshly-wrapped run starting at 1) and peek just
		// those few timestamps - typically 2-3 requests - taking the latest.
		private async Task<(string vol, DateTimeOffset start)?> FindNewestChunkVolumeAsync(string siteId, CancellationToken ct)
		{
			var folders = await ListChunkVolumeFoldersAsync(siteId, ct);
			var nums = folders
				.Select(f => int.TryParse(f, out var n) ? n : -1)
				.Where(n => n >= 0)
				.Distinct()
				.OrderBy(n => n)
				.ToList();
			if (nums.Count == 0)
			{
				return null;
			}

			// Split the present numbers into contiguous runs.
			var runs = new List<(int lo, int hi)>();
			var runStart = nums[0];
			for (var i = 1; i <= nums.Count; i++)
			{
				if (i == nums.Count || nums[i] != nums[i - 1] + 1)
				{
					runs.Add((runStart, nums[i - 1]));
					if (i < nums.Count)
					{
						runStart = nums[i];
					}
				}
			}

			// Peek a folder's NEWEST volume start (memoized within this call), so the binary
			// search doesn't re-list folders.
			var peeked = new Dictionary<int, DateTimeOffset?>();
			async Task<DateTimeOffset?> Ts(int num)
			{
				if (!peeked.TryGetValue(num, out var v))
				{
					v = await NewestVolumeStartAsync(siteId, num, ct);
					peeked[num] = v;
				}
				return v;
			}

			const int minRunForCandidate = 5;
			(string vol, DateTimeOffset start)? best = null;
			void Consider(int num, DateTimeOffset? ts)
			{
				if (ts is { } t && (best is null || t > best.Value.start))
				{
					best = (num.ToString(CultureInfo.InvariantCulture), t);
				}
			}

			foreach (var (lo, hi) in runs)
			{
				ct.ThrowIfCancellationRequested();
				if (hi - lo + 1 < minRunForCandidate && lo != nums[0])
				{
					continue; // skip tiny orphan runs (but keep the run holding the lowest number)
				}

				var tsLo = await Ts(lo);
				var tsHi = await Ts(hi);
				if (tsLo is null) { Consider(hi, tsHi); continue; }
				if (tsHi is null) { Consider(lo, tsLo); continue; }

				if (tsLo.Value <= tsHi.Value)
				{
					Consider(hi, tsHi); // monotonic in time: newest at the run's numeric end
				}
				else
				{
					// The run is contiguous in NUMBER but wraps in TIME - folders are reused, and
					// retention drops the oldest, so the current cycle's (newest) data sits at the
					// LOW end and the previous cycle's leftovers at the high end. The newest is the
					// peak: the largest number whose newest start is still >= the low end's. Binary
					// search (rotated-array max), ~log(n) peeks.
					var target = tsLo.Value;
					int l = lo, r = hi, ans = lo;
					var ansTs = tsLo.Value;
					while (l <= r)
					{
						ct.ThrowIfCancellationRequested();
						var mid = l + (r - l) / 2;
						var tm = await Ts(mid);
						if (tm is { } t && t >= target) { ans = mid; ansTs = t; l = mid + 1; }
						else { r = mid - 1; }
					}
					Consider(ans, ansTs);
				}
			}
			return best;
		}

		// Lists the volume "folders" (CommonPrefixes) under <siteId>/ in the chunks bucket.
		private async Task<List<string>> ListChunkVolumeFoldersAsync(string siteId, CancellationToken ct)
		{
			var prefix = $"{siteId}/";
			var result = new List<string>();
			string? continuation = null;

			do
			{
				var url = $"{ChunksBase}?list-type=2&delimiter=%2F&prefix={Uri.EscapeDataString(prefix)}&max-keys=1000";
				if (continuation is not null)
				{
					url += $"&continuation-token={Uri.EscapeDataString(continuation)}";
				}

				var xml = await _http.GetStringAsync(url, ct);
				var doc = XDocument.Parse(xml);
				foreach (var cp in doc.Descendants(S3 + "CommonPrefixes"))
				{
					var p = cp.Element(S3 + "Prefix")?.Value; // e.g. "KTLX/933/"
					var parts = p?.TrimEnd('/').Split('/');
					if (parts is { Length: 2 })
					{
						result.Add(parts[1]);
					}
				}

				continuation = doc.Root?.Element(S3 + "IsTruncated")?.Value == "true"
					? doc.Root?.Element(S3 + "NextContinuationToken")?.Value
					: null;
			}
			while (continuation is not null);

			return result;
		}

		// The NEWEST volume start time in a folder. A folder is reused as the volume number cycles,
		// so it can hold chunks from several volumes (each with its own start stamp); we want the
		// most recent, which is the max chunk timestamp (NOT the lexically-first/oldest key).
		private async Task<DateTimeOffset?> NewestVolumeStartAsync(string siteId, int vol, CancellationToken ct)
		{
			var url = $"{ChunksBase}?list-type=2&max-keys=1000&prefix={Uri.EscapeDataString($"{siteId}/{vol}/")}";
			var xml = await _http.GetStringAsync(url, ct);
			DateTimeOffset? max = null;
			foreach (var keyEl in XDocument.Parse(xml).Descendants(S3 + "Key"))
			{
				if (ParseChunkStart(keyEl.Value) is { } t && (max is null || t > max))
				{
					max = t;
				}
			}
			return max;
		}

		// Lists all chunks in a volume folder as (key, seq, kind), e.g. (..., 2, 'I'). `modifiedByKey` (optional) also gets
		// each chunk's S3 LastModified = when it LANDED in the bucket - the live-poll timing log's ground truth.
		private async Task<List<(string key, int seq, char kind)>> ListChunkObjectsAsync(string siteId, string vol, CancellationToken ct,
			Dictionary<string, DateTimeOffset>? modifiedByKey = null)
		{
			var prefix = $"{siteId}/{vol}/";
			var list = new List<(string, int, char)>();
			string? continuation = null;

			do
			{
				var url = $"{ChunksBase}?list-type=2&prefix={Uri.EscapeDataString(prefix)}&max-keys=1000";
				if (continuation is not null)
				{
					url += $"&continuation-token={Uri.EscapeDataString(continuation)}";
				}

				var xml = await _http.GetStringAsync(url, ct);
				var doc = XDocument.Parse(xml);
				foreach (var keyEl in doc.Descendants(S3 + "Key"))
				{
					if (ParseChunkSeqKind(keyEl.Value) is { } pk)
					{
						list.Add((keyEl.Value, pk.seq, pk.kind));
						if (modifiedByKey is not null && keyEl.Parent?.Element(S3 + "LastModified")?.Value is { } lm
							&& DateTimeOffset.TryParse(lm, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var landed))
						{
							modifiedByKey[keyEl.Value] = landed;
						}
					}
				}

				continuation = doc.Root?.Element(S3 + "IsTruncated")?.Value == "true"
					? doc.Root?.Element(S3 + "NextContinuationToken")?.Value
					: null;
			}
			while (continuation is not null);

			return list;
		}

		// Chunk key tail is "<yyyyMMdd>-<HHmmss>-<seq>-<S|I|E>", e.g. "20260614-235853-001-S".
		private static DateTimeOffset? ParseChunkStart(string key)
		{
			var name = key.Substring(key.LastIndexOf('/') + 1);
			if (name.Length < 15)
			{
				return null;
			}

			return DateTimeOffset.TryParseExact(
				name.Substring(0, 15), "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t)
				? t
				: null;
		}

		private static (int seq, char kind)? ParseChunkSeqKind(string key)
		{
			var name = key.Substring(key.LastIndexOf('/') + 1);
			var parts = name.Split('-');
			if (parts.Length < 4 || !int.TryParse(parts[2], out var seq) || parts[3].Length == 0)
			{
				return null;
			}

			return (seq, parts[3][0]);
		}

		// Cache-name suffix identifying which TILT a buffer holds: "_e024" = 2.4 deg. The BASE tilt gets no
		// suffix, so its filename/URL are byte-identical to what shipped before tilt selection existed -
		// existing caches stay valid and the default view's paths are untouched. Tenths of a degree is
		// exact for the designed VCP angles (0.5, 0.9, 1.3, 1.8, 2.4, ...) and distinguishes every tilt in
		// every WSR-88D VCP.
		private static string TiltSuffix(float? tiltAngle) =>
			tiltAngle is null ? string.Empty : $"_e{(int)Math.Round(tiltAngle.Value * 10):000}";

		private string CacheFileFor(string siteId, DateTimeOffset time, float? tiltAngle = null) =>
			Path.Combine(CacheDirectory, $"{siteId}_{time:yyyyMMdd_HHmmss}{TiltSuffix(tiltAngle)}.V06");

		private static string LocalUrlFor(string siteId, DateTimeOffset time, float? tiltAngle = null) =>
			$"https://{CacheHostName}/{siteId}_{time:yyyyMMdd_HHmmss}{TiltSuffix(tiltAngle)}.V06";

		// The prefetched RAW (still-compressed, all-tilts) volume. Its ".raw" extension keeps it out of
		// the "*.V06" globs that enumerate renderable tilts - the WebView must never fetch one (it holds
		// every tilt and isn't what the decoder expects), and the tilt prune must not treat it as a tilt.
		// It exists so that extracting a NEW tilt is a local decompress instead of a re-download: one
		// volume download contains every tilt, so this is the whole prefetch (see PrefetchRawVolumesAsync).
		private string RawCacheFileFor(string siteId, DateTimeOffset time) =>
			Path.Combine(CacheDirectory, $"{siteId}_{time:yyyyMMdd_HHmmss}.raw");

		// The whole, GUNZIPPED legacy volume kept for the VAD alone (see EnsureVwpTiltsAsync's .gz branch).
		// Important: It cannot be the ".raw" above - that one is defined as still-COMPRESSED and is deliberately kept
		// out of anything the WebView fetches. This file is the opposite: it is exactly what the decoder
		// expects (an uncompressed AR2V, all cuts), which is what the legacy base .V06 used to be, so it is
		// named ".V06" and served over the same host.
		// Important: The "_vwp" suffix keeps it out of the one glob that enumerates cache files by shape
		// (`{site}_live_*.V06`), and StampOf still parses its timestamp, so PruneCache groups it with the rest
		// of that volume and the startup/periodic sweeps count and reclaim it like any other volume file.
		private string VwpWholeCacheFileFor(string siteId, DateTimeOffset time) =>
			Path.Combine(CacheDirectory, $"{siteId}_{time:yyyyMMdd_HHmmss}_vwp.V06");

		private static string VwpWholeLocalUrlFor(string siteId, DateTimeOffset time) =>
			$"https://{CacheHostName}/{siteId}_{time:yyyyMMdd_HHmmss}_vwp.V06";

		/// <summary>
		/// Ensures the whole, gunzipped legacy volume is cached for the VAD, and returns its URL (null if it
		/// could not be produced - the caller then falls back to the single-tilt base, i.e. today's broken
		/// behaviour rather than a crash).
		/// </summary>
		/// <remarks>
		/// Important: ONCE PER LOOP, not per frame: only the storm-motion REFERENCE volume comes through here
		/// (RadarViewModel keys it off <c>_loadedKeys[^1]</c>), so a replay pays one ~43 MB file, not 26.
        /// That is the whole reason this is a separate method rather than something EnsureCachedAsync does.
		/// </remarks>
		private async Task<string?> EnsureLegacyWholeVolumeAsync(RadarSite site, string key, CancellationToken ct)
		{
			var time = ParseVolumeTime(key);
			if (time is null)
			{
				return null;
			}

			var file = VwpWholeCacheFileFor(site.Id, time.Value);
			var url = VwpWholeLocalUrlFor(site.Id, time.Value);
			if (File.Exists(file))
			{
				return url;
			}

			try
			{
				// Parallel sub-ranges first (this is a ~43 MB object and the VAD is SRV's long pole), single
				// stream if ranges aren't honoured - the same two-step every other whole-object fetch uses.
				var raw = await GetFullParallelAsync(key, ct);
				if (raw is null)
				{
					using var response = await _http.GetAsync(BucketBase + key, HttpCompletionOption.ResponseHeadersRead, ct);
					response.EnsureSuccessStatusCode();
					raw = await ReadBodyAsync(response.Content, ct);
				}

				var data = await RadarCpuWork.Run(() => Gunzip(raw), ct); // off the caller's thread: ~43 MB out
				await WriteCacheFileAsync(file, data, ct);

				RadarDiagnostics.Log("svc", "vwp.provision", ("site", site.Id), ("path", "legacy-whole"),
					("bytes", data.LongLength), ("msg", "gunzipped whole volume cached for the VAD"));
				return url;
			}
			catch (OperationCanceledException)
			{
				throw;
			}
			catch (Exception ex)
			{
				_logger.LogWarning(ex, "{Site} legacy whole-volume fetch for the VAD failed", site.Id);
				return null;
			}
		}

		// The "yyyyMMdd_HHmmss" stamp embedded in a cache filename, or null if it doesn't parse. Used by
		// the prune to group a volume's files (base tilt + every extracted tilt + the raw) under ONE
		// timestamp, so the keep-set can be per-volume rather than per-file.
		private static string? StampOf(string path, string siteId)
		{
			var name = Path.GetFileNameWithoutExtension(path);
			const int stampLength = 15; // yyyyMMdd_HHmmss
			var start = siteId.Length + 1;
			return name.Length >= start + stampLength && name.StartsWith(siteId, StringComparison.OrdinalIgnoreCase)
				? name.Substring(start, stampLength)
				: null;
		}

		// Live (chunks) frames get a "_live_" infix so they're served from the same host but
		// never confused with archive loop frames (and skipped by the archive prune below).
		private string LiveCacheFileFor(string siteId, DateTimeOffset time, float? tiltAngle = null) =>
			Path.Combine(CacheDirectory, $"{siteId}_live_{time:yyyyMMdd_HHmmss}{TiltSuffix(tiltAngle)}.V06");

		private static string LiveUrlFor(string siteId, DateTimeOffset time, float? tiltAngle = null) =>
			$"https://{CacheHostName}/{siteId}_live_{time:yyyyMMdd_HHmmss}{TiltSuffix(tiltAngle)}.V06";

		// Deletes this site's cached volumes that aren't in the current keep-set, so the loop cache
		// doesn't grow without bound. Live frames are pruned separately (PruneLiveCache) and excluded.
		//
		// The keep-set is per-VOLUME (by the timestamp embedded in the key), NOT per-file: one volume now
		// owns several files - the base tilt, any extracted higher tilts ("_e024"), and the prefetched
		// ".raw" - which all live or die together. Matching whole filenames (as this did before tilts)
		// would have kept only the base tilt and deleted every extracted tilt on the very next refresh.
		private void PruneCache(string siteId, IReadOnlyList<string> keepKeys)
		{
			try
			{
				var keep = new HashSet<string>(
					keepKeys.Select(k => ParseVolumeTime(k))
						.Where(t => t is not null)
						.Select(t => t!.Value.ToString("yyyyMMdd_HHmmss")),
					StringComparer.OrdinalIgnoreCase);

				foreach (var file in Directory.EnumerateFiles(CacheDirectory, $"{siteId}_*")
					.Where(f => f.EndsWith(".V06", StringComparison.OrdinalIgnoreCase)
						|| f.EndsWith(".raw", StringComparison.OrdinalIgnoreCase)))
				{
					if (file.Contains("_live_", StringComparison.OrdinalIgnoreCase))
					{
						continue; // owned by PruneLiveCache
					}
					var stamp = StampOf(file, siteId);
					if (stamp is null || !keep.Contains(stamp))
					{
						try { File.Delete(file); } catch { /* best effort */ }
					}
				}
			}
			catch
			{
				// Pruning is an optimization; failing to prune is non-fatal.
			}
		}

		// How many live files a site keeps. Important: Not just the newest: NowCast HOLDS earlier live scans as frames (RadarLoopEngine
		// TryHoldLiveSlot, at most 8) until the archive fold-in re-points them at archive files, and a held frame's page
		// re-reads its file for any later build (dual-pol, a product switch). The files of every tilt share this count, so it
		// covers the base tilt (newest + 8 held) and the three other live tilts the panes can show (RadarTiltLoader keeps 12
		// of each): a pane's extra tilt must never push out a file the loop still needs.
		internal const int LiveFilesKept = 48;

		// Keeps the newest LiveFilesKept live frames for a site, and always `keepFile` (best effort). The names share the
		// `{site}_live_` prefix and then the scan stamp, so name order is time order.
		private void PruneLiveCache(string siteId, string keepFile)
		{
			try
			{
				var stale = Directory.EnumerateFiles(CacheDirectory, $"{siteId}_live_*.V06")
					.OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
					.Skip(LiveFilesKept);
				foreach (var file in stale.ToList())
				{
					if (!string.Equals(file, keepFile, StringComparison.OrdinalIgnoreCase))
					{
						try { File.Delete(file); } catch { /* best effort */ }
					}
				}
			}
			catch
			{
				// Non-fatal.
			}
		}

		// Bounds the ENTIRE cache folder at startup, independent of which site is loaded - the counterpart
		// to the per-site PruneCache, which only trims the active site (so idle sites' volumes otherwise
		// accumulate forever). Best-effort + off the ctor thread: a failure here must never affect startup
		// or radar loading. Tune via CacheMaxAge / DiagnosticsMaxAge / DiagnosticsMaxBytes (top of class) + the user-facing size
		// cap AppSettings.RadarCacheMaxGb (read through SizeCapBytes).
		// Important: THE SIZE CAP USED TO BE ENFORCED ONLY AT LAUNCH, so a long session blew straight past the user's
		// RadarCacheMaxGb and stayed there until the next restart (measured 2026-09-08: 6.3 GB against a 5 GB
		// setting). PruneCache only ever trims the ONE site being loaded, so every other site you visit
		// accumulates. This re-runs the whole-folder sweep during the session, driven by cache WRITES rather
		// than a timer: the folder only grows when we write to it, so an idle app does nothing at all.
		// Important: Mid-session sweeps PROTECT recently-written volumes (see SweepVolumeCache's parameter) - the
		// startup one does not need to, because nothing is loaded yet.
		private const int SweepIntervalMinutes = 10;
		private static readonly TimeSpan SweepProtectWindow = TimeSpan.FromMinutes(30);
		private long _lastSweepTicks = DateTime.UtcNow.Ticks;

		private void MaybeSweepAfterWrite()
		{
			var now = DateTime.UtcNow;
			var last = new DateTime(Interlocked.Read(ref _lastSweepTicks), DateTimeKind.Utc);
			if (now - last < TimeSpan.FromMinutes(SweepIntervalMinutes))
			{
				return;
			}
			// Claim the slot before starting, so concurrent backfill writes can't launch several sweeps.
			Interlocked.Exchange(ref _lastSweepTicks, now.Ticks);
			_ = Task.Run(() =>
			{
				try { SweepVolumeCache(SizeCapBytes, SweepProtectWindow); }
				catch (Exception ex) { _logger.LogWarning(ex, "Periodic cache sweep failed"); }
				// A session left up for weeks writes a diagnostics file per day; trim those here too, not only at launch.
				try { TrimDiagnostics(); }
				catch (Exception ex) { _logger.LogWarning(ex, "Diagnostics trim failed"); }
			});
		}

		private void SweepCacheOnStartup()
		{
			var launched = DateTime.UtcNow;
			_ = Task.Run(() =>
			{
				// FIRST: the one-time move into Volumes\ - it carries the dual-PRF marker too, so the migration below
				// must not run before it (it would re-scan, and the marker is what says it already ran).
				try { MoveLooseVolumes(); }
				catch (Exception ex) { _logger.LogWarning(ex, "Moving cached volumes into Volumes\\ failed"); }
				try { DropSingleDopplerDualPrfFrames(launched); }
				catch (Exception ex) { _logger.LogWarning(ex, "Dual-PRF frame migration failed"); }
				try { SweepVolumeCache(SizeCapBytes); }
				catch (Exception ex) { _logger.LogWarning(ex, "Cache volume sweep failed"); }
				try { TrimDiagnostics(); }
				catch (Exception ex) { _logger.LogWarning(ex, "Diagnostics trim failed"); }
			});
		}

		// ONE-TIME MOVE (2026-11-15): volumes used to sit loose in RadarLevel2\ beside Diagnostics\; they live in Volumes\
		// now. Same drive, so each is a rename. A name already in Volumes\ (a load that ran before this finished) wins and
		// the loose copy is dropped; loose .tmp files are dead writes from an older build and are deleted. Runs every
		// launch but finds nothing after the first.
		private void MoveLooseVolumes()
		{
			int moved = 0, dropped = 0;
			foreach (var file in Directory.EnumerateFiles(RootDirectory).ToList())
			{
				var name = Path.GetFileName(file);
				try
				{
					if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) { File.Delete(file); dropped++; continue; }
					if (!IsVolumeFile(file) && name != DualPrfMigrationMarker) continue;
					var dest = Path.Combine(CacheDirectory, name);
					if (File.Exists(dest)) { File.Delete(file); dropped++; }
					else { File.Move(file, dest); moved++; }
				}
				catch (IOException) { }
				catch (UnauthorizedAccessException) { }
			}
			if (moved > 0 || dropped > 0)
				_logger.LogInformation("Radar cache: moved {Moved} file(s) into Volumes\\, dropped {Dropped}", moved, dropped);
		}

		// ONE-TIME MIGRATION (2026-10-14): base/pass frames of dual-PRF volumes (VCP 112) used to be cut with only the FIRST
		// Doppler cut; they now carry both, and the decoder combines them. A cached frame is otherwise reused forever, so
		// the old ones are deleted once and re-cut on next view. Only files older than this launch (never one a load just
		// wrote), only frame files (not _vwp / raw / higher tilts, whose shape didn't change). The marker makes it run once.
		private const string DualPrfMigrationMarker = "dual-prf-frames.v1";

		private void DropSingleDopplerDualPrfFrames(DateTime launchedUtc)
		{
			var marker = Path.Combine(CacheDirectory, DualPrfMigrationMarker);
			if (File.Exists(marker)) return;
			var dropped = 0;
			var buffer = new byte[64 * 1024]; // Message 5 sits in the leading metadata, well inside this
			foreach (var file in Directory.EnumerateFiles(CacheDirectory, "*.V06"))
			{
				var name = Path.GetFileName(file);
				if (name.EndsWith("_vwp.V06", StringComparison.OrdinalIgnoreCase) || name.Contains("_e")) continue;
				try
				{
					if (File.GetLastWriteTimeUtc(file) >= launchedUtc) continue;
					int read;
					using (var fs = File.OpenRead(file)) read = fs.Read(buffer, 0, buffer.Length);
					if (Level2Format.PlansDualPrfBasePass(buffer[..read]))
					{
						File.Delete(file);
						dropped++;
					}
				}
				catch (IOException) { }
				catch (UnauthorizedAccessException) { }
			}
			File.WriteAllText(marker, $"dropped {dropped} single-Doppler dual-PRF frames {DateTime.UtcNow:O}");
			RadarDiagnostics.Log("svc", "cache.migrate", ("msg", $"dual-PRF frames re-cut on next view: dropped {dropped}"));
		}

		// Two caps over the cached volume files (.V06 archive + live, and .raw prefetches), applied in order:
		//   1) AGE  - delete anything older than CacheMaxAge.
		//   2) SIZE - if what survives still exceeds sizeCapBytes, delete oldest-first until under.
		// Age uses LastWriteTimeUtc so it covers every file type uniformly (archive/live/raw). The Diagnostics
		// subfolder is a separate concern (TrimDiagnostics) and is excluded by the extension filter.
		/// <param name="protectNewerThan">
		/// Files written more recently than this are exempt from the SIZE cap. Important: Load-bearing once the sweep
		/// runs mid-session rather than only at startup: the size pass deletes oldest-first, and the volumes an
		/// ACTIVE loop is holding are simply the most recently written ones. Deleting those is not fatal (a
		/// re-decode re-downloads) but it silently turns a product or tilt switch into a network round trip.
		/// Null = no protection, which is correct at startup, where nothing is loaded yet.
		/// </param>
		private void SweepVolumeCache(long sizeCapBytes, TimeSpan? protectNewerThan = null)
		{
			// Orphaned temps: a download that died between its temp write and the move. Unique names, so one over an
			// hour old can't belong to a live write. (They used to be missed entirely - IsVolumeFile excludes them.)
			foreach (var temp in Directory.EnumerateFiles(CacheDirectory, "*.tmp").ToList())
			{
				try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(temp) > TimeSpan.FromHours(1)) File.Delete(temp); }
				catch { /* best effort */ }
			}

			var files = Directory.EnumerateFiles(CacheDirectory)
				.Where(IsVolumeFile)
				.Select(f => new FileInfo(f))
				.ToList();

			var now = DateTimeOffset.UtcNow;
			int agedOut = 0; long agedBytes = 0;
			foreach (var fi in files.ToList())
			{
				if (now - fi.LastWriteTimeUtc <= CacheMaxAge) continue;
				long len = fi.Length;
				try { fi.Delete(); agedOut++; agedBytes += len; files.Remove(fi); }
				catch { /* best effort */ }
			}

			long total = files.Sum(fi => fi.Length);
			int sizedOut = 0; long sizedBytes = 0;
			if (total > sizeCapBytes)
			{
				// Important: The protected set still counts toward `total` - it is real disk. We simply decline to
				// reclaim it, so a session whose ACTIVE loops alone exceed the cap stays over rather than
				// evicting what is on screen. The next sweep gets it once those files age past the window.
				var cutoff = protectNewerThan is { } w ? now - w : (DateTimeOffset?)null;
				foreach (var fi in files.OrderBy(fi => fi.LastWriteTimeUtc))
				{
					if (cutoff is { } c && fi.LastWriteTimeUtc > c) continue;
					if (total <= sizeCapBytes) break;
					long len = fi.Length;
					try { fi.Delete(); total -= len; sizedOut++; sizedBytes += len; }
					catch { /* best effort */ }
				}
			}

			if (agedOut > 0 || sizedOut > 0)
			{
				_logger.LogInformation(
					"Cache sweep: removed {AgedOut} aged file(s) ({AgedMB:F0} MB) + {SizedOut} over-cap file(s) ({SizedMB:F0} MB); folder now ~{TotalMB:F0} MB",
					agedOut, agedBytes / 1024.0 / 1024, sizedOut, sizedBytes / 1024.0 / 1024, total / 1024.0 / 1024);
			}
		}

		// The cached radar volume files: single-tilt archive/live .V06 + prefetched .raw volumes. Excludes
		// the Diagnostics/ subtree (a different filename shape + its own trim). Shared by the size readout,
		// the "Clear now" action, and the startup sweep so all three agree on what "the cache" is.
		private static bool IsVolumeFile(string path) =>
			path.EndsWith(".V06", StringComparison.OrdinalIgnoreCase)
			|| path.EndsWith(".raw", StringComparison.OrdinalIgnoreCase);

		public Task<long> GetCacheSizeBytesAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
		{
			long total = 0;
			try
			{
				foreach (var f in Directory.EnumerateFiles(CacheDirectory))
				{
					cancellationToken.ThrowIfCancellationRequested();
					if (!IsVolumeFile(f)) continue;
					try { total += new FileInfo(f).Length; } catch { /* file vanished mid-scan */ }
				}
			}
			catch (OperationCanceledException) { throw; }
			catch { /* folder gone / unreadable -> report what we have */ }
			return total;
		}, cancellationToken);

		public Task ClearCacheAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
		{
			int removed = 0;
			try
			{
				foreach (var f in Directory.EnumerateFiles(CacheDirectory))
				{
					cancellationToken.ThrowIfCancellationRequested();
					if (!IsVolumeFile(f)) continue;
					try { File.Delete(f); removed++; } catch { /* best effort */ }
				}
				_logger.LogInformation("Radar cache cleared by user request: {Removed} file(s) deleted", removed);
			}
			catch (OperationCanceledException) { throw; }
			catch (Exception ex) { _logger.LogWarning(ex, "Clear cache failed"); }
		}, cancellationToken);

		// Keeps the diagnostics folder to DiagnosticsMaxAge, and under DiagnosticsMaxBytes, oldest first. Items are the
		// radar-diag-*.jsonl files (one per run, plus one per extra day a run stays up), radar-report-*.md and the
		// _suspect/<stamp>/ folders (quarantined .V06 copies - the bulk of the bytes). Age = last write, so a run's
		// files age out together. A count limit used to live here (newest 15 runs): a development day launches more
		// than that, so it kept about one day - too little to read months of engine behaviour from.
		// Never touched: the JSONL being written now, this run's report and its _suspect folder.
		private void TrimDiagnostics()
		{
			var (removed, total) = TrimDiagnosticsFolder(DiagnosticsDirectory,
				RadarDiagnostics.CurrentStamp, RadarDiagnostics.CurrentJsonlName,
				DiagnosticsMaxAge, DiagnosticsMaxBytes, DateTime.UtcNow);
			if (removed > 0)
				_logger.LogInformation("Diagnostics trim: removed {Removed} old item(s); folder now {Mb} MB", removed, total / 1048576);
		}

		/// <summary>The trim itself, on any folder (tests run it on a temp one). Returns items removed and the bytes left.</summary>
		internal static (int Removed, long Bytes) TrimDiagnosticsFolder(
			string diagDir, string stamp, string? liveLog, TimeSpan maxAge, long maxBytes, DateTime nowUtc)
		{
			if (!Directory.Exists(diagDir)) return (0, 0);
			var items = new List<(string Path, bool IsDir, DateTime WrittenUtc, long Bytes)>();
			long total = 0;
			foreach (var f in Directory.EnumerateFiles(diagDir))
			{
				var name = Path.GetFileName(f);
				if (!name.StartsWith("radar-diag-", StringComparison.Ordinal)
					&& !name.StartsWith("radar-report-", StringComparison.Ordinal)) continue;
				var fi = new FileInfo(f);
				total += fi.Length;
				if (name == liveLog || (stamp.Length > 0 && name == $"radar-report-{stamp}.md")) continue;
				items.Add((f, false, fi.LastWriteTimeUtc, fi.Length));
			}
			var suspectRoot = Path.Combine(diagDir, "_suspect");
			if (Directory.Exists(suspectRoot))
			{
				foreach (var d in Directory.EnumerateDirectories(suspectRoot))
				{
					long bytes = 0;
					var written = Directory.GetLastWriteTimeUtc(d);
					foreach (var f in Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
					{
						var fi = new FileInfo(f);
						bytes += fi.Length;
						if (fi.LastWriteTimeUtc > written) written = fi.LastWriteTimeUtc;
					}
					total += bytes;
					if (stamp.Length > 0 && Path.GetFileName(d) == stamp) continue;
					items.Add((d, true, written, bytes));
				}
			}

			var cutoff = nowUtc - maxAge;
			int removed = 0;
			foreach (var it in items.OrderBy(i => i.WrittenUtc))
			{
				if (it.WrittenUtc >= cutoff && total <= maxBytes) break;
				try
				{
					if (it.IsDir) Directory.Delete(it.Path, recursive: true);
					else File.Delete(it.Path);
					total -= it.Bytes;
					removed++;
				}
				catch { /* best effort; a locked file is retried next trim */ }
			}
			return (removed, total);
		}

		// A real Level II volume is several MB (even a small clear-air one is ~1 MB+). A "_V06" far below this
		// is a degenerate/aborted scan - headers only, no radials - that the archive occasionally holds (a
		// radar restart, a cut that never completed). Extracting one yields NO elevations, i.e. a black frame
		// that flickers mid-loop (measured: KAMA 2026-08-01 00:20:57Z was 3,962 bytes). We filter these out
		// during listing, using the <Size> the S3 response already carries. 100 KB is nowhere near any real
		// volume, so this can only ever drop junk.
		internal const long MinVolumeBytes = 100_000;

		// Lists all _V06 keys (ascending) under a day prefix, paging through if needed.
		private async Task<List<string>> KeysForDayAsync(string siteId, DateTimeOffset day, CancellationToken ct)
		{
			var prefix = $"{day:yyyy/MM/dd}/{siteId}/";
			var keys = new List<string>();
			string? continuation = null;

			do
			{
				var url = $"{BucketBase}?list-type=2&prefix={Uri.EscapeDataString(prefix)}&max-keys=1000";
				if (continuation is not null)
				{
					url += $"&continuation-token={Uri.EscapeDataString(continuation)}";
				}

				string xml;
				using (var timed = FirstPaintTrace.Request("listing")) // log only
				{
					xml = await _http.GetStringAsync(url, ct).ConfigureAwait(false); // the parse below stays OFF the UI thread (see GetLiveSiteIdsAsync)
					timed?.Received(xml.Length);
				}
				var doc = XDocument.Parse(xml);

				// Iterate <Contents> (not bare <Key>) so we can read each object's <Size> and drop degenerate
				// volumes - see MinVolumeBytes. This is what keeps a 4 KB aborted "_V06" from becoming a black
				// frame in the loop.
				foreach (var contents in doc.Descendants(S3 + "Contents"))
				{
					var k = contents.Element(S3 + "Key")?.Value;
					if (k is null || !IsVolumeKey(k))
					{
						continue;
					}
					if (long.TryParse(contents.Element(S3 + "Size")?.Value, out var size) && size < MinVolumeBytes)
					{
						RadarDiagnostics.Log("svc", "list", ("site", siteId), ("lvl", "warn"),
							("msg", $"skip degenerate volume {k[(k.LastIndexOf('/') + 1)..]} ({size} B)"));
						continue;
					}
					keys.Add(k);
				}

				continuation = doc.Root?.Element(S3 + "IsTruncated")?.Value == "true"
					? doc.Root?.Element(S3 + "NextContinuationToken")?.Value
					: null;
			}
			while (continuation is not null);

			return keys;
		}

		// The staleness threshold (and why it is 30 min) lives in RadarSiteStatus - the ONE freshness rule,
		// shared with the Atlas's scan fetch and the loaded loop so they can't grade a site differently.
		// Important: ConfigureAwait(false) through this whole chain (KeysForDayAsync / AddSitesForDayAsync / the probes): the caller
		// starts it on the UI THREAD, and without it ~200 S3 listings (60-95 KB of XML each) were parsed THERE - 0.7 s of UI
		// work per pass (TiltCheck -- --sitecheck, 2026-10-10). The progress reports still land on the UI thread: a
		// Progress<T> posts to the context it was BUILT on. Shared state here is the local `live` set (locked).
		public async Task<IReadOnlyCollection<string>> GetLiveSiteIdsAsync(IProgress<SiteCheckResult>? progress = null, CancellationToken cancellationToken = default)
		{
			var now = DateTimeOffset.UtcNow;
			var failedDays = 0;

			// A site counts as "live" only if its NEWEST volume is recent (within LiveSiteStaleness).
			// The old existence-only check (any data today OR yesterday) couldn't catch a site that
			// produced data earlier in the UTC day and then went down - its folder still exists, so it
			// stayed green for up to ~2 days (the KTLX-shows-green bug). So we (1) discover the candidate
			// sites cheaply via the delimited day listing, then (2) probe each candidate's newest volume
			// time and keep only the fresh ones.
			var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			// today + yesterday so a site isn't missed in the first minutes of the UTC day.
			foreach (var day in new[] { now, now.AddDays(-1) })
			{
				try
				{
					await AddSitesForDayAsync(day, candidates, cancellationToken).ConfigureAwait(false);
				}
				// Important: Only OUR cancel rethrows: HttpClient's 60 s Timeout is a TaskCanceledException too, and one stalled
				// request used to fail the whole pass ("Couldn't check radar sites" - bugs.md U11, the S1 rule).
				catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception ex)
				{
					// Best effort: a failed listing just leaves those sites out of the candidate set.
					failedDays++;
					RadarDiagnostics.Log("svc", "site.listing.fail", ("lvl", "warn"), ("day", day.ToString("yyyy-MM-dd")),
						("error", ex.GetType().Name));
				}
			}

			// Important: BOTH listings failed = we learned NOTHING, and an empty candidate set would return "no site is
			// live" - every marker red on a network blip, the opposite of the err-toward-available rule below.
			// Throw so the caller keeps what it already knew instead.
			if (failedDays == 2)
			{
				throw new InvalidOperationException("Radar archive site listing failed for both days; availability unknown.");
			}

			// Probe each candidate's newest volume time with bounded concurrency; a stale newest means
			// the site stopped transmitting = "down". (Sites absent from the candidate set are down
			// already and need no probe.)
			var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var liveGate = new NoPumpLock(); // a probe answered from cache can finish on the caller's (UI) thread: see NoPumpLock
			using var gate = new SemaphoreSlim(10);
			var probes = candidates.Select(async id =>
			{
				await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
				bool fresh;
				DateTimeOffset? newest = null;
				try
				{
					newest = await NewestArchiveVolumeTimeAsync(id, now, cancellationToken).ConfigureAwait(false);
					fresh = newest is { } t && RadarSiteStatus.IsFresh(t, now);
				}
				catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
				{
					throw;
				}
				catch (Exception ex)
				{
					// Best effort: a transient probe failure errs toward "available" so a network blip
					// doesn't falsely flag a healthy site as down.
					fresh = true;
					newest = null; // failed probe: no time, and IsLive true (see SiteCheckResult)
					RadarDiagnostics.Log("svc", "site.probe.fail", ("lvl", "warn"), ("site", id), ("error", ex.GetType().Name));
				}
				finally
				{
					gate.Release();
				}

				if (fresh)
				{
					using (liveGate.Hold())
					{
						live.Add(id);
					}
				}

				// Report THIS site now, not when the slowest probe finishes - the map cascades grey -> colour.
				progress?.Report(new SiteCheckResult(id, fresh, newest));
			});
			await Task.WhenAll(probes).ConfigureAwait(false);
			return live;
		}

		// Newest archive volume time for a site: the last (chronologically) volume key today, or -
		// only when today has nothing yet (just after UTC midnight, or a site down since before it) -
		// yesterday's newest. Volume keys sort lexically == chronologically (the timestamp is embedded
		// in the name), so the max parsed time wins. One listing per site in the common case.
		private async Task<DateTimeOffset?> NewestArchiveVolumeTimeAsync(string siteId, DateTimeOffset now, CancellationToken ct)
		{
			var newest = NewestOf(await KeysForDayAsync(siteId, now, ct).ConfigureAwait(false));
			if (newest is null)
			{
				newest = NewestOf(await KeysForDayAsync(siteId, now.AddDays(-1), ct).ConfigureAwait(false));
			}
			return newest;

			static DateTimeOffset? NewestOf(List<string> keys)
			{
				DateTimeOffset? max = null;
				foreach (var k in keys)
				{
					var t = ParseVolumeTime(k);
					if (t is { } v && (max is null || v > max))
					{
						max = v;
					}
				}
				return max;
			}
		}

		// Adds every site that has any data under <y>/<m>/<d>/ to the set, via a single
		// delimited listing whose CommonPrefixes are <y>/<m>/<d>/<SITE>/ (one request/day).
		private async Task AddSitesForDayAsync(DateTimeOffset day, HashSet<string> into, CancellationToken ct)
		{
			var prefix = $"{day:yyyy/MM/dd}/";
			string? continuation = null;

			do
			{
				var url = $"{BucketBase}?list-type=2&delimiter=%2F&prefix={Uri.EscapeDataString(prefix)}&max-keys=1000";
				if (continuation is not null)
				{
					url += $"&continuation-token={Uri.EscapeDataString(continuation)}";
				}

				var xml = await _http.GetStringAsync(url, ct).ConfigureAwait(false);
				var doc = XDocument.Parse(xml);
				foreach (var cp in doc.Descendants(S3 + "CommonPrefixes"))
				{
					var parts = cp.Element(S3 + "Prefix")?.Value?.TrimEnd('/').Split('/'); // "2026/06/15/KLIX/"
					if (parts is { Length: 4 })
					{
						into.Add(parts[3]);
					}
				}

				continuation = doc.Root?.Element(S3 + "IsTruncated")?.Value == "true"
					? doc.Root?.Element(S3 + "NextContinuationToken")?.Value
					: null;
			}
			while (continuation is not null);
		}


		// True for a Level II VOLUME file. Two on-disk eras both qualify:
		//   - Modern super-res (2008+): the key (after an optional ".gz") ends with the archive-format
		//     version suffix "_V<NN>" - "_V06" (super-res + dual-pol, 2013+, all moments incl. CC) and
		//     "_V03".."_V05" (~2008-2012: refl/vel/spectrum-width, NO dual-pol -> empty CC). Message 31.
		//   - Legacy (pre-~2008): NO version suffix, "<ICAO><yyyyMMdd>_<HHmmss>" (AR2V0001 / Message 1).
		//     gzip-wrapped -> fully-uncompressed AR2V (no per-record bzip2). The vendored decoder's
		//     Message-1 path reads these; C# can't single-tilt extract them (no Message-31 moment
		//     markers / no LDM bzip2 records), so EnsureCachedAsync's fallback caches the whole
		//     gunzipped volume and the WebView decodes the lowest tilt.
		// It deliberately EXCLUDES the "_MDM" metadata sidecars in both eras.
		internal static bool IsVolumeKey(string key)
		{
			var name = key.EndsWith(".gz", StringComparison.Ordinal) ? key[..^3] : key;
			name = name.Substring(name.LastIndexOf('/') + 1);
			if (name.Contains("_MDM", StringComparison.Ordinal))
			{
				return false; // metadata sidecar, not a volume
			}

			// Modern: "..._V06" (also _V03.._V05).
			if (name.Length >= 4
				&& name[^4] == '_' && name[^3] == 'V'
				&& char.IsDigit(name[^2]) && char.IsDigit(name[^1]))
			{
				return true;
			}

			// Legacy: "<ICAO><yyyyMMdd>_<HHmmss>" - 4-char ICAO, 8-digit date, '_', 6-digit time.
			return name.Length == 19
				&& char.IsLetter(name[0])
				&& name[12] == '_'
				&& AllDigits(name, 4, 8)
				&& AllDigits(name, 13, 6);
		}

		private static bool AllDigits(string s, int start, int count)
		{
			for (var i = start; i < start + count; i++)
			{
				if (!char.IsDigit(s[i]))
				{
					return false;
				}
			}
			return true;
		}

		/// <summary>
		/// Writes a cache file atomically: a UNIQUE temp beside it, then a rename over it. Important: Two fetches of the SAME file
		/// at once are normal - a replay's newest volume is both a loop frame and the storm motion's reference - and a
		/// shared "{file}.tmp" let one rename the other's temp away ("Could not find file ...tmp") or hit the finished file
		/// in use ("being used by another process"); that fetch then failed silently and the frame was dropped (seen on
		/// 2011 + 1999 seeding loads, 2026-10-02). If the rename loses to a file the other writer just landed, theirs is
		/// kept - same volume, same bytes. The temp is always cleaned up. (CachingHttpService.AtomicWriteAsync, same rule.)
		/// </summary>
		internal static async Task WriteCacheFileAsync(string path, byte[] data, CancellationToken ct)
		{
			var temp = $"{path}.{Guid.NewGuid():N}.tmp";
			try
			{
				await File.WriteAllBytesAsync(temp, data, ct);
				try
				{
					File.Move(temp, path, overwrite: true);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
				{
					// Another writer landed this file first and it's open (the page reading it) - keep theirs.
				}
			}
			finally
			{
				try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
			}
		}

		/// <summary>When the streamed .gz path first tries a cut, then how often after (compressed bytes).</summary>
		internal const int GzFirstCheckBytes = 512 * 1024;
		internal const int GzCheckEveryBytes = 256 * 1024;

		/// <summary>
		/// Reads a gzip-wrapped archive volume from <paramref name="body"/> and returns its base tilt as soon as the
		/// bytes so far gunzip to a COMPLETE one - the caller then drops the rest of the download. At end of stream
		/// with no complete tilt it returns the whole compressed file instead, for the unchanged full-download path.
		/// Each chunk goes through <paramref name="charge"/> (the byte meter and the Dev speed cap).
		/// </summary>
		/// <remarks>
		/// Important: ONE INFLATER PER VOLUME, fed as the bytes arrive (<see cref="GzFeed"/> -> <see cref="InflateAsync"/>): each
		/// check only WALKS what is already unzipped. It used to re-gunzip the whole prefix from byte 0 at every check - ~2.3x
		/// the needed inflate, and the download stood still 0.4-0.7 s per volume waiting on it (perf audit issue 7, measured
		/// 2026-10-13). A check first waits for the inflater to drain what was fed (<see cref="GzFeed.WhenStarvedAsync"/>), so
		/// it sees exactly the bytes so far - the same prefix the old re-gunzip saw.
		/// </remarks>
		internal static async Task<(byte[]? Tilt, byte[]? WholeGz)> StreamGzBaseTiltAsync(Stream body, string siteId,
			Func<int, CancellationToken, Task> charge, bool urgent, CancellationToken ct)
		{
			var compressed = new MemoryStream();
			var buffer = new byte[81920];
			long nextCheck = GzFirstCheckBytes;
			int n;
			RadarPerfCounters.NoteGzVolume(); // PERF PROBE (perf.ui "gz*"): checks, their CPU, and the download's wait on them
			var feed = new GzFeed();
			var unzipped = new MemoryStream();
			var unzippedGate = new NoPumpLock(); // the copy below can land on the UI thread: see NoPumpLock
			_ = InflateAsync(feed, unzipped, unzippedGate); // never faults (see InflateAsync); Complete() below always ends it
			try
			{
				// ConfigureAwait(false) throughout - see ReadBodyAsync's Important: (the copy below then runs off the UI thread too).
				while ((n = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
				{
					RadarPerfCounters.NoteHop(); // perf.ui: a chunk that woke the UI thread
					compressed.Write(buffer, 0, n);
					feed.Feed(buffer.AsSpan(0, n));
					await charge(n, ct).ConfigureAwait(false);
					if (compressed.Length < nextCheck) continue;
					nextCheck = compressed.Length + GzCheckEveryBytes;
					var waitAt = System.Diagnostics.Stopwatch.GetTimestamp();
					await feed.WhenStarvedAsync().ConfigureAwait(false); // everything fed so far is unzipped
					var syncAt = RadarPerfCounters.BeginSync(); // perf.ui: the copy, when it lands on the UI thread
					byte[] soFar;
					using (unzippedGate.Hold()) soFar = unzipped.ToArray();
					RadarPerfCounters.EndSync(syncAt);
					var tilt = await RadarCpuWork.Run(() =>
					{
						var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
						var found = CompleteBaseTilt(soFar, siteId);
						RadarPerfCounters.NoteGzCheck(0, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
						return found;
					}, ct, urgent).ConfigureAwait(false);
					RadarPerfCounters.NoteGzWait(System.Diagnostics.Stopwatch.GetTimestamp() - waitAt);
					if (tilt is not null) return (tilt, null);
				}
				return (null, compressed.ToArray());
			}
			finally
			{
				feed.Complete(); // the inflater sees end of input and stops (a cut-off gzip is caught there)
			}
		}

		// Unzips the feed as it arrives into `output` (held under `outputGate` while written). A cut-off or bad gzip simply ends it - the bytes
		// before stand (as the old whole-prefix re-gunzip's did). Important: Never faults: it is fire-and-forget, and an unobserved fault would reach the
		// app's crash hooks. Its CPU (~60 ms a volume, in small steps as chunks land) runs on pool threads, not RadarCpuWork.
		private static async Task InflateAsync(GzFeed feed, MemoryStream output, NoPumpLock outputGate)
		{
			long busy = 0;
			try
			{
				using var gzip = new System.IO.Compression.GZipStream(feed, System.IO.Compression.CompressionMode.Decompress);
				var buffer = new byte[81920];
				while (true)
				{
					var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
					var waited = feed.WaitTicks;
					var n = await gzip.ReadAsync(buffer).ConfigureAwait(false);
					busy += System.Diagnostics.Stopwatch.GetTimestamp() - t0 - (feed.WaitTicks - waited);
					if (n <= 0) break;
					using (outputGate.Hold()) output.Write(buffer, 0, n);
				}
			}
			catch (Exception)
			{
				// InvalidDataException / EndOfStreamException at a cut (the caller stopped early) or a damaged file.
			}
			finally
			{
				feed.ReaderDone();
				RadarPerfCounters.NoteGzCheck(Math.Max(0, busy), 0, countsAsCheck: false); // perf.ui gzInflateMs
			}
		}

		/// <summary>
		/// The compressed bytes of ONE streamed .gz volume, handed from the download loop to its inflater as they arrive. A
		/// read-only stream for <see cref="System.IO.Compression.GZipStream"/>: <c>ReadAsync</c> returns what is buffered,
		/// waits (asynchronously - no blocked thread) when nothing is, and returns 0 once <see cref="Complete"/> was called.
		/// </summary>
		private sealed class GzFeed : Stream
		{
			private readonly NoPumpLock _gate = new(); // the first Feed can run on the caller's (UI) thread: see NoPumpLock
			private readonly Queue<byte[]> _chunks = new();
			private byte[]? _current;
			private int _offset;
			private bool _complete, _readerDone;
			private TaskCompletionSource? _dataReady;
			// Completed while the reader sits waiting with nothing buffered - i.e. it has unzipped everything fed so far.
			private TaskCompletionSource _starved = new(TaskCreationOptions.RunContinuationsAsynchronously);
			private long _waitTicks;

			/// <summary>Time the reader spent waiting for bytes (so the inflater can report its CPU, not its idle).</summary>
			public long WaitTicks => Interlocked.Read(ref _waitTicks);

			public void Feed(ReadOnlySpan<byte> bytes)
			{
				using (_gate.Hold())
				{
					if (_readerDone || _complete) return;
					_chunks.Enqueue(bytes.ToArray());
					if (_starved.Task.IsCompleted) _starved = new(TaskCreationOptions.RunContinuationsAsynchronously);
					_dataReady?.TrySetResult();
					_dataReady = null;
				}
			}

			public void Complete()
			{
				using (_gate.Hold())
				{
					_complete = true;
					_dataReady?.TrySetResult();
					_dataReady = null;
				}
			}

			/// <summary>The reader stopped (end of input or a bad gzip): nothing will ever wait on input again.</summary>
			public void ReaderDone()
			{
				using (_gate.Hold())
				{
					_readerDone = true;
					_chunks.Clear();
					_starved.TrySetResult();
				}
			}

			/// <summary>Completes once the reader has consumed every byte fed so far and is waiting for more (or is done).</summary>
			public Task WhenStarvedAsync()
			{
				using (_gate.Hold()) return _readerDone ? Task.CompletedTask : _starved.Task;
			}

			public override async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
			{
				while (true)
				{
					Task wait;
					using (_gate.Hold())
					{
						if (_current is null && _chunks.Count > 0) { _current = _chunks.Dequeue(); _offset = 0; }
						if (_current is not null)
						{
							var n = Math.Min(destination.Length, _current.Length - _offset);
							_current.AsSpan(_offset, n).CopyTo(destination.Span);
							_offset += n;
							if (_offset == _current.Length) _current = null;
							return n;
						}
						_starved.TrySetResult();
						if (_complete) return 0;
						_dataReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
						wait = _dataReady.Task;
					}
					var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
					await wait.ConfigureAwait(false);
					Interlocked.Add(ref _waitTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
				}
			}

			public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
				ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

			// Synchronous reads would block a thread on the download - GZipStream.ReadAsync never makes them.
			public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
			public override bool CanRead => true;
			public override bool CanSeek => false;
			public override bool CanWrite => false;
			public override long Length => throw new NotSupportedException();
			public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
			public override void Flush() { }
			public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
			public override void SetLength(long value) => throw new NotSupportedException();
			public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
		}

		// The base tilt from a (possibly truncated) unzipped prefix, only when it is COMPLETE. The LDM walker first,
		// ALWAYS, then the uncompressed one - ExtractTilt's order (see its Important: TWO WALKERS note).
		private static byte[]? CompleteBaseTilt(byte[] data, string siteId)
		{
			var ldm = TryExtractLowestTilt(data, siteId, out var ldmComplete);
			if (ldm is not null) return ldmComplete ? ldm : null;
			var legacy = TryExtractLowestTiltUncompressed(data, siteId, out var legacyComplete);
			return legacy is not null && legacyComplete ? legacy : null;
		}

		// Decompresses a gzip-wrapped archive volume (older dates are stored as ..._V0x.gz). The
		// inner bytes are the same AR2V format TryExtractLowestTilt reads.
		private static byte[] Gunzip(byte[] gz)
		{
			using var input = new MemoryStream(gz);
			using var gzip = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
			using var output = new MemoryStream(gz.Length * 4);
			gzip.CopyTo(output);
			return output.ToArray();
		}

		internal static DateTimeOffset? ParseVolumeTime(string key)
		{
			var name = key.Substring(key.LastIndexOf('/') + 1); // e.g. KTLX20260613_214422_V06
			if (name.Length < 19)
			{
				return null;
			}

			var stamp = name.Substring(4, 15); // skip the 4-char ICAO -> "20260613_214422"
			return DateTimeOffset.TryParseExact(
				stamp, "yyyyMMdd_HHmmss", CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var vt)
				? vt
				: null;
		}
	}
}
