using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar cutover phase 2 (docs/radar-cutover-plan.md): V2's own reports, compared in shadow with the page's. The
	/// readiness report is radar.js postBuildProgress / isFillBuilt ported; the comparer only writes log lines.
	/// </summary>
	public class RadarV2ReportsTests
	{
		private static string RepoRoot()
		{
			for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
			{
				if (File.Exists(Path.Combine(dir.FullName, "Anvil.slnx"))) { return dir.FullName; }
			}
			throw new InvalidOperationException("Anvil.slnx not found above the test output folder");
		}

		private static IReadOnlyCollection<string>? Built(params string[] ids) => ids;

		// ── RadarBuildProgress ──────────────────────────────────────────────────────────────────────────

		[Fact]
		public void ReflectivityOnly_EveryFrameNotStaleIsReady_EvenUndecoded()
		{
			var (built, active, fill) = RadarBuildProgress.Compute([Built("reflectivity"), null], [], ["reflectivity"], false);

			Assert.Equal(2, built);
			Assert.Equal(new[] { true, true }, active);
			Assert.Equal(new[] { false, false }, fill);
		}

		[Fact]
		public void AStaleFrame_ReadsNotReady_EvenForReflectivity()
		{
			var (built, active, fill) = RadarBuildProgress.Compute(
				[Built("reflectivity", "velocity"), Built("reflectivity", "velocity")], [false, true], ["reflectivity"], false);

			Assert.Equal(1, built);
			Assert.Equal(new[] { true, false }, active);
			Assert.Equal(new[] { true, false }, fill);
		}

		[Fact]
		public void SrvBeforeTheMotion_GatesOnVelocity_AndNeverJoinsTheFill()
		{
			var frames = new[] { Built("reflectivity", "velocity"), Built("reflectivity") };

			var before = RadarBuildProgress.Compute(frames, [], ["srv"], srvMotionReady: false);
			var after = RadarBuildProgress.Compute(frames, [], ["srv"], srvMotionReady: true);

			Assert.Equal(new[] { true, false }, before.ActiveReady);
			Assert.Equal(new[] { false, false }, after.ActiveReady);
			Assert.Equal(new[] { true, false }, before.FillBuilt);
			Assert.Equal(new[] { true, false }, after.FillBuilt);
		}

		[Fact]
		public void EveryVisiblePane_Gates_AndDualPolJoinsTheFill()
		{
			var frames = new[] { Built("reflectivity", "velocity", "cc"), Built("reflectivity", "velocity"), Built("reflectivity", "cc") };

			var (built, active, fill) = RadarBuildProgress.Compute(frames, [], ["reflectivity", "cc", "cc", "velocity"], false);

			Assert.Equal(1, built);
			Assert.Equal(new[] { true, false, false }, active);
			Assert.Equal(new[] { true, false, false }, fill);
		}

		// ── RadarReportShadow ───────────────────────────────────────────────────────────────────────────

		private sealed class Rig
		{
			public double Now;
			public readonly List<(string Category, Dictionary<string, object?> Fields)> Lines = new();
			public readonly RadarReportShadow Shadow;

			public Rig() => Shadow = new RadarReportShadow((c, f) => Lines.Add((c, f.ToDictionary(x => x.Key, x => x.Value))), () => Now);

			public List<Dictionary<string, object?>> Of(string category) => Lines.Where(l => l.Category == category).Select(l => l.Fields).ToList();
		}

		[Fact]
		public void FrameReady_ADisagreementIsLoggedOnce_ByFileName_AndSummarizedAtTheLoopsEnd()
		{
			var rig = new Rig();
			rig.Shadow.PageFrameReady("https://radarlevel2/KTLX/KTLX_1.V06", true);
			rig.Shadow.V2FrameReady("https://radarlevel2/KTLX/KTLX_1.V06", true);
			rig.Shadow.V2FrameReady("https://radarlevel2/KTLX/KTLX_2.V06", false);
			rig.Shadow.PageFrameReady("https://radarlevel2/KTLX/KTLX_2.V06", true);
			rig.Shadow.PageFrameReady("https://radarlevel2/KTLX/KTLX_2.V06", true);
			rig.Shadow.V2FrameReady("https://radarlevel2/KTLX/KTLX_3.V06", true);

			var disagree = Assert.Single(rig.Of("frame.disagree"));
			Assert.Equal("KTLX_2.V06", disagree["file"]);

			rig.Shadow.BeginLoop();
			var summary = Assert.Single(rig.Of("frames.compare"));
			Assert.Equal("end", summary["when"]);
			Assert.Equal(3, summary["frames"]);
			Assert.Equal(2, summary["both"]);
			Assert.Equal(1, summary["agree"]);
			Assert.Equal(1, summary["v2Only"]);
			Assert.Equal("KTLX_3.V06", summary["v2OnlyFiles"]);
			Assert.Null(summary["pageOnlyFiles"]);
		}

		[Fact]
		public void Mirror_ARemapThatRenamesAHeldScan_SaysSoBeforeTheFramesChange()
		{
			var radar = new MapRadarMirror();
			radar.BeginLoop(35, -97);
			radar.AddFrame("live-a", 0);
			radar.AddFrame("live-b", 1);
			// The native side drops decodes of files that left the loop when it HEARS Frames change, so the rename must come first.
			var framesNotified = false;
			radar.PropertyChanged += (_, _) => framesNotified = true;
			var heard = new List<(string From, string To, bool FramesAlreadyChanged)>();
			radar.FrameRenamed += (from, to) => heard.Add((from, to, framesNotified));

			radar.Remap(2, "[[0,0],[1,1,\"archive-b\"]]");

			Assert.Equal(new[] { ("live-b", "archive-b", false) }, heard);
			Assert.Equal(new[] { "live-a", "archive-b" }, radar.Frames);
		}

		[Fact]
		public void Progress_ComparedWhenBothSettle_WithEachSidesTime()
		{
			var rig = new Rig();
			rig.Now = 100;
			rig.Shadow.PageProgress([true, false], [false, false]);
			rig.Now = 400;
			rig.Shadow.PageProgress([true, true], [false, false]);
			rig.Now = 900;
			rig.Shadow.V2Progress([true, true], [true, false]);

			var line = Assert.Single(rig.Of("progress.compare"));
			Assert.Equal("settled", line["when"]);
			Assert.Equal(true, line["activeAgree"]);
			Assert.Equal(false, line["fillAgree"]);
			Assert.Equal("0", line["fillDiff"]);
			Assert.Equal(400.0, line["pageActiveMs"]);
			Assert.Equal(900.0, line["v2ActiveMs"]);

			// Nothing more until something changes; then the loop's end writes the last state, once.
			rig.Shadow.BeginLoop();
			Assert.Single(rig.Of("progress.compare"));
			rig.Shadow.V2Progress([true, true], [true, true]);
			rig.Shadow.BeginLoop();
			rig.Shadow.BeginLoop();
			Assert.Equal(2, rig.Of("progress.compare").Count);
			Assert.Equal("end", rig.Of("progress.compare")[1]["when"]);
		}

		[Fact]
		public void Progress_NotSettledWhileThePagesListIsShorter()
		{
			var rig = new Rig();
			rig.Shadow.PageProgress([true, true], [false, false]);
			rig.Shadow.V2Progress([true, true, true], [false, false, false]);
			Assert.Empty(rig.Of("progress.compare"));

			rig.Shadow.PageProgress([true, true, true], [false, false, false]);
			Assert.Equal("settled", Assert.Single(rig.Of("progress.compare"))["when"]);
		}

		[Fact]
		public void Painted_EachSidesTimeFromTheWatch()
		{
			var rig = new Rig();
			rig.Now = 1000;
			rig.Shadow.Watch(12);
			rig.Now = 1300;
			rig.Shadow.V2Painted(12);
			rig.Shadow.PagePainted(11);
			rig.Now = 1800;
			rig.Shadow.PagePainted(12);

			var line = Assert.Single(rig.Of("painted.compare"));
			Assert.Equal(12, line["index"]);
			Assert.Equal("both", line["why"]);
			Assert.Equal(800.0, line["pageMs"]);
			Assert.Equal(300.0, line["v2Ms"]);
		}

		[Fact]
		public void Painted_AWatchOnlyOneSideAnswered_IsWrittenWhenTheNextIsArmed()
		{
			var rig = new Rig();
			rig.Shadow.Watch(5);
			rig.Shadow.PagePainted(5);
			rig.Shadow.Watch(6);

			var line = Assert.Single(rig.Of("painted.compare"));
			Assert.Equal("rearmed", line["why"]);
			Assert.Null(line["v2Ms"]);
		}

		[Fact]
		public void Reach_LoggedWhenAgreementChanges()
		{
			var rig = new Rig();
			rig.Shadow.PageReach(460125, 300125);
			rig.Shadow.V2Reach(460125.0000001, 300125);
			rig.Shadow.V2Reach(460125, 300125);
			rig.Shadow.V2Reach(89000, 89000);

			var lines = rig.Of("reach.compare");
			Assert.Equal(2, lines.Count);
			Assert.Equal(true, lines[0]["agree"]);
			Assert.Equal(false, lines[1]["agree"]);
		}

		[Fact]
		public void Ramps_TheLegendBuiltFromTheTables_MatchesItself_AndADifferenceIsNamed()
		{
			var (ramps, _) = RadarRamps.Read(File.ReadAllText(Path.Combine(RepoRoot(), "Anvil.App", "Assets", "Map", "js", "radar-ramp-tables.js")));
			var legend = RadarRamps.Legend(ramps);

			Assert.Equal(new[] { "cc", "kdp", "reflectivity", "srv", "sw", "velocity", "zdr" }, legend.Keys.OrderBy(k => k));
			Assert.False(legend["reflectivity"].Interpolate);
			Assert.True(legend["sw"].Interpolate);
			Assert.Equal(254, legend["velocity"].Stops.Count);

			var rig = new Rig();
			var page = RadarRamps.Legend(ramps);
			page["cc"].Stops[3].Color = [1, 2, 3];
			page.Remove("sw");
			rig.Shadow.PageRamps(page);
			rig.Shadow.V2Ramps(legend);

			var line = Assert.Single(rig.Of("ramps.compare"));
			Assert.Equal(false, line["agree"]);
			Assert.Equal("sw", line["v2Only"]);
			Assert.StartsWith("cc: stop 3 colour", (string)line["differ"]!);
		}

		// ── Reach and the mirror ────────────────────────────────────────────────────────────────────────

		[Fact]
		public void Reach_IsTheSurveillanceAndDopplerCutsExtent()
		{
			var tilt = RadarTilt.Parse(File.ReadAllBytes(Path.Combine(RepoRoot(), "Anvil.App", "Assets", "RadarCorpus", "KMLB_20260905_200222.V06")));

			var (refl, vel) = tilt.Reach();

			Assert.Equal(RadarSweepReader.ReadLowestCut(tilt, "REF")!.ReachMeters, refl, 6);
			Assert.Equal(RadarSweepReader.ReadDopplerCut(tilt, "VEL")!.ReachMeters, vel, 6);
			Assert.InRange(refl, 400_000, 470_000);
			Assert.InRange(vel, 100_000, refl);
		}

		[Fact]
		public void Mirror_RecordsPaintWatchesAndRetiles_AndAremapMovesThem()
		{
			var radar = new MapRadarMirror();
			radar.BeginLoop(35, -97);
			radar.AddFrame("a", 0);
			radar.AddFrame("b", 1);
			radar.WatchPaint(1);
			var first = radar.PaintWatch;
			radar.WatchPaint(1);

			Assert.Equal(1, radar.PaintWatch!.Value.Index);
			Assert.NotEqual(first, radar.PaintWatch);

			radar.Retile(5);
			Assert.Equal(new[] { 0, 1 }, radar.Retiled.Keys.OrderBy(i => i));
			Assert.Equal("b", radar.Retiled[1]);

			// The new tilt's file keeps it re-cut (until decoded); the very same file again ends it.
			radar.AddFrame("b2", 1);
			radar.AddFrame("a", 0);
			Assert.Equal(new[] { 1 }, radar.Retiled.Keys);

			radar.Remap(2, "[[1,0]]");
			Assert.Equal(new[] { 0 }, radar.Retiled.Keys);
			Assert.Equal("b", radar.Retiled[0]);

			radar.BeginLoop(35, -97);
			Assert.Empty(radar.Retiled);
			Assert.Null(radar.PaintWatch);
		}
	}
}
