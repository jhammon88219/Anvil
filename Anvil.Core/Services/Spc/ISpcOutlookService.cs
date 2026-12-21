using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Fetches, caches, and exposes SPC severe- and fire-weather outlook products as
	/// local GeoJSON for the map to load later. HTTP fetching happens here (C# side,
	/// avoiding the WebView's CORS limits); this service never touches WebView2. The
	/// view (MainWindow) maps <see cref="CacheDirectory"/> to a WebView virtual host so
	/// the cached files are reachable by the page.
	/// </summary>
	public interface ISpcOutlookService
	{
		/// <summary>Absolute path of the on-disk GeoJSON cache folder. The view maps
		/// this to a WebView virtual host; the service itself never does.</summary>
		string CacheDirectory { get; }

		/// <summary>All known outlook products (immutable catalog projection).</summary>
		IReadOnlyList<SpcOutlookProduct> Products { get; }

		/// <summary>Distinct outlook days that have at least one product (ascending).</summary>
		IReadOnlyList<int> AvailableDays { get; }

		/// <summary>Products valid for the given outlook day - drives the dependent
		/// Day+Product selectors the UI will add later.</summary>
		IReadOnlyList<SpcOutlookProduct> GetProductsForDay(int day);

		/// <summary>Resolves a (day, type) selection to its product (carrying the local
		/// cache URL), or null if that combination isn't a valid product.</summary>
		SpcOutlookProduct? Resolve(int day, SpcOutlookType type);

		/// <summary>
		/// Reads the issued / valid / expire times from the product's cached GeoJSON, or
		/// null if the file is missing or carries no risk areas. These reflect the actual
		/// data on disk (so they stay correct even when the cache is a refresh behind).
		/// </summary>
		SpcOutlookTimes? GetTimesForProduct(SpcOutlookProduct product);

		/// <summary>
		/// The FULL legend for the product's family - every SPC-defined risk / probability level and
		/// Conditional Intensity Group, in NOAA's own published colors, ordered least-severe first - shown
		/// whether or not today's issuance contains each level. Read from the offline
		/// <see cref="SpcRiskCatalog"/>, not from the cached file, so the legend is complete on a quiet day
		/// and available with no network at all.
		/// </summary>
		IReadOnlyList<SpcRiskLevel> GetLegendForProduct(SpcOutlookProduct product);

		/// <summary>
		/// The Conditional Intensity Group codes (<c>"CIG1"</c>...) the product's CACHED GeoJSON actually
		/// contains - what the legend marks "In Outlook". Legacy <c>SIGN</c> counts as CIG1, matching the
		/// map. Empty when the file is missing, malformed, or has no hatched areas.
		/// </summary>
		IReadOnlySet<string> GetHatchGroupsInOutlook(SpcOutlookProduct product);

		/// <summary>The highest solid category the product's CACHED outlook contains, with its colour (the feed's
		/// own fill, else the catalog's); null when it has no areas or isn't cached.</summary>
		OutlookPeak? GetHighestLevelInOutlook(SpcOutlookProduct product);

		/// <summary>
		/// Fetches every product and writes each to the cache (one GeoJSON per product).
		/// Conditional GETs skip unchanged outlooks; the last-known-good file is kept on
		/// failure; per-product failures are isolated and reported via the results
		/// rather than thrown.
		/// </summary>
		Task<IReadOnlyList<SpcOutlookFetchResult>> RefreshAllAsync(CancellationToken cancellationToken = default);

		/// <summary>
		/// <see cref="RefreshAllAsync"/> for only the endpoint <paramref name="ids"/> a live product announced
		/// (<see cref="SpcOutlookCatalog.IdsForProduct"/>), each asked PAST spc.noaa.gov's CDN (a cache-busting query - its
		/// CloudFront copy is up to 2 min old, measured 2026-10-19). Still conditional, so an unchanged file is a 304.
		/// </summary>
		Task<IReadOnlyList<SpcOutlookFetchResult>> RefreshEndpointsAsync(IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default);

		/// <summary>
		/// Fetches the SPC forecast-discussion narrative text for the product's outlook (the
		/// prose from the SPC HTML page, scraped from its &lt;pre&gt; block and cached on disk).
		/// One narrative covers all of a day's hazard sub-products. Returns null when the product
		/// has no supported narrative page (fire-weather is not wired yet) or fetching fails with
		/// no cached copy. The last-known-good text is returned on a network failure.
		/// </summary>
		Task<string?> GetNarrativeAsync(SpcOutlookProduct product, CancellationToken cancellationToken = default);

		/// <summary>
		/// Fetches a HISTORICAL SPC outlook issuance for the PastCast window (day 1-3, a calendar
		/// <paramref name="date"/>, and a UTC issuance <paramref name="cycle"/>) from the IEM archive,
		/// transforms each product into the renderer's color schema, and caches one GeoJSON file per
		/// product under <see cref="CacheDirectory"/> (served from the same <c>spcoutlooks</c> host as the
		/// live outlooks). Historical data is immutable, so results are cached and never refreshed. Returns
		/// which products the issuance carried; a valid-but-empty issuance reports <c>Found = false</c>.
		/// Use <see cref="SpcOutlookService.PastLocalUrl"/> to build the local URL for a cached product.
		/// When IEM is slow or down the issuance comes from SPC's own archive instead (about 2020 on), which has no
		/// fire weather: pass <paramref name="fireWanted"/> when that is the pick, so IEM is waited for.
		/// </summary>
		Task<PastOutlookResult> EnsurePastOutlookAsync(DateOnly date, int day, int cycle, bool fireWanted = false, CancellationToken cancellationToken = default);

		/// <summary>
		/// The forecast discussion of a HISTORICAL issuance (day 1-3, the outlook's VALID convective day
		/// <paramref name="validDay"/>, IEM <paramref name="cycle"/>), scraped from SPC's own per-issuance
		/// archive page (<c>products/outlook/archive/{yyyy}/day{N}otlk_{yyyyMMdd}_{HHmm}.html</c>, the same
		/// &lt;pre&gt; block as the live page). Immutable, so cached on disk forever. Null when no page exists.
		/// </summary>
		Task<string?> GetPastNarrativeAsync(DateOnly validDay, int day, int cycle, CancellationToken cancellationToken = default);

		/// <summary>The SPC web page a LIVE product's discussion is read from - the Outlook Discussion window's
		/// SOURCE link. Null when there is none. (Default null keeps test fakes compiling.)</summary>
		string? NarrativePageUrl(SpcOutlookProduct product) => null;

		/// <summary>The SPC archive page a HISTORICAL discussion was read from: the stamp that actually answered,
		/// recorded at fetch time; for a copy cached before that was recorded, the most likely stamp. Null = none.</summary>
		string? PastNarrativePageUrl(DateOnly validDay, int day, int cycle) => null;

		/// <summary>SPC's categorical risk-area table (area, people, largest places per category) from the same page
		/// as the LIVE discussion, saved when the text was fetched. Empty when the page had none.</summary>
		IReadOnlyList<OutlookRiskArea> NarrativeRiskAreas(SpcOutlookProduct product) => Array.Empty<OutlookRiskArea>();

		/// <summary>The cached CATEGORICAL GeoJSON for a live Day 1-3 outlook (the window's "are you in the risk area"
		/// check), or null when there is none on disk.</summary>
		string? CategoricalFile(int day) => null;

		/// <summary>The same for a HISTORICAL issuance (date, day, cycle), or null when not cached.</summary>
		string? PastCategoricalFile(DateOnly date, int day, int cycle) => null;

		/// <summary>The same table for a HISTORICAL discussion. Empty when the archive page had none.</summary>
		IReadOnlyList<OutlookRiskArea> PastNarrativeRiskAreas(DateOnly validDay, int day, int cycle) => Array.Empty<OutlookRiskArea>();
	}
}
