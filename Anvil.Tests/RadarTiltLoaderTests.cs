using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;
using static Anvil.Tests.TemporalPanePersistenceTests;

namespace Anvil.Tests
{
	/// <summary>The panes' higher tilts beside the loop: which file each frame gets (RadarTiltSlots), what is fetched and
	/// when (RadarTiltLoader), and how the files move with the loop's frames (MapRadarMirror).</summary>
	public class RadarTiltLoaderTests
	{
		private static readonly RadarSite Ktlx = new("KTLX", "Norman", 35.333, -97.278);
		private const string A = "2024/05/07/KTLX/KTLX20240507_033006_V06";
		private const string B = "2024/05/07/KTLX/KTLX20240507_033512_V06";
		private static readonly DateTimeOffset BStart = new(2024, 5, 7, 3, 35, 12, TimeSpan.Zero);

		private sealed class Rig
		{
			public readonly List<(string Key, float Tilt)> Fetched = new();
			public readonly Dictionary<float, IReadOnlyList<string?>> Published = new();
			public readonly List<float> Absent = new();
			public readonly RadarTiltLoader Loader;
			public bool HasCut = true;
			public RadarTiltLoop Loop = new(Ktlx, new[] { A, RadarFrameKey.Of(A, 2), B }, new DateTimeOffset?[3], 3, 2, true, true, false, null, default);

			public Rig()
			{
				// xUnit has its own context; without one the loader runs in line, so a test can read the result at once.
				SynchronizationContext.SetSynchronizationContext(null);
				var service = Null<ILevel2RadarService>.Create(new()
				{
					["EnsureCachedAsync"] = a =>
					{
						var (key, tilt) = ((string)a![1]!, (float)a[2]!);
						Fetched.Add((key, tilt));
						return Task.FromResult(HasCut ? new RadarVolume($"{key}@{tilt}", Ktlx, BStart, "", null) : null);
					},
				});
				Loader = new RadarTiltLoader(service, new SemaphoreSlim(1), () => Loop, (t, urls) => Published[t] = urls, Absent.Add);
			}
		}

		[Fact]
		public void Every_pane_on_the_base_tilt_fetches_nothing()
		{
			var rig = new Rig();
			rig.Loader.SetTilts(Array.Empty<float>());
			rig.Loader.Sync();
			Assert.Empty(rig.Fetched);
			Assert.Empty(rig.Published);
		}

		[Fact]
		public void The_shown_frame_comes_first_and_a_volume_is_cut_once_for_its_rescans()
		{
			var rig = new Rig();
			rig.Loader.SetTilts(new[] { 2.4f });
			Assert.Equal(new[] { (B, 2.4f), (A, 2.4f) }, rig.Fetched);
			Assert.Equal(new[] { $"{A}@2.4", $"{A}@2.4", $"{B}@2.4" }, rig.Published[2.4f]);

			rig.Loader.SetTilts(Array.Empty<float>());
			Assert.Empty(rig.Published[2.4f]); // let go
		}

		[Fact]
		public void While_the_loop_loads_it_has_everything()
		{
			var rig = new Rig();
			rig.Loop = rig.Loop with { IsLoaded = false };
			rig.Loader.SetTilts(new[] { 2.4f });
			Assert.Empty(rig.Fetched);

			rig.Loop = rig.Loop with { IsBaseShown = false }; // no pane shows the base: the shown frame alone
			rig.Loader.Sync();
			Assert.Equal(new[] { (B, 2.4f) }, rig.Fetched);

			rig.Loop = rig.Loop with { IsLoaded = true };
			rig.Loader.Sync();
			Assert.Equal(2, rig.Fetched.Count);
		}

		[Fact]
		public void A_tilt_the_shown_volume_lacks_is_reported_after_one_retry()
		{
			var rig = new Rig { HasCut = false };
			rig.Loader.SetTilts(new[] { 19.5f });
			Assert.Equal(2, rig.Fetched.Count(f => f.Key == B));
			Assert.Equal(new[] { 19.5f }, rig.Absent);
		}

		// A live loop: one archive frame and the live frame after it, the live volume `secondsIn` old.
		private static (RadarTiltLoader Loader, List<float?> Polled, Dictionary<float, IReadOnlyList<string?>> Published, SemaphoreSlim Gate)
			LiveRig(double secondsIn, Func<RadarVolume?> liveCut)
		{
			SynchronizationContext.SetSynchronizationContext(null);
			var start = LivePollPlannerTests.Start;
			var polled = new List<float?>();
			var published = new Dictionary<float, IReadOnlyList<string?>>();
			var service = Null<ILevel2RadarService>.Create(new()
			{
				["EnsureCachedAsync"] = a => Task.FromResult<RadarVolume?>(new RadarVolume("archive", Ktlx, start, "", null)),
				["get_LiveSchedule"] = _ => new LiveScanSchedule("KTLX", start, 212, LivePollPlannerTests.Plan(), 19, false),
				["GetLiveFrameAsync"] = a =>
				{
					polled.Add((float?)a![1]);
					return Task.FromResult(liveCut());
				},
			});
			var loop = new RadarTiltLoop(Ktlx, new[] { A }, new DateTimeOffset?[] { BStart, start }, 2, 1, true, true, true, null, default);
			var gate = new SemaphoreSlim(1);
			return (new RadarTiltLoader(service, gate, () => loop, (t, urls) => published[t] = urls, _ => { }, () => start.AddSeconds(secondsIn)),
				polled, published, gate);
		}

		// The 0.9 degree pair of this plan ends 73 s into the volume.
		[Fact]
		public void A_live_tilt_is_asked_for_once_the_radar_has_scanned_it_and_takes_the_live_frame()
		{
			var cut = new RadarVolume("live", Ktlx, LivePollPlannerTests.Start.AddSeconds(40), "", null);
			var rig = LiveRig(90, () => cut);
			rig.Loader.SetTilts(new[] { 0.88f });
			Assert.Equal(new float?[] { 0.88f }, rig.Polled);
			Assert.Equal(new[] { "archive", "live" }, rig.Published[0.88f]);
			Assert.Equal(1, rig.Gate.CurrentCount);
		}

		[Fact]
		public void A_live_tilt_not_scanned_yet_shows_the_newest_archive_cut_and_asks_nothing()
		{
			var rig = LiveRig(60, () => null);
			rig.Loader.SetTilts(new[] { 0.88f });
			Assert.Empty(rig.Polled);
			Assert.Equal(new[] { "archive", "archive" }, rig.Published[0.88f]);
		}

		[Fact]
		public void A_live_poll_waits_its_turn_behind_the_loops_own()
		{
			var rig = LiveRig(90, () => null);
			rig.Gate.Wait(); // the loop is polling
			rig.Loader.SetTilts(new[] { 0.88f });
			Assert.Empty(rig.Polled);
		}

		[Fact]
		public void The_live_frame_takes_the_newest_live_cut_and_a_held_one_the_cut_before_it()
		{
			var held = BStart.AddMinutes(5);
			var keys = new[] { A, B, RadarFrameKey.Held(held) };
			var times = new DateTimeOffset?[] { null, BStart, held, held.AddMinutes(2) };
			var none = RadarTiltSlots.For(keys, times, 4, Array.Empty<RadarLiveCut>());
			Assert.Equal(new[] { A, B, B, B }, none.Select(s => s.VolumeKey)); // the newest archive cut stands in

			var live = new[] { new RadarLiveCut(BStart, BStart.AddSeconds(60), "b"), new RadarLiveCut(held, held.AddSeconds(50), "c"),
				new RadarLiveCut(held, held.AddSeconds(150), "d") };
			var slots = RadarTiltSlots.For(keys, times, 4, live);
			Assert.Equal(new RadarTiltSlot(A, null), slots[0]);
			Assert.Equal("b", slots[1].LiveUrl); // the same volume, already cut live
			Assert.Equal(new[] { "c", "d" }, slots.Skip(2).Select(s => s.LiveUrl));
		}

		[Fact]
		public void A_remap_moves_the_tilts_files_with_their_frames_and_a_new_loop_drops_them()
		{
			var mirror = new MapRadarMirror();
			mirror.BeginLoop(35, -97, 2);
			mirror.AddFrame("a", 0);
			mirror.AddFrame("b", 1);
			mirror.SetTiltFrames(2.4f, new[] { "a2", "b2" });
			mirror.Remap(2, "[[1,0]]");
			Assert.Equal(new string?[] { "b2", null }, mirror.TiltFrames[2.4f]);
			Assert.True(mirror.Holds("b2"));
			Assert.False(mirror.Holds("a2"));
			mirror.BeginLoop(35, -97, 2);
			Assert.Empty(mirror.TiltFrames);
		}
	}
}
