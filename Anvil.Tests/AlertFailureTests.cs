using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Anvil.Tests.TemporalPanePersistenceTests;

namespace Anvil.Tests
{
	/// <summary>
	/// A watch or warning fetch that fails (2026-12-15): it is tried again within seconds instead of minutes, the card doesn't claim
	/// "No active watches" (or warnings) when nothing has ever loaded, and a later failure keeps what is already there.
	/// </summary>
	public class AlertFailureTests
	{
		private sealed class InlineDispatcher : IDispatcher
		{
			public void Post(Action action) => action();
		}

		// Answers each fetch in turn; the last answer repeats. A null answer throws, as a timeout did.
		private sealed class FakeWatchService(params SpcWatchFetchResult?[] answers) : ISpcWatchService
		{
			private int _next;
			public int Fetches => _next;
			public string CacheDirectory => "";
			public string WatchesUrl => "https://test/watches.geojson";

			public Task<SpcWatchFetchResult> RefreshAsync(System.Threading.CancellationToken cancellationToken = default)
			{
				var answer = answers[Math.Min(_next, answers.Length - 1)];
				_next++;
				return answer is null ? throw new TaskCanceledException("timed out") : Task.FromResult(answer);
			}
		}

		private static readonly SpcWatchFetchResult Failure = new(SpcWatchFetchStatus.FailedCacheKept, Message: "no answer");
		private static readonly SpcWatchFetchResult TwoWatches = new(SpcWatchFetchStatus.Updated, ActiveCount: 2, FloodCount: 2);
		private static readonly SpcWatchFetchResult NoWatches = new(SpcWatchFetchStatus.Updated);

		private static WatchesViewModel Watches(ISpcWatchService service, LiveFeedChannel channel) =>
			new(Null<IMapService>.Create(), service, new InlineDispatcher(), NullLogger<WatchesViewModel>.Instance, channel);

		private static LiveFeedChannel Channel(bool live) =>
			new(LiveFeedKind.Watches, () => live, () => TimeSpan.FromMinutes(2));

		// Lets the loop finish the cycle it was just given.
		private static async Task Until(Func<bool> done)
		{
			for (var i = 0; i < 200 && !done(); i++) { await Task.Delay(10); }
			Assert.True(done());
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void A_failed_fetch_retries_soon_then_returns_to_the_normal_schedule(bool live)
		{
			var status = new FeedStatus(LayerOrder.Watches, "Watches", null);
			var channel = Channel(live);
			var normal = live ? LiveFeedKinds.LiveSafetyInterval : TimeSpan.FromMinutes(2);

			foreach (var seconds in new[] { 5, 15, 30 })
			{
				status.Failed();
				Assert.Equal(TimeSpan.FromSeconds(seconds), channel.Schedule(status, failed: true));
				Assert.StartsWith("Watches failed · retry ", status.Line);
				Assert.Equal("The last check failed, trying again", status.EveryHint);
			}
			Assert.Equal(normal, channel.Schedule(status, failed: true)); // a long outage isn't hammered
			Assert.Equal(normal, channel.Schedule(status));               // one that worked...
			Assert.Equal(TimeSpan.FromSeconds(5), channel.Schedule(status, failed: true)); // ...starts the count over
		}

		[Fact]
		public void A_retry_is_never_later_than_the_poll()
		{
			var status = new FeedStatus(LayerOrder.Warnings, "Warnings", null);
			var channel = new LiveFeedChannel(LiveFeedKind.Warnings, () => false, () => TimeSpan.FromSeconds(15));
			foreach (var seconds in new[] { 5, 15, 15 })
			{
				Assert.Equal(TimeSpan.FromSeconds(seconds), channel.Schedule(status, failed: true));
			}
		}

		[Fact]
		public void A_failure_does_not_use_up_a_products_rechecks()
		{
			var status = new FeedStatus(LayerOrder.Watches, "Watches", null);
			var channel = Channel(live: true);
			channel.Trigger();
			Assert.Equal(TimeSpan.FromSeconds(5), channel.Schedule(status, failed: true));
			foreach (var gap in LiveFeedKinds.ChaseDelays) { Assert.Equal(gap, channel.Schedule(status)); }
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)] // thrown, as a timeout was
		public async Task Nothing_loaded_yet_reads_unavailable_until_a_fetch_works(bool thrown)
		{
			var channel = Channel(live: true);
			var service = new FakeWatchService(thrown ? null : Failure, TwoWatches);
			var watches = Watches(service, channel);

			watches.StartBackgroundRefresh();
			await Until(() => watches.CardFooter.Length > 0);
			Assert.Equal("Watches unavailable", watches.CardHeadline);
			Assert.Null(watches.LastUpdated); // the map's cue to draw no earlier run's file
			Assert.Equal(FeedState.Failed, watches.Status.State);

			channel.Wake(); // rather than sit out the 5 s
			await Until(() => watches.LastUpdated is not null);
			Assert.Equal("2 active watches", watches.CardHeadline);
			watches.Shutdown();
		}

		[Fact]
		public async Task A_later_failure_keeps_what_is_loaded()
		{
			var channel = Channel(live: true);
			var watches = Watches(new FakeWatchService(TwoWatches, Failure), channel);

			watches.StartBackgroundRefresh();
			await Until(() => watches.LastUpdated is not null);
			channel.Wake();
			await Until(() => watches.CardFooter.Length > 0);
			Assert.Equal("2 active watches", watches.CardHeadline);
			Assert.NotNull(watches.LastUpdated);
			watches.Shutdown();
		}

		[Fact]
		public async Task A_fetch_that_found_none_still_says_so()
		{
			var watches = Watches(new FakeWatchService(NoWatches), Channel(live: true));
			watches.StartBackgroundRefresh();
			await Until(() => watches.LastUpdated is not null);
			Assert.Equal("No active watches", watches.CardHeadline);
			watches.Shutdown();
		}

		// The warnings' stand-in: a null answer throws, as a timeout did.
		private sealed class FakeWarningService(params WarningFetchResult?[] answers) : IWarningService
		{
			private int _next;
			public string CacheDirectory => "";
			public string WarningsUrl => "https://test/warnings.geojson";

			public Task<WarningFetchResult> RefreshAsync(System.Threading.CancellationToken cancellationToken = default)
			{
				var answer = answers[Math.Min(_next++, answers.Length - 1)];
				return answer is null ? throw new TaskCanceledException("timed out") : Task.FromResult(answer);
			}
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public async Task Warnings_read_unavailable_until_a_fetch_works_then_keep_what_loaded(bool thrown)
		{
			var failure = thrown ? null : new WarningFetchResult(WarningFetchStatus.FailedCacheKept, Message: "no answer");
			var channel = new LiveFeedChannel(LiveFeedKind.Warnings, () => true, () => TimeSpan.FromSeconds(30));
			var service = new FakeWarningService(failure, new WarningFetchResult(WarningFetchStatus.Updated, ActiveCount: 1, TornadoCount: 1), failure);
			var warnings = new WarningsViewModel(Null<IMapService>.Create(), service, new InlineDispatcher(),
				NullLogger<WarningsViewModel>.Instance, channel);

			warnings.StartBackgroundRefresh();
			await Until(() => warnings.CardFooter.Length > 0);
			Assert.Equal("Warnings unavailable", warnings.CardHeadline);
			Assert.Equal("Warnings unavailable", warnings.HeaderSquareTip);
			Assert.Null(warnings.LastUpdated); // the map's cue to draw no earlier run's file
			await Until(() => warnings.Status.Every == "retry"); // trying again within seconds, though live

			channel.Wake();
			await Until(() => warnings.LastUpdated is not null && warnings.Status.State == FeedState.Ok);
			Assert.Equal("1 active warning", warnings.CardHeadline);

			channel.Wake();
			await Until(() => warnings.CardFooter.Length > 0);
			Assert.Equal("1 active warning", warnings.CardHeadline);
			Assert.Equal("Highest warning in effect: Tornado (1)", warnings.HeaderSquareTip);
			warnings.Shutdown();
		}

		[Theory]
		[InlineData("2026-12-15T12:00:00Z", true)]  // before its expiration: an empty feed is doubtful
		[InlineData("2026-12-16T02:00:00Z", false)] // after it: an empty feed is believable
		public void A_last_runs_file_only_casts_doubt_while_its_watches_last(string now, bool expected)
		{
			const string cached = """
				{"type":"FeatureCollection","features":[
				 {"type":"Feature","geometry":null,"properties":{"phenom":"FA","expiration":"2026-12-16T00:00:00+00:00"}}
				]}
				""";
			Assert.Equal(expected, SpcWatchService.AnyStillInEffect(cached, DateTimeOffset.Parse(now)));
			Assert.False(SpcWatchService.AnyStillInEffect("""{"type":"FeatureCollection","features":[]}""", DateTimeOffset.Parse(now)));
		}
	}
}
