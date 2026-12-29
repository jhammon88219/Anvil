using System;
using System.Linq;
using Anvil.Models;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// PastCast's Activity section - what the LOADED EVENT downloaded (LAYER, RESULT, SOURCE, idea A): a layer row's
	/// states and Retry, the one summary line (both states), the rows' layer order, and the radar row's wording.
	/// </summary>
	public class PastActivityTests
	{
		private static PastLayerStatus Row(string id, string name) => new(id, name, "IEM");

		private static TemporalActivityViewModel Past(params PastLayerStatus[] rows) =>
			new(null, Array.Empty<FeedStatus>(), pastLayers: rows);

		[Fact]
		public void A_row_reads_each_state()
		{
			var r = Row(LayerOrder.Reports, "Storm reports");
			Assert.Equal("—", r.ResultText);
			r.Loading();
			Assert.Equal(PastLayerState.Loading, r.State);
			r.Loaded("214 reports that day");
			Assert.True(r.IsIn);
			r.Empty();
			Assert.Equal("none in window", r.ResultText);
			Assert.True(r.IsIn);
			r.Failed("SPC didn't answer");
			Assert.StartsWith("failed ", r.ResultText);
			Assert.Equal("SPC didn't answer", r.Reason);
			Assert.False(r.IsIn);
			r.Idle();
			Assert.Equal(string.Empty, r.Reason); // a new state never keeps an old failure's words
		}

		[Fact]
		public void Retry_shows_only_on_a_failed_row_with_an_owner_and_runs_it()
		{
			var r = Row(LayerOrder.Damage, "Damage surveys");
			r.Failed(null);
			Assert.False(r.CanRetry); // no owner hook yet
			var runs = 0;
			r.OnRetry(() => runs++);
			Assert.True(r.CanRetry);
			r.Retry();
			Assert.Equal(1, runs);
			r.Loaded("12 tracks");
			Assert.False(r.CanRetry);
			r.Retry();
			Assert.Equal(1, runs); // a loaded row never refetches
		}

		[Fact]
		public void The_summary_follows_the_load()
		{
			var radar = Row(LayerOrder.Radar, "Radar");
			var damage = Row(LayerOrder.Damage, "Damage surveys");
			var cells = Row(LayerOrder.Cells, "Storm cells");
			var vm = Past(radar, damage, cells);
			Assert.Equal("Load an event to see what it downloads", vm.Summary);
			Assert.True(vm.HasContent);
			Assert.False(vm.HasFeedTable);

			radar.Loading("10 of 96 frames");
			damage.Loading();
			cells.Loaded("412 cells");
			Assert.Equal("Loading · 1 of 3 layers in", vm.Summary);

			radar.Loaded("96 frames");
			damage.Empty();
			Assert.Equal("All 3 layers loaded", vm.Summary);
			Assert.False(vm.SummaryHasFailure);

			damage.Failed(null);
			Assert.Equal("2 of 3 layers loaded · Damage surveys failed", vm.Summary);
			Assert.True(vm.SummaryHasFailure);

			cells.Failed(null);
			Assert.Equal("1 of 3 layers loaded · 2 failed: Damage surveys, Storm cells", vm.Summary);
		}

		[Fact]
		public void The_line_offers_retry_once_nothing_is_loading_and_retries_only_what_failed()
		{
			var radar = Row(LayerOrder.Radar, "Radar");
			var damage = Row(LayerOrder.Damage, "Damage surveys");
			var cells = Row(LayerOrder.Cells, "Storm cells");
			var (damageRuns, cellRuns) = (0, 0);
			damage.OnRetry(() => { damageRuns++; damage.Loading(); });
			cells.OnRetry(() => cellRuns++);
			var vm = Past(radar, damage, cells);
			Assert.Equal(PastLayerState.Waiting, vm.LoadState);

			radar.Loading();
			damage.Failed(null);
			cells.Loaded("412 cells");
			Assert.Equal(PastLayerState.Loading, vm.LoadState);
			Assert.False(vm.CanRetry);

			radar.Loaded("96 frames");
			Assert.Equal(PastLayerState.Failed, vm.LoadState);
			Assert.True(vm.CanRetry);
			Assert.Equal("1 of 3 layers failed", vm.ShortSummary);

			vm.RetryFailed();
			Assert.Equal((1, 0), (damageRuns, cellRuns));
			Assert.False(vm.CanRetry);
			damage.Loaded("12 tracks");
			Assert.Equal(PastLayerState.Loaded, vm.LoadState);
			Assert.Equal(vm.Summary, vm.ShortSummary);

			radar.Failed(null);
			Assert.False(vm.CanRetry); // the radar is loaded again from the Timeframe card
		}

		[Fact]
		public void Not_shown_counts_as_in()
		{
			var outlook = Row(LayerOrder.Outlook, "SPC outlook");
			var reports = Row(LayerOrder.Reports, "Storm reports");
			var vm = Past(outlook, reports);
			outlook.Off();
			reports.Loaded("3 reports that day");
			Assert.Equal("All 2 layers loaded", vm.Summary);
		}

		[Fact]
		public void Rows_follow_pastcasts_layer_order_and_a_repeated_id_is_harmless()
		{
			var radar = Row(LayerOrder.Radar, "Radar");
			var cells = Row(LayerOrder.Cells, "Storm cells");
			var damage = Row(LayerOrder.Damage, "Damage surveys");
			var vm = Past(radar, cells, damage);
			vm.ApplyLayerOrder(new[] { LayerOrder.Damage, LayerOrder.Radar, LayerOrder.Damage, LayerOrder.Cells });
			Assert.Equal(new[] { damage, radar, cells }, vm.PastLayers);
		}

		[Fact]
		public void The_title_carries_the_event()
		{
			var vm = Past(Row(LayerOrder.Radar, "Radar"));
			vm.SetEvent("KTLX, May 20, 2013", "2:30 to 4:30 PM");
			Assert.Equal("KTLX, May 20, 2013", vm.EventLine);
			Assert.Equal("KTLX, May 20, 2013 · 2:30 to 4:30 PM", vm.EventTitle);
			vm.SetEvent("KTLX");
			Assert.Equal("KTLX", vm.EventTitle); // no window, no dangling dot
		}

		[Fact]
		public void The_event_is_the_site_the_day_and_the_times()
		{
			var day = LoopHoldingGateViewModel.EventDayOf("KMVX", new DateTimeOffset(2025, 6, 20, 17, 0, 0, TimeSpan.Zero));
			Assert.Equal("KMVX, Jun 20, 2025", day);
			var times = LoopHoldingGateViewModel.EventTimesOf(new DateTimeOffset(2025, 6, 20, 17, 0, 0, TimeSpan.Zero), 120);
			Assert.Contains(" to ", times);
			Assert.DoesNotContain("\u2013", times);
			Assert.Equal(string.Empty, LoopHoldingGateViewModel.EventTimesOf(null, 120));
			Assert.Equal("KTLX", LoopHoldingGateViewModel.EventDayOf("KTLX", null));
		}

		[Theory]
		[InlineData(0, 0, "finding volumes…")]
		[InlineData(61, 96, "61 of 96 frames")]
		public void Radar_row_counts_built_frames(int built, int total, string expected) =>
			Assert.Equal(expected, PastRadarLoadRow.LoadingText(built, total));

		[Fact]
		public void Counts_read_as_words()
		{
			Assert.Equal("1 report", PastLayerStatus.Count(1, "report", "reports"));
			Assert.Equal("214 reports", PastLayerStatus.Count(214, "report", "reports"));
		}

		[Fact]
		public void Nowcast_activity_has_no_past_table()
		{
			var vm = new TemporalActivityViewModel(null, new[] { new FeedStatus(LayerOrder.Warnings, "Warnings", null) });
			Assert.False(vm.HasPastLayers);
			Assert.True(vm.HasFeedTable);
			Assert.Equal("Warnings starting", vm.Summary); // one feed is named
		}
	}
}
