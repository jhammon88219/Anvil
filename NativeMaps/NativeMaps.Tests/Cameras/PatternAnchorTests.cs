using NativeMaps.Core.Cameras;

namespace NativeMaps.Tests.Cameras
{
	public class PatternAnchorTests
	{
		private const double Repeat = 16;

		// How far apart two pattern phases are, the short way round the repeat.
		private static double Apart(double a, double b)
		{
			var d = Math.Abs(a - b) % Repeat;
			return Math.Min(d, Repeat - d);
		}

		[Fact]
		public void FollowingTheCentreLeavesThePatternWhereItWas()
		{
			var anchor = new PatternAnchor();
			var worldSize = 256 * Math.Pow(2, 6.3);
			var before = anchor.PhaseAt(0.2712, 0.4031, worldSize, Repeat);

			anchor.Follow(new WorldPoint(0.27, 0.40), worldSize, Repeat);
			var after = anchor.PhaseAt(0.2712, 0.4031, worldSize, Repeat);

			Assert.True(Apart(before.X, after.X) < 1e-3);
			Assert.True(Apart(before.Y, after.Y) < 1e-3);
			Assert.InRange((0.27 - anchor.Anchor.X) * worldSize, 0, Repeat);
		}

		[Fact]
		public void ATinyZoomBarelyMovesThePatternNearTheCentre()
		{
			// Anvil bug U12: counted from the world's corner, the end of a wheel glide slid the hatch by many pixels.
			var center = new WorldPoint(0.27, 0.40);
			var worldSize = 256 * Math.Pow(2, 6.3);
			var settled = worldSize * Math.Pow(2, 0.001);
			var ground = (X: center.X + 200 / worldSize, Y: center.Y - 150 / worldSize);

			var anchor = new PatternAnchor();
			anchor.Follow(center, worldSize, Repeat);
			var before = anchor.PhaseAt(ground.X, ground.Y, worldSize, Repeat);
			anchor.Follow(center, settled, Repeat);
			var after = anchor.PhaseAt(ground.X, ground.Y, settled, Repeat);

			Assert.True(Apart(before.X, after.X) < 0.5);
			Assert.True(Apart(before.Y, after.Y) < 0.5);

			var corner = new PatternAnchor();
			var cornerMove = Apart(corner.PhaseAt(ground.X, ground.Y, worldSize, Repeat).X, corner.PhaseAt(ground.X, ground.Y, settled, Repeat).X);
			Assert.True(cornerMove > 2, "the old anchor at the world's corner moved it by " + cornerMove);
		}

		[Fact]
		public void CrossingTheDateLineKeepsThePatternOnTheSameGround()
		{
			var worldSize = 256 * Math.Pow(2, 5.7);
			var anchor = new PatternAnchor();
			anchor.Follow(new WorldPoint(0.9995, 0.3), worldSize, Repeat);
			// A ground point just east of the date line, seen from the west: on the next copy of the world.
			var before = anchor.PhaseAt(1.0004, 0.3001, worldSize, Repeat);

			// The view crosses; the centre wraps to the start of the world and so does that point.
			anchor.Follow(new WorldPoint(0.0003, 0.3), worldSize, Repeat);
			var after = anchor.PhaseAt(0.0004, 0.3001, worldSize, Repeat);

			Assert.True(Apart(before.X, after.X) < 1e-3);
			Assert.True(Apart(before.Y, after.Y) < 1e-3);
		}
	}
}
