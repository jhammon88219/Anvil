using NativeMaps.Core.Styles;

namespace NativeMaps.Tests.Styles
{
	public class HatchZoomTests
	{
		private const double Repeat = 28;

		private static double WorldSize(double zoom) => 512 * Math.Pow(2, zoom);

		// How far apart two pattern phases are, the short way round the repeat.
		private static double Apart(double a, double b)
		{
			var d = Math.Abs(a - b) % Repeat;
			return Math.Min(d, Repeat - d);
		}

		[Theory]
		[InlineData(5.0, 1.0)]
		[InlineData(5.5, 1.41421356)]
		[InlineData(6.0, 1.0)]
		[InlineData(5.99999, 2.0)]
		public void TheStretchRunsFromOneToTwoInEachLevel(double zoom, double stretch) =>
			Assert.Equal(stretch, HatchZoom.Stretch(zoom), 4);

		[Fact]
		public void WithinALevelThePatternStaysOnTheGround()
		{
			// Anvil bug U12: at a fixed pixel size the hatch slid across the polygon on every wheel zoom.
			var (x, y) = (0.2712, 0.4031);
			var before = HatchZoom.Phase(x, y, 6.1, WorldSize(6.1), Repeat);
			var after = HatchZoom.Phase(x, y, 6.8, WorldSize(6.8), Repeat);

			Assert.True(Apart(before.X, after.X) < 1e-6);
			Assert.True(Apart(before.Y, after.Y) < 1e-6);
		}

		[Fact]
		public void EachLevelsLinesAreLinesOfTheLevelAbove()
		{
			// The next level counts in pixels twice as small, so every point's phase doubles: a line of this level
			// (phase 0 along the diagonal) is a line of the next, and so the step between levels draws the same lines.
			var (x, y) = (0.6183, 0.2297);
			var lower = HatchZoom.Phase(x, y, 6.7, WorldSize(6.7), Repeat);
			var upper = HatchZoom.Phase(x, y, 7.2, WorldSize(7.2), Repeat);

			Assert.True(Apart(2 * lower.X, upper.X) < 1e-6);
			Assert.True(Apart(2 * lower.Y, upper.Y) < 1e-6);
		}

		[Fact]
		public void TheInBetweenLinesFadeInOverTheUpperHalfOfALevel()
		{
			Assert.Equal(0, HatchZoom.FadeIn(6.0));
			Assert.Equal(0, HatchZoom.FadeIn(6.5), 9);
			Assert.InRange(HatchZoom.FadeIn(6.75), 0.4, 0.6);
			Assert.Equal(1, HatchZoom.FadeIn(6.99999), 3);

			var previous = 0.0;
			for (var zoom = 6.0; zoom < 7; zoom += 0.01)
			{
				var fade = HatchZoom.FadeIn(zoom);
				Assert.True(fade >= previous);
				previous = fade;
			}
		}
	}
}
