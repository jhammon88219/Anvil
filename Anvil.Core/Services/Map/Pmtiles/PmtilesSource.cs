using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Anvil.Services
{
	/// <summary>Byte ranges of a PMTiles archive - a remote one over HTTP, or bytes in memory (tests).</summary>
	public interface IPmtilesSource
	{
		/// <summary>Exactly <paramref name="length"/> bytes from <paramref name="offset"/> (fewer only at the archive's end).</summary>
		Task<byte[]> ReadAsync(ulong offset, int length, CancellationToken ct);

		/// <summary>The same read, calling <paramref name="received"/> with each piece's size as it arrives (a download's live
		/// progress). A source that can't stream just reads; the caller counts what it didn't hear about at the end.</summary>
		Task<byte[]> ReadAsync(ulong offset, int length, Action<int> received, CancellationToken ct) => ReadAsync(offset, length, ct);
	}

	/// <summary>
	/// A remote archive read with HTTP range requests - how the extractor reads Protomaps' ~130 GB planet build without
	/// downloading it. Important: <c>ConfigureAwait(false)</c> throughout (the feed services' rule): this runs off the UI thread.
	/// </summary>
	public sealed class HttpPmtilesSource : IPmtilesSource
	{
		private readonly HttpClient _http;
		private readonly TimeSpan? _stallAfter;

		public HttpPmtilesSource(HttpClient http, Uri url) : this(http, url, null) { }

		/// <param name="stallAfter">The longest silence allowed mid-download (tests); null = StallDeadlineStream's own.</param>
		internal HttpPmtilesSource(HttpClient http, Uri url, TimeSpan? stallAfter)
		{
			_http = http;
			Url = url;
			_stallAfter = stallAfter;
		}

		public Uri Url { get; }

		public Task<byte[]> ReadAsync(ulong offset, int length, CancellationToken ct) => ReadAsync(offset, length, null, ct);

		public async Task<byte[]> ReadAsync(ulong offset, int length, Action<int>? received, CancellationToken ct)
		{
			if (length <= 0) return Array.Empty<byte>();
			using var request = new HttpRequestMessage(HttpMethod.Get, Url);
			request.Headers.Range = new RangeHeaderValue((long)offset, (long)offset + length - 1);
			using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
			if (response.StatusCode != HttpStatusCode.PartialContent)
			{
				// A 200 here would be the WHOLE planet - never read it.
				// The status rides along: a 404 tells the downloader the build it was resuming is gone.
				throw new HttpRequestException($"The map server didn't return the requested part ({(int)response.StatusCode}).",
					null, response.StatusCode);
			}

			// Streamed into the one buffer, reporting each piece - fewer bytes only at the archive's end.
			// Every read goes through StallDeadlineStream: HttpClient.Timeout stops at the headers (docs/bugs.md S48).
			var buffer = new byte[length];
			var got = 0;
			await using var body = new StallDeadlineStream(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false), _stallAfter);
			while (got < length)
			{
				var n = await body.ReadAsync(buffer.AsMemory(got, Math.Min(64 * 1024, length - got)), ct).ConfigureAwait(false);
				if (n == 0) break;
				got += n;
				received?.Invoke(n);
			}
			return got == length ? buffer : buffer.AsSpan(0, got).ToArray();
		}
	}
}
