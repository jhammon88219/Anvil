using System;

namespace NativeMaps.Core.Styles
{
	/// <summary>
	/// How a <see cref="FillHatch"/> follows the zoom: stuck to the ground between whole zoom levels, the way MapLibre
	/// draws fill patterns, so it never slides past the polygon it fills while the view zooms.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The pattern is laid out in the map's pixels at the whole zoom level below the view's zoom (the reference level),
	/// so between whole levels it stretches with the ground by <see cref="Stretch"/>, from 1 to just under 2. At the
	/// next level up the pattern starts again at its own size. The levels nest exactly: counted from the world's corner,
	/// every line of one level is a line of the level above, which also has a line half way between each pair. So the
	/// shader fades those in-between lines in over the upper half of each level (<see cref="FadeIn"/>), and at the step
	/// to the next level nothing on screen changes.
	/// </para>
	/// <para>
	/// Drawn at a fixed size in screen pixels instead, the hatch stayed still on the screen while the ground stretched
	/// under it, so every wheel zoom looked like the lines scrolling across the polygon (Anvil bug U12).
	/// </para>
	/// </remarks>
	public static class HatchZoom
	{
		/// <summary>How much the pattern is stretched at <paramref name="zoom"/>: 1 at a whole zoom level, nearly 2 just below the next.</summary>
		public static double Stretch(double zoom) => Math.Pow(2, zoom - Math.Floor(zoom));

		/// <summary>
		/// How strongly the lines half way between the pattern's own are drawn at <paramref name="zoom"/>: none in the lower
		/// half of a level, rising smoothly to full just below the next, where they become that level's own lines.
		/// The shader works this out the same way from <see cref="Stretch"/>.
		/// </summary>
		public static double FadeIn(double zoom)
		{
			var t = Math.Clamp((Math.Log2(Stretch(zoom)) - 0.5) / 0.5, 0, 1);
			return t * t * (3 - 2 * t);
		}

		/// <summary>
		/// Where the world point (<paramref name="worldX"/>, <paramref name="worldY"/>) (0 to 1 across the world; X may be on
		/// another copy of it) falls in the pattern at <paramref name="zoom"/>, in reference-level pixels modulo
		/// <paramref name="repeat"/>. <paramref name="worldSize"/> is the world's width in pixels at <paramref name="zoom"/>.
		/// Worked out in doubles, so the shader adds only small numbers.
		/// </summary>
		public static (double X, double Y) Phase(double worldX, double worldY, double zoom, double worldSize, double repeat)
		{
			var referenceSize = worldSize / Stretch(zoom);
			return (Wrap(worldX * referenceSize, repeat), Wrap(worldY * referenceSize, repeat));
		}

		private static double Wrap(double value, double repeat) => value - Math.Floor(value / repeat) * repeat;
	}
}
