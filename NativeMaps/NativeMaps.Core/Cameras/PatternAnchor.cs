using System;

namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// Keeps a hatch pattern still on the ground while the view moves, by counting it from a ground point near the view's
	/// centre instead of from the world's corner.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A hatch is drawn in screen pixels: its lines are the same distance apart at every zoom. So where the lines fall on
	/// the ground has to be counted from some ground point, and a zoom change moves every other point away from or toward
	/// it. Counted from the world's top-left corner, a point at a regional zoom is hundreds of thousands of pixels away, so
	/// even the tiny zoom change at the end of a wheel glide moved the lines by many pixels and the hatch looked like it
	/// was scrolling (Anvil bug U12). Counted from a point within one repeat of the centre, the same change moves the
	/// lines by less than a pixel near the middle of the view.
	/// </para>
	/// <para>
	/// The anchor is moved every frame to the copy of itself nearest the centre: a whole number of repeats away, so the
	/// pattern on screen does not change when it moves. Only the camera's own motion moves the pattern, and then only as
	/// much as the ground near the centre moves.
	/// </para>
	/// </remarks>
	public sealed class PatternAnchor
	{
		private WorldPoint _anchor;

		/// <summary>The ground point the pattern is counted from, in world units (0 to 1 across the world).</summary>
		public WorldPoint Anchor => _anchor;

		/// <summary>
		/// Moves the anchor next to the view's <paramref name="center"/> without changing the pattern at this
		/// <paramref name="worldSize"/> (pixels across the world), for a pattern that repeats every <paramref name="repeat"/> pixels.
		/// Call once a frame, before drawing.
		/// </summary>
		public void Follow(WorldPoint center, double worldSize, double repeat)
		{
			if (worldSize <= 0 || repeat <= 0)
				return;
			// The centre wraps when the view crosses the date line; move the anchor to the same copy of the world, so the
			// ground under it is the same ground.
			var x = _anchor.X + Math.Round(center.X - _anchor.X);
			var phaseX = Wrap((center.X - x) * worldSize, repeat);
			var phaseY = Wrap((center.Y - _anchor.Y) * worldSize, repeat);
			_anchor = new WorldPoint(center.X - phaseX / worldSize, center.Y - phaseY / worldSize);
		}

		/// <summary>
		/// Where the world point (<paramref name="x"/>, <paramref name="y"/>) falls in the pattern, in pixels modulo
		/// <paramref name="repeat"/>. <paramref name="x"/> may be on another copy of the world (beyond 0 to 1).
		/// </summary>
		public (double X, double Y) PhaseAt(double x, double y, double worldSize, double repeat) =>
			(Wrap((x - _anchor.X) * worldSize, repeat), Wrap((y - _anchor.Y) * worldSize, repeat));

		private static double Wrap(double value, double repeat) => value - Math.Floor(value / repeat) * repeat;
	}
}
