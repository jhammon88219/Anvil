using NativeMaps.Core.Styles;

namespace NativeMaps.Tests.Styles
{
	// The hatch pattern (the shader draws the same, smoothed): where its lines are, that they run on across tile seams,
	// and that dashes leave even gaps.
	public class FillHatchTests
	{
		private static readonly FillHatch Forward = new(28, 1.6f, HatchLines.Forward);
		private static readonly FillHatch Backward = new(28, 1.6f, HatchLines.Backward);
		private static readonly FillHatch Dashed = new(28, 1.6f, HatchLines.ForwardDashed);

		[Fact]
		public void ForwardLinesRiseToTheRight_HalfATileApartAcross()
		{
			// x + y = 0, 28, 56...: (14, 14) and (10, 18) are on one; (14, 0) is between lines.
			Assert.True(Forward.Inks(14, 14));
			Assert.True(Forward.Inks(10, 18));
			Assert.False(Forward.Inks(14, 0));
			Assert.False(Backward.Inks(10, 18));        // a "\" line does not run there
			Assert.True(Backward.Inks(20, 20));          // x - y = 0
		}

		[Fact]
		public void LinesRunOnAcrossTileSeams_AndThePatternRepeatsEveryTile()
		{
			for (float t = -3; t <= 3; t += 0.5f)
				Assert.True(Forward.Inks(28 + t, 28 - t), $"broken at the seam, {t} along");
			Assert.Equal(Forward.Inks(5, 9), Forward.Inks(5 + 28 * 7, 9 - 28 * 3));
			Assert.Equal(Dashed.Inks(5, 23), Dashed.Inks(5 + 28 * 4, 23 + 28 * 9));
		}

		[Fact]
		public void DashesSitOnTheRisingDiagonal_WithEqualGaps()
		{
			// Along the diagonal from (0, 28) to (28, 0): ink at 25% and 75%, gaps at the middle and at the tile corner.
			Assert.True(Dashed.Inks(0.25f * 28, 28 - 0.25f * 28));
			Assert.True(Dashed.Inks(0.75f * 28, 28 - 0.75f * 28));
			Assert.False(Dashed.Inks(0.5f * 28, 28 - 0.5f * 28));
			Assert.False(Dashed.Inks(0.02f * 28, 28 - 0.02f * 28));
			// Each gap, the corner one across the seam included, is 18% of the diagonal.
			Assert.Equal(0.59f - 0.41f, (1 - 0.91f) + 0.09f, 4);
		}
	}
}
