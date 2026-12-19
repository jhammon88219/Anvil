using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// A radar download that goes silent mid-body must FAIL, not wait forever: after a network outage four chunk downloads
	/// hung for five hours and held the loop gate, so live polls and archive refreshes both stopped (docs/bugs.md S48).
	/// Real sockets, because the gap is in what HttpClient.Timeout covers.
	/// </summary>
	public class StalledDownloadTests
	{
		private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10); // a hang fails the test instead of the run

		// Answers one request with the headers for `total` bytes, then whatever `body` writes.
		private static async Task ServeAsync(TcpListener listener, string status, int total, Func<NetworkStream, Task> body)
		{
			using var client = await listener.AcceptTcpClientAsync();
			var stream = client.GetStream();
			await stream.ReadAsync(new byte[4096]);
			await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Length: {total}\r\n\r\n"));
			await body(stream);
		}

		private static Task WithServerAsync(int total, Func<NetworkStream, Task> body, Func<HttpResponseMessage, Task> check) =>
			WithServerAsync("200 OK", total, body, async (http, url) =>
			{
				using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
				await check(response);
			});

		private static async Task WithServerAsync(string status, int total, Func<NetworkStream, Task> body, Func<HttpClient, Uri, Task> check)
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			try
			{
				var serving = ServeAsync(listener, status, total, body);
				using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
				await check(http, new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/"));
				_ = serving.ContinueWith(t => t.Exception, TaskScheduler.Default); // the client hanging up first is fine
			}
			finally
			{
				listener.Stop();
			}
		}

		private static async Task HalfThenSilence(NetworkStream s)
		{
			await s.WriteAsync(new byte[500]);
			await Task.Delay(Guard);
		}

		[Fact]
		public Task A_body_that_goes_silent_fails_as_a_dropped_connection() =>
			WithServerAsync(1000, HalfThenSilence, async response =>
			{
				var read = Level2RadarService.ReadBodyAsync(response.Content, default, TimeSpan.FromMilliseconds(300));
				var ex = await Assert.ThrowsAsync<IOException>(() => read.WaitAsync(Guard / 2));
				Assert.Contains("stalled", ex.Message);
				Assert.True(Level2RadarService.IsTransientFetchFailure(ex, default)); // so an archive fetch retries it
			});

		// The outlook files are copied straight to disk rather than read by ReadBodyAsync.
		[Fact]
		public Task A_copy_to_disk_that_goes_silent_fails_too() =>
			WithServerAsync(1000, HalfThenSilence, async response =>
			{
				await using var body = new StallDeadlineStream(await response.Content.ReadAsStreamAsync(), TimeSpan.FromMilliseconds(300));
				await Assert.ThrowsAsync<IOException>(() => body.CopyToAsync(new MemoryStream()).WaitAsync(Guard / 2));
			});

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public Task An_offline_map_part_that_goes_silent_fails(bool reportsProgress) =>
			WithServerAsync("206 Partial Content", 1000, HalfThenSilence, async (http, url) =>
			{
				var source = new HttpPmtilesSource(http, url, TimeSpan.FromMilliseconds(300));
				var read = reportsProgress ? source.ReadAsync(0, 1000, _ => { }, default) : source.ReadAsync(0, 1000, default);
				await Assert.ThrowsAsync<IOException>(() => read.WaitAsync(Guard / 2));
			});

		[Fact]
		public Task Our_own_cancel_is_still_a_cancel() =>
			WithServerAsync(1000, HalfThenSilence, async response =>
			{
				using var cts = new CancellationTokenSource(200);
				var read = Level2RadarService.ReadBodyAsync(response.Content, cts.Token, TimeSpan.FromSeconds(30));
				await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(Guard / 2));
			});

		[Fact]
		public Task A_slow_body_that_keeps_moving_is_never_cut_off()
		{
			var data = Enumerable.Range(0, 1000).Select(i => (byte)i).ToArray();
			return WithServerAsync(data.Length, async s =>
			{
				for (var i = 0; i < data.Length; i += 100) // 10 pieces, ~2 s in all: well past the 1 s stall deadline
				{
					await s.WriteAsync(data.AsMemory(i, 100));
					await Task.Delay(200);
				}
			}, async response =>
				Assert.Equal(data, await Level2RadarService.ReadBodyAsync(response.Content, default, TimeSpan.FromSeconds(1)).WaitAsync(Guard)));
		}
	}
}
