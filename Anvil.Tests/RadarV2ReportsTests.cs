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
	/// Radar cutover phase 2 (docs/radar-cutover-plan.md): V2's own reports. The readiness report is radar.js
	/// postBuildProgress / isFillBuilt ported. (The shadow comparer against the page was removed with the page.)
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

		// -- RadarBuildProgress --------------------------------------------------------------------------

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

		// -- Reach and the mirror ------------------------------------------------------------------------

		[Fact]
		public void Reach_IsTheSurveillanceAndDopplerCutsExtent()
		{
			var tilt = RadarTilt.Parse(File.ReadAllBytes(Path.Combine(RepoRoot(), "Anvil.App", "Assets", "RadarCorpus", "KMLB_20260905_200222.V06")));

			var (refl, vel) = tilt.Reach();

			static double Ground(RadarSweep sweep) =>
				RadarBeam.GroundMeters(sweep.ReachMeters, RadarBeam.DrawnElevation(sweep.ElevationAngle));
			Assert.Equal(Ground(RadarSweepReader.ReadLowestCut(tilt, "REF")!), refl, 6);
			Assert.Equal(Ground(RadarSweepReader.ReadDopplerCut(tilt, "VEL")!), vel, 6);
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
