using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Sources
{
	/// <summary>
	/// Vector tiles fetched over HTTP from a <c>{z}/{x}/{y}</c> address template, such as
	/// <c>https://example.com/tiles/{z}/{x}/{y}.mvt</c>, or from the template a TileJSON document names
	/// (<see cref="FromTileJsonAsync"/>).
	/// </summary>
	/// <remarks>
	/// <para>A 404 or 204 answer, or an empty body, means "no such tile" (null), the same as a tile missing from a PMTiles
	/// archive. Any other failure throws, which the map reports as a failed tile.</para>
	/// <para>Tiles stored gzipped and served without a Content-Encoding header are recognised by their first bytes and
	/// unzipped here; ones the server marks as compressed are unzipped by the HTTP client.</para>
	/// <para>Error messages name the tile, never the address: tile addresses often carry an API key.</para>
	/// <para>Nothing is cached here yet: every tile the map asks for is a request. Safe to use from several threads.</para>
	/// </remarks>
	public sealed class UrlTileSource : ITileSource, IDisposable
	{
		private readonly HttpClient _http;
		private readonly bool _ownsHttp;

		/// <summary>A source reading tiles from <paramref name="urlTemplate"/>.</summary>
		/// <param name="urlTemplate">The tile address, with <c>{z}</c>, <c>{x}</c> and <c>{y}</c> where the tile's numbers go.</param>
		/// <param name="minZoom">The shallowest zoom the server has tiles for.</param>
		/// <param name="maxZoom">The deepest zoom the server has tiles for; the map enlarges these past it.</param>
		/// <param name="httpClient">A client to share (not disposed with the source), or null for one of its own.</param>
		public UrlTileSource(string urlTemplate, int minZoom, int maxZoom, HttpClient? httpClient = null)
			: this(urlTemplate, minZoom, maxZoom, httpClient ?? CreateHttpClient(), ownsHttp: httpClient is null)
		{
		}

		private UrlTileSource(string urlTemplate, int minZoom, int maxZoom, HttpClient httpClient, bool ownsHttp)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(urlTemplate);
			if (!urlTemplate.Contains("{z}", StringComparison.Ordinal) || !urlTemplate.Contains("{x}", StringComparison.Ordinal) ||
				!urlTemplate.Contains("{y}", StringComparison.Ordinal))
			{
				if (ownsHttp) httpClient.Dispose();
				throw new ArgumentException("The tile address needs {z}, {x} and {y} in it.", nameof(urlTemplate));
			}
			if (minZoom < 0 || maxZoom > TileCoord.MaxZoom || minZoom > maxZoom)
			{
				if (ownsHttp) httpClient.Dispose();
				throw new ArgumentOutOfRangeException(nameof(maxZoom), $"Zooms {minZoom} to {maxZoom} are not a range between 0 and {TileCoord.MaxZoom}.");
			}
			UrlTemplate = urlTemplate;
			MinZoom = minZoom;
			MaxZoom = maxZoom;
			_http = httpClient;
			_ownsHttp = ownsHttp;
		}

		public string UrlTemplate { get; }

		public int MinZoom { get; }

		public int MaxZoom { get; }

		/// <summary>
		/// An HTTP client set up for tiles: it unzips gzip and Brotli answers, gives up on a request after 20 seconds,
		/// and introduces itself as NativeMaps. Share one between sources to share its connections.
		/// </summary>
		public static HttpClient CreateHttpClient()
		{
			var handler = new SocketsHttpHandler
			{
				AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
				// Re-resolves the server's address now and then, so a long-running map follows a DNS change.
				PooledConnectionLifetime = TimeSpan.FromMinutes(5),
			};
			var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
			client.DefaultRequestHeaders.UserAgent.ParseAdd("NativeMaps");
			return client;
		}

		/// <summary>Reads the TileJSON document at <paramref name="tileJsonUrl"/> and makes a source from its first tile address.</summary>
		/// <param name="httpClient">A client to share (not disposed with the source), or null for one of its own.</param>
		/// <exception cref="HttpRequestException">The document could not be fetched.</exception>
		/// <exception cref="InvalidDataException">The document is not TileJSON, or lists no tile addresses.</exception>
		public static async Task<UrlTileSource> FromTileJsonAsync(string tileJsonUrl, HttpClient? httpClient = null, CancellationToken cancellationToken = default)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(tileJsonUrl);
			var http = httpClient ?? CreateHttpClient();
			try
			{
				using var response = await http.GetAsync(tileJsonUrl, cancellationToken).ConfigureAwait(false);
				if (!response.IsSuccessStatusCode)
					throw new HttpRequestException(
						$"The TileJSON document could not be fetched: {(int)response.StatusCode} {response.ReasonPhrase}.", null, response.StatusCode);
				var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
				var tileJson = TileJson.Parse(json, new Uri(tileJsonUrl));
				return new UrlTileSource(tileJson.Tiles[0], tileJson.MinZoom, tileJson.MaxZoom, http, ownsHttp: httpClient is null);
			}
			catch
			{
				if (httpClient is null)
					http.Dispose();
				throw;
			}
		}

		/// <summary>The address of <paramref name="tile"/>.</summary>
		public string UrlFor(TileCoord tile) => UrlTemplate
			.Replace("{z}", tile.Z.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
			.Replace("{x}", tile.X.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
			.Replace("{y}", tile.Y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

		public async ValueTask<byte[]?> GetTileAsync(TileCoord tile, CancellationToken cancellationToken = default)
		{
			if (tile.Z < MinZoom || tile.Z > MaxZoom)
				return null;

			using var response = await _http.GetAsync(UrlFor(tile), cancellationToken).ConfigureAwait(false);
			if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
				return null;
			if (!response.IsSuccessStatusCode)
				throw new HttpRequestException($"Tile {tile} could not be fetched: {(int)response.StatusCode} {response.ReasonPhrase}.", null, response.StatusCode);

			var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
			if (bytes.Length == 0)
				return null;
			return IsGzip(bytes) ? PmtilesDecompression.Decompress(bytes, PmtilesCompression.Gzip) : bytes;
		}

		public void Dispose()
		{
			if (_ownsHttp)
				_http.Dispose();
		}

		// Every gzip stream starts with these two bytes; an MVT tile never does (its first byte is a protobuf field tag).
		private static bool IsGzip(byte[] bytes) => bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B;
	}
}
