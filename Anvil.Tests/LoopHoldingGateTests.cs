using System;
using System.Threading.Tasks;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;
using static Anvil.Tests.TemporalPanePersistenceTests;

namespace Anvil.Tests
{
	/// <summary>
	/// The loop holding gate's state machine (<see cref="LoopHoldingGateViewModel"/>): it raises on a load, reports
	/// only once the load's loop has begun, releases on Complete, offers the escape through a confirm, and a Cancel
	/// owns the gate until its popup is acknowledged - a load that bails meanwhile can't hide it.
	/// </summary>
	public class LoopHoldingGateTests
	{
		private static Anvil.Models.RadarVolume Vol(Anvil.Models.RadarVolumeSource source, long bytes, long fetchMs = 0) =>
			new("u", new Anvil.Models.RadarSite("KTLX", "Norman", 35.3, -97.3), DateTimeOffset.UnixEpoch, Source: source)
			{ NetworkBytes = bytes, FetchMs = fetchMs };

		private static (LoopHoldingGateViewModel Gate, int[] Cancels) NewGate()
		{
			var cancels = new int[1];
			var gate = new LoopHoldingGateViewModel(() => { cancels[0]++; return Task.CompletedTask; });
			return (gate, cancels);
		}

		[Theory]
		[InlineData(2, "Almost done")]
		[InlineData(18, "About 20 s left")]
		[InlineData(59, "About 60 s left")]
		[InlineData(75, "About 1 min left")]
		[InlineData(200, "About 3 min left")]
		public void Time_left_reads_plainly(double seconds, string expected) =>
			Assert.Equal(expected, LoopHoldingGateViewModel.TimeLeft(seconds));

		// Option B (2026-12-07): the reasons come from THIS load's numbers, and the slower step wears the pill.
		[Fact]
		public void Reasons_follow_the_load()
		{
			var (gate, _) = NewGate();
			long now = 0, bytes = 0;
			gate.NowMs = () => now;
			gate.TotalBytes = () => bytes;
			gate.Begin("KTLX", "x");
			gate.Arm();
			Assert.Equal("Measuring…", gate.TimeLeftText);

			// 4 s in: 2 network frames of 5 MB (10 MB at 2.5 MB/s), 1 cached, 2 built; downloads lead by a lot.
			gate.NoteFrame(0, Vol(Anvil.Models.RadarVolumeSource.Network, 5_000_000));
			gate.NoteFrame(1, Vol(Anvil.Models.RadarVolumeSource.Network, 5_000_000));
			gate.NoteFrame(2, Vol(Anvil.Models.RadarVolumeSource.CachedTilt, 0));
			now = 1_000;
			gate.Report(20, 1, 1);
			now = 4_000;
			bytes = 10_000_000;
			gate.Report(20, 10, 2);
			gate.ReportCells(new double[20], new double[20], 3, 1, null, null);

			Assert.Equal("10 MB so far, at your 2.5 MB/s", gate.DownloadReason);
			Assert.Equal("5.0 MB each, from NOAA's archive", gate.ScanSizeReason);
			Assert.Equal("1 from your cache", gate.ScanSizeNote);
			Assert.Equal("1 frame at a time on your computer", gate.BuildReason);
			Assert.Equal("7 waiting", gate.BuildNote);
			Assert.True(gate.IsBuildSlowest); // 18 frames at 2 per 3 s outlasts 10 frames at 5 MB / 2.5 MB/s
			Assert.False(gate.IsDownloadSlowest);
			Assert.StartsWith("About", gate.TimeLeftText);

			// Done: the panel stays up as a summary; the pill keeps its last live pick.
			now = 9_000;
			bytes = 20_000_000;
			gate.Report(20, 20, 20);
			gate.Complete();
			Assert.Equal("Finished", gate.TimeLeftText);
			Assert.Equal("All 20 MB in, at your 2.2 MB/s", gate.DownloadReason);
			Assert.Equal("All 20 frames built on your computer", gate.BuildReason);
			Assert.True(gate.IsBuildSlowest);
		}

		[Fact]
		public void Begin_always_raises_the_gate()
		{
			// No opt-out since 2026-10-10: every PastCast load is held.
			var (on, _) = NewGate();
			on.Begin("KTBW", "KTBW · Sep 28, 2022");
			Assert.True(on.IsShown);
			Assert.Equal("Finding volumes…", on.DownloadedText);
		}

		[Fact]
		public void Progress_and_release_wait_for_the_loop_to_begin()
		{
			var (gate, _) = NewGate();
			gate.Begin("KTBW", "x");

			gate.Report(39, 22, 14); // a previous loop's straggler - before Arm
			gate.Complete();
			Assert.True(gate.IsShown);
			Assert.Equal(0, gate.Total);

			gate.Arm();
			gate.Report(39, 22, 14);
			Assert.Equal("22 of 39", gate.DownloadedText);
			Assert.Equal("14 of 39", gate.BuiltText);
			Assert.Equal(14.0 / 39, gate.BuiltFraction, 6);

			gate.Report(39, 39, 39);
			gate.Complete();
			Assert.False(gate.IsShown);
		}

		// The user's call, 2026-10-02: a loop that finishes while the screen is SEEN waits for "View event", so someone
		// reading the why line isn't yanked onto the map. One that finishes before the fade-in just releases.
		[Fact]
		public void A_seen_screen_waits_for_View_event_and_an_instant_load_just_releases()
		{
			var (gate, _) = NewGate();
			long now = 1_000;
			gate.NowMs = () => now;

			gate.Begin("KTLX", "x");
			gate.Arm();
			now += LoopHoldingGateViewModel.FadeInDelayMs; // the dim has faded in
			gate.Report(28, 28, 28);
			gate.Complete();
			Assert.Equal(LoopGateState.Ready, gate.State);
			Assert.True(gate.IsShown);
			Assert.True(gate.IsReadyShown);
			Assert.True(gate.IsProgressShown);
			Assert.False(gate.IsActionsShown);
			gate.ViewReady();
			Assert.False(gate.IsShown);

			gate.Begin("KTLX", "cached");
			gate.Arm();
			now += LoopHoldingGateViewModel.FadeInDelayMs - 1; // done before the dim showed
			gate.Complete();
			Assert.False(gate.IsShown);
		}

		[Theory]
		[InlineData(134_000, "2 minutes and 14 seconds")]
		[InlineData(61_000, "1 minute and 1 second")]
		[InlineData(120_000, "2 minutes")]
		[InlineData(45_400, "45 seconds")]
		[InlineData(1_000, "1 second")]
		[InlineData(200, "0 seconds")]
		public void Duration_reads_in_words(long ms, string expected) =>
			Assert.Equal(expected, LoopHoldingGateViewModel.Duration(ms));

		// The Ready screen's line and the log share ONE clock: Begin -> the last frame built.
		[Fact]
		public void Complete_says_how_long_it_took_and_measures_the_load_once()
		{
			var (gate, _) = NewGate();
			long now = 10_000;
			gate.NowMs = () => now;
			var measured = new System.Collections.Generic.List<Anvil.Models.LoopLoadTiming>();
			gate.LoadMeasured += (_, t) => measured.Add(t);

			gate.EventId = "moore-1999";
			gate.Begin("KTLX", "x");
			gate.Arm();
			now += 3_000; gate.Report(28, 4, 1);    // first frame on screen at 3 s
			now += 60_000; gate.Report(28, 28, 20); // all downloaded at 63 s
			now += 71_000; gate.Report(28, 28, 28); // all built at 134 s
			now += 500; gate.Complete();

			Assert.Equal("That took 2 minutes and 14 seconds to load.", gate.ElapsedText);
			var t = Assert.Single(measured);
			Assert.Equal(Anvil.Models.LoopLoadOutcome.Finished, t.Outcome);
			Assert.Equal("KTLX", t.SiteId);
			Assert.Equal("moore-1999", t.EventId);
			Assert.Equal(28, t.Frames);
			Assert.Equal(3_000, t.FirstFrameMs);
			Assert.Equal(63_000, t.AllDownloadedMs);
			Assert.Equal(134_000, t.AllBuiltMs);

			gate.Dismiss(); // nothing in flight any more - no second record
			Assert.Single(measured);
		}

		// Where each frame's bytes came from - the log's biggest predictor. A frame re-landing (a tilt re-cut) counts once,
		// and a previous loop's straggler before Arm counts not at all.
		[Fact]
		public void The_record_counts_where_each_frame_came_from()
		{
			var (gate, _) = NewGate();
			var measured = new System.Collections.Generic.List<Anvil.Models.LoopLoadTiming>();
			gate.LoadMeasured += (_, t) => measured.Add(t);
			long now = 0, bytes = 0;
			gate.NowMs = () => now;
			gate.TotalBytes = () => bytes;
			gate.Begin("KTLX", "x");
			gate.NoteFrame(0, Vol(Anvil.Models.RadarVolumeSource.Network, 5_000_000)); // before Arm: a previous loop's
			gate.Arm();
			now = 1_000; bytes = 0;
			gate.NoteFrame(0, Vol(Anvil.Models.RadarVolumeSource.CachedTilt, 0));
			gate.NoteFrame(1, Vol(Anvil.Models.RadarVolumeSource.CachedTilt, 0));
			gate.NoteFrame(2, Vol(Anvil.Models.RadarVolumeSource.LocalRaw, 0));
			now = 2_500; bytes = 9_000_000; // 4 MB of background raw prefetch rides along
			gate.NoteFrame(3, Vol(Anvil.Models.RadarVolumeSource.Network, 5_000_000, fetchMs: 1_400));
			gate.NoteFrame(3, Vol(Anvil.Models.RadarVolumeSource.Network, 5_000_000, fetchMs: 1_400)); // re-landed
			gate.Report(4, 4, 4);
			gate.Complete();

			var t = Assert.Single(measured);
			Assert.Equal(2, t.CachedFrames);
			Assert.Equal(1, t.LocalRawFrames);
			Assert.Equal(1, t.NetworkFrames);
			Assert.Equal(5_000_000, t.FrameBytes);
			Assert.Equal(9_000_000, t.AllBytes);
			Assert.Equal(4, t.FrameDetail.Length);
			Assert.Equal(new long[] { 3, 0, 5_000_000, 1_400, 2_500 }, t.FrameDetail[3]); // index, network, bytes, fetch, landed
			Assert.Equal(new long[] { 2_500, 4, 4, 9_000_000 }, t.Progress[^1]);          // ms, downloaded, built, bytes

			gate.Begin("KTLX", "next"); // a new load starts from zero
			gate.Arm();
			gate.Report(1, 1, 1);
			gate.Complete();
			Assert.Equal(0, measured[1].CachedFrames + measured[1].LocalRawFrames + measured[1].NetworkFrames);
		}

		[Fact]
		public async Task A_cancel_is_one_record_even_as_the_load_unwinds()
		{
			var (gate, _) = NewGate();
			var measured = new System.Collections.Generic.List<Anvil.Models.LoopLoadTiming>();
			gate.LoadMeasured += (_, t) => measured.Add(t);
			gate.Begin("KTLX", "x");
			gate.Arm();
			gate.Report(28, 10, 6);
			await gate.CancelLoadAsync();
			gate.ShowCancelled(6, 28);
			gate.Abandon();
			var t = Assert.Single(measured);
			Assert.Equal(Anvil.Models.LoopLoadOutcome.Cancelled, t.Outcome);
			Assert.Equal(6, t.Kept);
		}

		[Fact]
		public void Leaving_mid_load_and_a_superseding_load_record_it_as_abandoned()
		{
			var (gate, _) = NewGate();
			var measured = new System.Collections.Generic.List<Anvil.Models.LoopLoadTiming>();
			gate.LoadMeasured += (_, t) => measured.Add(t);
			gate.Begin("KTLX", "x");
			gate.Begin("KINX", "y"); // superseded
			gate.Dismiss();           // a Clear mid-load
			Assert.Equal(2, measured.Count);
			Assert.All(measured, t => Assert.Equal(Anvil.Models.LoopLoadOutcome.Abandoned, t.Outcome));
			Assert.Equal("KTLX", measured[0].SiteId);
			Assert.All(measured, t => Assert.False(t.Escaped)); // no escape since 2026-10-10
		}

		[Fact]
		public void The_title_names_a_chosen_event_and_the_button_follows()
		{
			var (gate, _) = NewGate();
			long now = 0;
			gate.NowMs = () => now;
			gate.Begin("KTLX", "x");
			Assert.Equal("Loading the loop", gate.Title);
			Assert.Equal("View loop", gate.ReadyButtonText);

			gate.EventName = "May 3, 1999 Bridge Creek-Moore, OK";
			Assert.Equal("Loading May 3, 1999 Bridge Creek-Moore, OK", gate.Title);
			gate.Arm();
			now += 1_000;
			gate.Complete();
			Assert.Equal("Ready: May 3, 1999 Bridge Creek-Moore, OK", gate.Title);
			Assert.Equal("View event", gate.ReadyButtonText);
		}

		[Fact]
		public void The_gate_has_no_escape_state()
		{
			// "Use the map" and its confirm were removed (2026-10-10): Cancel is the only way off mid-load.
			Assert.DoesNotContain("ConfirmingEscape", Enum.GetNames<LoopGateState>());
			Assert.Null(typeof(LoopHoldingGateViewModel).GetMethod("UseMap"));
			Assert.Null(typeof(LoopHoldingGateViewModel).GetMethod("RequestEscape"));
		}

		[Fact]
		public async Task Cancel_owns_the_gate_until_its_popup_is_acknowledged()
		{
			var (gate, cancels) = NewGate();
			gate.Begin("KTBW", "x");
			gate.Arm();
			gate.Report(39, 22, 14);

			await gate.CancelLoadAsync();
			Assert.Equal(1, cancels[0]);
			Assert.Equal(LoopGateState.Cancelling, gate.State);
			Assert.False(gate.AreActionsEnabled);

			gate.Abandon();   // the load unwinding returns false - must not hide a cancel in progress
			gate.Complete();
			Assert.Equal(LoopGateState.Cancelling, gate.State);

			gate.ShowCancelled(14, 39);
			Assert.True(gate.IsCancelledShown);
			Assert.False(gate.IsProgressShown);
			Assert.Contains("14 of 39 frames", gate.KeptText);
			Assert.Contains("Load again to resume", gate.KeptText);

			gate.AcknowledgeCancelled();
			Assert.False(gate.IsShown);
		}

		[Fact]
		public void Cancelling_with_nothing_kept_says_so()
		{
			var (gate, _) = NewGate();
			gate.Begin("KTBW", "x");
			gate.ShowCancelled(0, 39);
			Assert.Contains("nothing was kept", gate.KeptText);
			Assert.Contains("Load again to resume", gate.KeptText);
		}

		[Fact]
		public void A_failed_load_or_a_site_change_drops_the_gate()
		{
			var (gate, _) = NewGate();
			gate.Begin("KTBW", "x");
			gate.Abandon();
			Assert.False(gate.IsShown);

			gate.Begin("KTBW", "y");
			gate.Dismiss();
			Assert.False(gate.IsShown);
		}
	}
}
