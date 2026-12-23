using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Oklahoma outbreak of 2026-12-22 replayed (bugs.md S51): the NWS active list came back minutes old three times and
	/// once lost a warning that was being updated, and Anvil took live tornado warnings off the map. Each test runs the whole
	/// <see cref="WarningService.RefreshAsync"/> with scripted answers and reads the file the map draws. Important: do not
	/// shorten these to ApplyFetch calls. The bug sat in what RefreshAsync passed to it, where the merge tests could not see it.
	/// </summary>
	public sealed class WarningFeedGapTests : IDisposable
	{
		// Local (CST) times of that evening, as the health log has them.
		private static DateTimeOffset At(int hour, int minute, int second = 0) =>
			new(2026, 12, 22, hour, minute, second, TimeSpan.FromHours(-6));

		private sealed record Alert(string Id, int Etn, string Action, DateTimeOffset Sent, DateTimeOffset Ends, DateTimeOffset? Expires = null);

		private static readonly Alert New115 = new("115-new", 115, "NEW", At(17, 29), At(18, 0));
		private static readonly Alert Con115 = new("115-con", 115, "CON", At(17, 40), At(18, 0));
		private static readonly Alert New116 = new("116-new", 116, "NEW", At(17, 42), At(18, 15));
		private static readonly Alert Con116 = new("116-con", 116, "CON", At(17, 54), At(18, 15));
		private static readonly Alert Can116 = new("116-can", 116, "CAN", At(17, 54), At(18, 15));
		private static readonly Alert New117 = new("117-new", 117, "NEW", At(17, 52), At(18, 15));
		private static readonly Alert New122 = new("122-new", 122, "NEW", At(18, 26), At(19, 15));
		private static readonly Alert Can122 = new("122-can", 122, "CAN", At(19, 5), At(19, 15));
		private static readonly Alert New124 = new("124-new", 124, "NEW", At(18, 47), At(19, 15));
		private static readonly Alert Con124 = new("124-con", 124, "CON", At(19, 5), At(19, 15));
		private static readonly Alert Can124 = new("124-can", 124, "CAN", At(19, 5), At(19, 15));
		private static readonly Alert Exp124 = new("124-exp", 124, "EXP", At(19, 9), At(19, 15), At(19, 19));

		private readonly string _folder = "Test-Warnings-" + Guid.NewGuid().ToString("N");
		private readonly Answers _nws = new();
		private readonly WarningService _service;
		private DateTimeOffset _now;
		private string? _message; // the last refresh's, for the app log

		public WarningFeedGapTests() => _service = new WarningService(_folder, _nws, () => _now);

		public void Dispose()
		{
			try { Directory.Delete(_service.CacheDirectory, recursive: true); } catch (IOException) { }
		}

		// One refresh at a time of the evening: what the active list holds, and what the alert history holds (null = it fails).
		private async Task<string[]> Refresh(DateTimeOffset now, Alert[] active, Alert[]? history)
		{
			_now = now;
			_nws.Active = Body(active);
			_nws.History = history is null ? null : Body(history);
			var result = await _service.RefreshAsync();
			Assert.Equal(WarningFetchStatus.Updated, result.Status);
			_message = result.Message;
			var drawn = JsonNode.Parse(File.ReadAllText(Path.Combine(_service.CacheDirectory, WarningService.CacheFileName)))!["features"]!
				.AsArray().Select(f => f!["properties"]!["cap_id"]!.GetValue<string>()).Order().ToArray();
			Assert.Equal(drawn.Length, result.ActiveCount);
			return drawn;
		}

		[Fact]
		public async Task An_outdated_list_takes_no_warning_off_the_map_and_brings_no_old_version_back() // 17:52:00
		{
			await Refresh(At(17, 51, 50), [Con115, New116], []);
			var drawn = await Refresh(At(17, 52, 0), [New115], [New115, Con115, New116]);
			Assert.Equal(["115-con", "116-new"], drawn);
		}

		[Fact]
		public async Task A_live_warning_stays_when_the_history_cannot_be_read() // 17:55:48
		{
			await Refresh(At(17, 55, 34), [Con115, Con116, New117], []);
			Assert.Equal(["115-con", "116-con", "117-new"], await Refresh(At(17, 55, 48), [New115], null));
			// However long the list leaves them out: 117 is in effect until 18:15.
			Assert.Equal(["116-con", "117-new"], await Refresh(At(18, 14), [], null));
		}

		[Fact]
		public async Task A_warning_being_updated_goes_straight_to_its_new_version() // 19:06:07
		{
			await Refresh(At(19, 5, 51), [New124], []);
			// NWS cancelled part of it and continued the rest; the list had neither version for 22 seconds.
			Assert.Equal(["124-con"], await Refresh(At(19, 6, 7), [], [New124, Can124, Con124]));
			Assert.Equal(["124-con"], await Refresh(At(19, 6, 29), [Con124], []));
		}

		[Fact]
		public async Task Cancelling_part_of_a_warning_keeps_the_rest()
		{
			await Refresh(At(17, 53), [New116], []);
			Assert.Equal(["116-con"], await Refresh(At(17, 55), [Can116, Con116], []));
		}

		[Fact]
		public async Task A_continuation_that_arrives_after_its_partial_cancellation_brings_the_warning_back()
		{
			await Refresh(At(17, 53), [New116], []);
			Assert.Empty(await Refresh(At(17, 54, 10), [], [New116, Can116]));
			Assert.Equal(["116-con"], await Refresh(At(17, 54, 30), [Con116], []));
		}

		[Fact]
		public async Task A_cancelled_warning_goes_at_once_and_an_outdated_list_cannot_bring_it_back() // 122, 19:05
		{
			await Refresh(At(19, 5), [New122, New124], []);
			Assert.Equal(["124-new"], await Refresh(At(19, 5, 30), [New124], [New122, Can122, New124]));
			Assert.Null(_message); // an ordinary cancellation is not a bad list
			Assert.Equal(["124-new"], await Refresh(At(19, 6), [New122, New124], []));
			Assert.NotNull(_message);
		}

		[Fact]
		public async Task A_warning_goes_at_its_end_time_whether_or_not_the_list_still_has_it()
		{
			await Refresh(At(19, 9, 30), [Exp124], []);
			// The "expires" of its last statement is 19:19, but the warning itself ended at 19:15.
			Assert.Equal(["124-exp"], await Refresh(At(19, 14), [], null));
			Assert.Empty(await Refresh(At(19, 17, 30), [Exp124], []));
		}

		[Fact]
		public async Task Empty_lists_clear_nothing_that_is_still_in_effect()
		{
			await Refresh(At(17, 55), [Con116, New117], []);
			for (var second = 10; second < 60; second += 10)
				Assert.Equal(["116-con", "117-new"], await Refresh(At(17, 55, second), [], [New116, Can116, Con116, New117]));
		}

		[Fact]
		public async Task The_history_is_asked_only_when_a_warning_is_missing()
		{
			await Refresh(At(17, 53), [New116], []);
			await Refresh(At(17, 55), [Con116], []);
			Assert.Equal(0, _nws.HistoryRequests);
			await Refresh(At(17, 56), [], []);
			Assert.Equal(1, _nws.HistoryRequests);
		}

		[Fact]
		public async Task The_health_log_calls_a_bad_list_a_feed_gap()
		{
			await Refresh(At(17, 51, 50), [Con115, New116], []);
			await Refresh(At(17, 52, 0), [New115], []);
			await Refresh(At(17, 52, 28), [Con115, New116], []);
			var log = Directory.GetFiles(_service.CacheDirectory, "warnings-health-*.jsonl").Single();
			var lines = File.ReadAllLines(log).Select(l => JsonNode.Parse(l)!).ToList();
			Assert.Equal(["OK", "FEED_GAP", "OK"], lines.Select(l => l["Verdict"]!.GetValue<string>()));
			// Enough to settle the next one from the log alone: every id in the list, and the list's own time.
			Assert.Equal(["115-new"], lines[1]["PrimaryIds"]!.AsArray().Select(i => i!.GetValue<string>()));
			Assert.NotNull(lines[1]["ListUpdated"]);
		}

		private static string Body(IEnumerable<Alert> alerts) => new JsonObject
		{
			["type"] = "FeatureCollection",
			["updated"] = "2026-12-22T23:52:00+00:00",
			["features"] = new JsonArray(alerts.Select(a => (JsonNode)new JsonObject
			{
				["type"] = "Feature",
				["geometry"] = JsonNode.Parse("""{"type":"Polygon","coordinates":[[[-98,35],[-97,35],[-97,36],[-98,36],[-98,35]]]}"""),
				["properties"] = new JsonObject
				{
					["id"] = a.Id,
					["event"] = "Tornado Warning",
					["sent"] = a.Sent.ToString("yyyy-MM-ddTHH:mm:sszzz"),
					["expires"] = (a.Expires ?? a.Ends).ToString("yyyy-MM-ddTHH:mm:sszzz"),
					["parameters"] = new JsonObject
					{
						["VTEC"] = new JsonArray($"/O.{a.Action}.KOUN.TO.W.{a.Etn:0000}.000000T0000Z-{a.Ends.UtcDateTime:yyMMdd'T'HHmm'Z'}/"),
					},
				},
			}).ToArray()),
		}.ToJsonString();

		// The three addresses a refresh asks: the active list, the alert history, and the map service it is checked against.
		private sealed class Answers : HttpMessageHandler
		{
			public string Active { get; set; } = "";
			public string? History { get; set; }
			public int HistoryRequests { get; private set; }

			protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
			{
				var url = request.RequestUri!;
				string? body;
				if (url.Host != "api.weather.gov") body = """{"type":"FeatureCollection","features":[]}""";
				else if (url.AbsolutePath == "/alerts/active") body = Active;
				else
				{
					HistoryRequests++;
					body = History;
				}
				return Task.FromResult(body is null
					? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
					: new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/geo+json") });
			}
		}
	}
}
