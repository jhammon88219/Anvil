using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>What every NEXRAD site is seeing right now, for the marks on the site keys.</summary>
	public interface ISiteReturnsService
	{
		/// <summary>
		/// Looks for each site's newest classification and reads the new ones. Every asked site is in the answer:
		/// <see cref="SiteReturnsKind.NoData"/> when it has nothing recent. One site's trouble never fails the rest.
		/// </summary>
		Task<IReadOnlyDictionary<string, SiteReturns>> GetAsync(IReadOnlyCollection<string> siteIds, CancellationToken ct);
	}

	/// <summary>
	/// Reads the hydrometeor classification (Level III product HHC) from Unidata's public real-time bucket. There is one small
	/// file per scan, about 2 to 10 KB, and about ten minutes pass before it is there.
	/// </summary>
	/// <remarks>
	/// Small on purpose, since it asks about every site: the bucket is asked only for files newer than the last one read (a
	/// whole day's list is far bigger than the file), so a site with no new scan costs one short answer. Its own client and
	/// its own reader: the Level III wind-profile pair belongs to the sealed radar engine.
	/// </remarks>
	public sealed class SiteReturnsService : ISiteReturnsService
	{
		private const string BucketUrl = "https://unidata-nexrad-level3.s3.amazonaws.com/";
		private const string KeyTimeFormat = "yyyy_MM_dd_HH_mm_ss";
		private const int AtOnce = 8;

		/// <summary>An older classification is no answer to "what is there now". A site usually has one of 4 to 16 minutes.</summary>
		internal static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(30);

		private readonly HttpClient _http;
		private readonly Func<DateTime> _utcNow;
		private readonly ConcurrentDictionary<string, (string Key, SiteReturns Returns)> _latest = new(StringComparer.OrdinalIgnoreCase);

		public SiteReturnsService() : this(null, null)
		{
		}

		internal SiteReturnsService(HttpMessageHandler? handler, Func<DateTime>? utcNow)
		{
			_http = handler is null ? new HttpClient() : new HttpClient(handler);
			_http.Timeout = TimeSpan.FromSeconds(20);
			_http.MaxResponseContentBufferSize = 4 << 20;
			_http.DefaultRequestHeaders.UserAgent.ParseAdd("Anvil/1.0");
			_utcNow = utcNow ?? (() => DateTime.UtcNow);
		}

		public async Task<IReadOnlyDictionary<string, SiteReturns>> GetAsync(IReadOnlyCollection<string> siteIds, CancellationToken ct)
		{
			var found = new ConcurrentDictionary<string, SiteReturns>(StringComparer.OrdinalIgnoreCase);
			await Parallel.ForEachAsync(siteIds, new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = ct },
				async (id, token) => found[id] = await GetOneAsync(id, token).ConfigureAwait(false)).ConfigureAwait(false);
			return found;
		}

		private async Task<SiteReturns> GetOneAsync(string siteId, CancellationToken ct)
		{
			if (siteId.Length < 3) return new SiteReturns(SiteReturnsKind.NoData);
			var prefix = siteId[^3..].ToUpperInvariant() + "_HHC_";
			var oldest = prefix + (_utcNow() - MaxAge).ToString(KeyTimeFormat, CultureInfo.InvariantCulture);
			try
			{
				// Keys sort by time, so "after the last one read" is everything new.
				var after = _latest.TryGetValue(siteId, out var last) && string.CompareOrdinal(last.Key, oldest) > 0 ? last.Key : oldest;
				if (await NewestKeyAsync(prefix, after, ct).ConfigureAwait(false) is { } key
					&& HydrometeorProductReader.Read(await _http.GetByteArrayAsync(BucketUrl + key, ct).ConfigureAwait(false)) is { } areas)
				{
					_latest[siteId] = (key, SiteReturnsRules.Classify(areas));
				}
			}
			catch (Exception) when (!ct.IsCancellationRequested)
			{
				// No network, or a bad answer: the last reading stands until it is too old.
			}
			return _latest.TryGetValue(siteId, out var now) && string.CompareOrdinal(now.Key, oldest) > 0
				? now.Returns
				: new SiteReturns(SiteReturnsKind.NoData);
		}

		private async Task<string?> NewestKeyAsync(string prefix, string after, CancellationToken ct)
		{
			var url = $"{BucketUrl}?list-type=2&prefix={prefix}&start-after={after}&max-keys=100";
			var list = XDocument.Parse(await _http.GetStringAsync(url, ct).ConfigureAwait(false));
			return list.Descendants().Where(e => e.Name.LocalName == "Key").Select(e => e.Value)
				.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))
				.Max(StringComparer.Ordinal);
		}
	}
}
