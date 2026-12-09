using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Fetches and caches NEXRAD Level II volumes (lowest-tilt reflectivity, one file per
	/// volume timestamp) from the public AWS archive bucket. All HTTP happens here (C# side,
	/// avoiding the WebView's CORS limits); this service never touches WebView2. MainWindow
	/// maps <see cref="CacheDirectory"/> to a WebView virtual host so the page can read each
	/// cached file and decode it in JS.
	/// </summary>
	public interface ILevel2RadarService
	{
		/// <summary>Absolute path of the on-disk volume cache folder.</summary>
		string CacheDirectory { get; }

		/// <summary>Total bytes of the cached radar VOLUME files (<c>.V06</c> + <c>.raw</c>, archive + live)
		/// - what the App Settings Storage readout shows and what <see cref="ClearCacheAsync"/> removes.
		/// Runs off-thread (enumerates the cache folder).</summary>
		Task<long> GetCacheSizeBytesAsync(CancellationToken cancellationToken = default);

		/// <summary>Deletes every cached radar volume file (<c>.V06</c> + <c>.raw</c>) immediately - the
		/// "Clear now" action. Best-effort + off-thread; the app re-fetches anything a loop needs. Leaves
		/// the <c>Diagnostics/</c> subfolder alone (owned by its own trim).</summary>
		Task ClearCacheAsync(CancellationToken cancellationToken = default);

		/// <summary>
		/// Returns the keys of the most recent <paramref name="count"/> volumes for the site,
		/// oldest-first, and prunes cached volumes outside that set. Cheap (listing only).
		/// </summary>
		Task<IReadOnlyList<string>> GetRecentKeysAsync(RadarSite site, int count, CancellationToken cancellationToken = default);

		/// <summary>
		/// The freshest scan known for a site (the Radar Atlas's detail pane): when it was
		/// collected + the VCP/scan-mode line. Null when the site has no recent data.
		///
		/// Consults BOTH feeds, because they disagree by design: the archive bucket runs ~5-10 min behind
		/// while the near-real-time chunks bucket is ~1-2 min (which is what the loop's live frame shows).
		/// The time is whichever is fresher; the mode comes from the cached archive tilt. Costs a listing +
		/// a range-GET prefix (cached) + a chunks LISTING - no chunk downloads, so it never disturbs the
		/// live-frame cache of a loop running on another site.
		/// </summary>
		Task<RadarScanInfo?> GetLatestScanAsync(RadarSite site, CancellationToken cancellationToken = default);

		/// <summary>
		/// Returns the keys of every volume for the site whose scan time falls within the given UTC
		/// window, oldest-first - the Past Event Viewer's source. Lists each UTC day the window
		/// touches (handles a window that crosses midnight). Listing only; the caller fetches the
		/// volumes it wants via <see cref="EnsureCachedAsync"/>.
		/// </summary>
		Task<IReadOnlyList<string>> GetKeysForWindowAsync(RadarSite site, System.DateTimeOffset startUtc, System.DateTimeOffset endUtc, CancellationToken cancellationToken = default);

		/// <summary>
		/// Ensures ONE TILT of the volume for <paramref name="key"/> is downloaded + extracted to the
		/// cache (reusing it if already present), returning its overlay descriptor, or null if the fetch
		/// failed or the volume has no cut at that tilt.
		///
		/// <para><paramref name="tiltAngle"/> selects the elevation angle in degrees; null means the base
		/// (lowest) tilt - the default view, whose path is unchanged from before tilt selection existed
		/// (a ~5 MB range-GET of the file's leading prefix, where the lowest tilt lives). A HIGHER tilt
		/// isn't at the file start, so it costs a FULL volume download (~10-30 MB) unless
		/// <see cref="PrefetchRawVolumesAsync"/> has already retained the raw volume, in which case it's a
		/// local decompress with no network. Each (volume, tilt) is cached separately, so returning to a
		/// visited tilt is free. Valid angles come from <see cref="RadarVolume.Tilts"/>.</para>
		/// </summary>
		/// <param name="prioritized">When true (the newest frame, fetched alone for first paint), the
		/// base-tilt prefix is downloaded as several PARALLEL sub-range GETs instead of one - a single S3
		/// stream is throughput-limited and highly variable (~0.4-3.7 s for 5 MB), while parallel streams
		/// aggregate bandwidth and reliably finish in ~0.8 s. The backfill leaves this false (it already
		/// overlaps many frames, so it has multi-stream parallelism across frames).</param>
		Task<RadarVolume?> EnsureCachedAsync(RadarSite site, string key, float? tiltAngle = null, bool prioritized = false, CancellationToken cancellationToken = default);

		/// <summary>
		/// How many 0.5 deg PASSES each volume plans (its Message 5: the volume start + any SAILS / MESO-SAILS / MRLE rescans),
		/// by volume key - what turns a key list into a frame list (<see cref="RadarFrameKey.Expand"/>), every pass a frame.
		/// Cheap: an 8 KB range read per uncached volume (parallel), remembered for the session. A volume that can't be read
		/// (legacy .gz, a failed read) counts 1 - one frame per volume, as before.
		/// </summary>
		Task<IReadOnlyDictionary<string, int>> GetBasePassCountsAsync(RadarSite site, IReadOnlyList<string> volumeKeys,
			CancellationToken cancellationToken = default) =>
			Task.FromResult<IReadOnlyDictionary<string, int>>(new Dictionary<string, int>());

		/// <summary>
		/// The loop's chosen frames: every volume that has a RESCAN frame among them (pass 2 or later) is fetched whole
		/// for its pass 1 too, since its rescans need the whole file anyway. Every other volume's pass 1 takes the fast
		/// prefix, even when it plans rescans: an overview window shows one frame per volume, so its rescans are never
		/// cut (2026-12-06: a 3 h KTLX window downloaded 449 MB and decompressed every volume whole for 27 volume starts).
		/// Call it before fetching the frames. Remembered for the session.
		/// </summary>
		void NoteLoopFrames(IEnumerable<string> frameKeys) { }

		/// <summary>DEV-ONLY (the load-time seeding run's COLD pass)</summary>: delete every cached file of <paramref name="siteId"/>
		/// whose volume time falls in the window (+/- a margin) - tilts, raws, VWP volumes - so the next load downloads
		/// them again. Returns how many files went.</summary>
		int ForgetCachedRange(string siteId, DateTimeOffset startUtc, DateTimeOffset endUtc) => 0;

		/// <summary>The loading screen's per-download fill: while <paramref name="key"/>'s base tilt is being fetched, the
		/// bytes downloaded so far and the sizes of the bodies it has started (<paramref name="expectedBytes"/>, 0 until the
		/// first response arrives). False when that key isn't being fetched.</summary>
		bool TryGetDownloadProgress(string key, out long bytes, out long expectedBytes)
		{
			bytes = expectedBytes = 0;
			return false;
		}

		/// <summary>
		/// Ensures the bottom several VELOCITY tilts of the volume for <paramref name="key"/> are cached and
		/// returns their local (radarlevel2-host) URLs, base first - the input to the WebView's full-volume
		/// storm-motion (VAD -> Bunkers) computation. A single low tilt only samples ~2-3 km of wind profile
		/// near convection, far short of the 0-6 km a Bunkers estimate needs, so this provisions the lowest
		/// cuts spanning up to ~6-7 deg (enough to reach 6 km).
		///
		/// <para>Retains the raw volume first (one download) so every tilt then extracts locally, rather than
		/// a full download per tilt. Returns just the base URL when the VCP elevation table can't be read
		/// (legacy volume) - the caller then gets an "insufficient profile" result rather than a wrong motion.</para>
		/// </summary>
		Task<IReadOnlyList<string>> EnsureVwpTiltsAsync(RadarSite site, string key, CancellationToken cancellationToken = default);

		/// <summary>
		/// Speculatively downloads the given volumes IN FULL in the background and retains them, so that
		/// extracting any tilt from them later needs no network - the tilt analogue of velocity prefetch.
		///
		/// <para>It prefetches VOLUMES, not tilts, because one volume download already contains every
		/// tilt: fetching each tilt separately would re-download the same bytes once per tilt (~9x the
		/// network for the same result). The cost is a full download per volume (~10-30 MB, vs the ~5 MB
		/// prefix the base tilt actually needs) even if the user never leaves the base tilt - the same
		/// bargain velocity prefetch makes, so callers should arm it only once the base view is up, and
		/// it runs at a lower concurrency than the live poll so it can't starve what's on screen.</para>
		/// </summary>
		Task PrefetchRawVolumesAsync(RadarSite site, IReadOnlyList<string> keys, CancellationToken cancellationToken = default);

		/// <summary>
		/// Builds the freshest possible single-tilt frame from the near-real-time
		/// <c>unidata-nexrad-level2-chunks</c> bucket: finds the newest (often still in-progress)
		/// volume, assembles its <c>S</c>+<c>I</c> chunks, and extracts one tilt - giving
		/// ~1-2 min latency vs the archive bucket's ~10 min. Returns null if no fresh volume is
		/// available yet or that tilt hasn't finished scanning (caller should fall back to
		/// the newest archive volume). Cached + served from the same virtual host as archive
		/// frames.
		///
		/// <para><paramref name="tiltAngle"/> selects the elevation; null = the 0.5 deg base. A higher tilt
		/// costs no extra network - the whole in-progress volume's chunks are already downloaded and
		/// decoded, so any tilt in it is extracted from bytes we hold. But only LOW tilts are worth
		/// asking for: the radar scans bottom-up, so a tilt's freshness floor is when the antenna
		/// reaches it (~2-3 min for the bottom few, ~5 min by 8 deg+ - which is the archive's latency
		/// anyway). Callers cap this via <c>RadarViewModel.LiveTiltCount</c>. Note also that SAILS
		/// re-scans only the BASE tilt, so a higher tilt refreshes once per ~4.5-min volume rather than
		/// every ~1-2 min.</para>
		/// </summary>
		/// <summary>What the newest live volume has done so far, as of the last <see cref="GetLiveFrameAsync"/> - its plan
		/// (Message 5), the highest cut seen and whether it ended. The input to regime-aware polling; null until a
		/// readable plan has been seen.</summary>
		LiveScanSchedule? LiveSchedule => null;

		/// <remarks><paramref name="progress"/> gets (chunks downloaded, chunks this pass needs) - the bar's activity
		/// slot's download line while a NowCast poll runs. Reported from worker threads.</remarks>
		Task<RadarVolume?> GetLiveFrameAsync(RadarSite site, float? tiltAngle = null, CancellationToken cancellationToken = default,
			IProgress<(int Done, int Total)>? progress = null);

		/// <summary>
		/// Returns the set of site IDs whose NEWEST archive volume is fresh (<see cref="RadarSiteStatus.IsFresh"/>)
		/// - the sites this feed can actually show right now. A site NOT in the set is offline in this feed (no
		/// data flowing), even if the radar is physically scanning. Two date-prefix listings find the candidates,
		/// then each candidate's newest volume is probed (10 at a time).
		/// <paramref name="progress"/> gets each candidate's result as ITS probe lands (the map's cascade); sites
		/// with no folder at all are only in the final set. Throws when both listings fail (nothing was learned).
		/// </summary>
		Task<IReadOnlyCollection<string>> GetLiveSiteIdsAsync(IProgress<SiteCheckResult>? progress = null, CancellationToken cancellationToken = default);

		// (GetSiteIdsForDateAsync - a day-wide "which sites had data that UTC day" listing for PastCast - was removed
		// 2026-10-04: PastCast now checks only the sites you load, from the load's own listing. See git history.)
	}
}
