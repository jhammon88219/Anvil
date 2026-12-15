using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// Radar cutover phase 3 (docs/radar-cutover-plan.md): V2 decodes what V1 decodes, when V1 decodes it
	/// (RadarDecodeStaging = radar.js wantedProducts / upgradePriority / trioSettled).
	/// </summary>
	public class RadarV2StagingTests
	{
		private static readonly string[] Known = RadarProducts.All.Select(p => p.Id).ToArray();

		private static IReadOnlyCollection<string>? Built(params string[] ids) => ids;

		[Fact]
		public void FirstPaint_IsReflectivityAndTheVisibleProductsOnly()
		{
			Assert.Equal(new[] { "reflectivity" }, RadarDecodeStaging.Wanted(["reflectivity"], Known, false, false, false));
			Assert.Equal(new[] { "reflectivity", "cc" }, RadarDecodeStaging.Wanted(["cc", "cc"], Known, false, false, false));
		}

		[Fact]
		public void ThePrefetch_AddsVelocity_AndSrvOnlyOnceTheMotionIsKnown()
		{
			Assert.Equal(new[] { "reflectivity", "velocity" }, RadarDecodeStaging.Wanted(["reflectivity"], Known, false, true, false));
			Assert.Equal(new[] { "reflectivity", "velocity", "srv" }, RadarDecodeStaging.Wanted(["reflectivity"], Known, true, true, false));
		}

		[Fact]
		public void AnSrvPane_BeforeTheMotion_WantsVelocity()
		{
			Assert.Equal(new[] { "reflectivity", "velocity" }, RadarDecodeStaging.Wanted(["srv"], Known, false, false, false));
			Assert.Equal(new[] { "reflectivity", "srv", "velocity" }, RadarDecodeStaging.Wanted(["srv"], Known, true, false, false));
		}

		[Fact]
		public void TheSecondWave_AddsEveryProductOutsideTheTrio()
		{
			var wanted = RadarDecodeStaging.Wanted(["reflectivity"], Known, true, true, true);

			Assert.Equal(new[] { "cc", "kdp", "reflectivity", "srv", "sw", "velocity", "zdr" }, wanted.OrderBy(x => x));
		}

		[Fact]
		public void Priority_UnfilledFirst_ThenFromTheShownFrameInPlayOrder_ThenBehind()
		{
			// Ten frames, the shown one at 9 (the newest, as the host shows while loading).
			int P(int i, bool fill) => RadarDecodeStaging.Priority(i, 9, 10, fill);

			Assert.True(P(9, true) < P(8, true));
			Assert.True(P(8, true) < P(0, true));
			Assert.True(P(0, false) < P(9, true));
			Assert.True(P(9, false) < P(8, false));
			Assert.Equal(new[] { 3, 4, 5 }, new[] { 5, 3, 4 }.OrderBy(i => RadarDecodeStaging.Priority(i, 3, 10, true)));
		}

		[Fact]
		public void TrioSettled_NeedsThePrefetch_TheMotion_AndTheDuoOnEveryCurrentFrame()
		{
			var duo = new[] { Built("reflectivity", "velocity"), Built("reflectivity", "velocity", "srv") };

			Assert.True(RadarDecodeStaging.TrioSettled(true, false, duo, []));
			Assert.False(RadarDecodeStaging.TrioSettled(false, false, duo, []));
			Assert.False(RadarDecodeStaging.TrioSettled(true, true, duo, []));
			Assert.False(RadarDecodeStaging.TrioSettled(true, false, duo, [false, true]));
			Assert.False(RadarDecodeStaging.TrioSettled(true, false, [Built("reflectivity", "velocity"), null], []));
			Assert.False(RadarDecodeStaging.TrioSettled(true, false, [Built("reflectivity")], []));
			Assert.False(RadarDecodeStaging.TrioSettled(true, false, [], []));
		}

		[Theory]
		[InlineData(3, false, 3)]
		[InlineData(3, true, 2)]
		[InlineData(1, true, 1)] // a small machine still decodes the rest
		public void BehindShown_KeepsADecoderForThePictureOnScreen(int decoders, bool isAwaited, int expected) =>
			Assert.Equal(expected, RadarDecodeStaging.BehindShown(decoders, isAwaited));

		[Fact]
		public void Mirror_RecordsThePrefetch_TheLoopSize_AndAMotionReport_PerLoop()
		{
			var radar = new MapRadarMirror();
			radar.BeginLoop(35, -97, 11);
			Assert.Equal(11, radar.ExpectedFrames);
			Assert.False(radar.VelocityPrefetch);
			Assert.False(radar.StormMotionKnown);

			radar.PrefetchVelocity();
			radar.SetStormMotion(0, 0, insufficient: true);
			Assert.True(radar.VelocityPrefetch);
			Assert.True(radar.StormMotionKnown);
			Assert.Null(radar.StormMotion);

			radar.Remap(26, "[]");
			Assert.Equal(26, radar.ExpectedFrames);

			radar.BeginLoop(35, -97);
			Assert.False(radar.VelocityPrefetch);
			Assert.False(radar.StormMotionKnown);
			Assert.Equal(0, radar.ExpectedFrames);
		}
	}
}
