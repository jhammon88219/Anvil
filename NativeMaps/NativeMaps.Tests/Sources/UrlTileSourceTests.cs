using System.IO.Compression;
using System.Net;
using System.Text;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.Sources
{
	public class UrlTileSourceTests
	{
		private const string Template = "https://tiles.test/v4/{z}/{x}/{y}.mvt?key=secret";

		[Fact]
		public void FillsTheTileNumbersIntoTheAddress()
		{
			using var source = new UrlTileSource(Template, 0, 15, new HttpClient(new FakeServer()));
			Assert.Equal("https://tiles.test/v4/7/30/51.mvt?key=secret", source.UrlFor(new TileCoord(7, 30, 51)));
		}

		[Fact]
		public async Task ReturnsTheTilesBytes()
		{
			var server = new FakeServer { ["https://tiles.test/v4/3/1/2.mvt?key=secret"] = Ok(Bytes("tile")) };
			using var source = new UrlTileSource(Template, 0, 15, new HttpClient(server));

			Assert.Equal(Bytes("tile"), await source.GetTileAsync(new TileCoord(3, 1, 2)));
		}

		[Fact]
		public async Task UnzipsATileServedGzippedWithoutSayingSo()
		{
			var server = new FakeServer { ["https://tiles.test/v4/0/0/0.mvt?key=secret"] = Ok(Gzip(Bytes("world"))) };
			using var source = new UrlTileSource(Template, 0, 15, new HttpClient(server));

			Assert.Equal(Bytes("world"), await source.GetTileAsync(new TileCoord(0, 0, 0)));
		}

		[Theory]
		[InlineData(HttpStatusCode.NotFound)]
		[InlineData(HttpStatusCode.NoContent)]
		public async Task AMissingTileIsNull(HttpStatusCode status)
		{
			var server = new FakeServer { ["https://tiles.test/v4/2/1/1.mvt?key=secret"] = new HttpResponseMessage(status) };
			using var source = new UrlTileSource(Template, 0, 15, new HttpClient(server));

			Assert.Null(await source.GetTileAsync(new TileCoord(2, 1, 1)));
		}

		[Fact]
		public async Task AnEmptyBodyIsNull()
		{
			var server = new FakeServer { ["https://tiles.test/v4/2/1/1.mvt?key=secret"] = Ok([]) };
			using var source = new UrlTileSource(Template, 0, 15, new HttpClient(server));

			Assert.Null(await source.GetTileAsync(new TileCoord(2, 1, 1)));
		}

		[Fact]
		public async Task ATileOutsideTheZoomRangeIsNullWithoutARequest()
		{
			var server = new FakeServer();
			using var source = new UrlTileSource(Template, 2, 15, new HttpClient(server));

			Assert.Null(await source.GetTileAsync(new TileCoord(1, 0, 0)));
			Assert.Null(await source.GetTileAsync(new TileCoord(16, 0, 0)));
			Assert.Equal(0, server.Requests);
		}

		[Fact]
		public async Task AServerErrorThrowsAndNamesTheTileButNotTheKey()
		{
			var server = new FakeServer { ["https://tiles.test/v4/4/2/3.mvt?key=secret"] = new HttpResponseMessage(HttpStatusCode.Unauthorized) };
			using var source = new UrlTileSource(Template, 0, 15, new HttpClient(server));

			var error = await Assert.ThrowsAsync<HttpRequestException>(() => source.GetTileAsync(new TileCoord(4, 2, 3)).AsTask());
			Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
			Assert.Contains("4/2/3", error.Message);
			Assert.DoesNotContain("secret", error.Message);
		}

		[Theory]
		[InlineData("https://tiles.test/{z}/{x}.mvt", 0, 15)]
		[InlineData(Template, 5, 4)]
		[InlineData(Template, 0, 32)]
		public void RejectsABadTemplateOrZoomRange(string template, int minZoom, int maxZoom) =>
			Assert.ThrowsAny<ArgumentException>(() => new UrlTileSource(template, minZoom, maxZoom, new HttpClient(new FakeServer())));

		[Fact]
		public async Task ReadsItsAddressAndZoomsFromTileJson()
		{
			var server = new FakeServer
			{
				["https://api.test/tiles/v4.json?key=secret"] = Ok(Bytes(
					"""{"tilejson":"3.0.0","tiles":["https://api.test/tiles/v4/{z}/{x}/{y}.mvt?key=secret"],"minzoom":0,"maxzoom":15}""")),
			};
			using var source = await UrlTileSource.FromTileJsonAsync("https://api.test/tiles/v4.json?key=secret", new HttpClient(server));

			Assert.Equal("https://api.test/tiles/v4/{z}/{x}/{y}.mvt?key=secret", source.UrlTemplate);
			Assert.Equal(0, source.MinZoom);
			Assert.Equal(15, source.MaxZoom);
		}

		[Fact]
		public async Task ATileJsonThatCantBeFetchedThrows()
		{
			var server = new FakeServer { ["https://api.test/tiles/v4.json?key=bad"] = new HttpResponseMessage(HttpStatusCode.Forbidden) };

			var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
				UrlTileSource.FromTileJsonAsync("https://api.test/tiles/v4.json?key=bad", new HttpClient(server)));
			Assert.DoesNotContain("key=bad", error.Message);
		}

		private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

		private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

		private static byte[] Gzip(byte[] data)
		{
			using var output = new MemoryStream();
			using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
				gzip.Write(data);
			return output.ToArray();
		}

		// Answers each address it was given; anything else is a 404. Counts the requests it sees.
		private sealed class FakeServer : HttpMessageHandler
		{
			private readonly Dictionary<string, HttpResponseMessage> _answers = new();

			public HttpResponseMessage this[string url] { set => _answers[url] = value; }

			public int Requests { get; private set; }

			protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			{
				Requests++;
				return Task.FromResult(_answers.TryGetValue(request.RequestUri!.ToString(), out var answer)
					? answer
					: new HttpResponseMessage(HttpStatusCode.NotFound));
			}
		}
	}
}
