using System;

namespace NativeMaps.Core.Styles
{
	/// <summary>Which diagonal lines a <see cref="FillHatch"/> draws; combine them for a cross-hatch.</summary>
	[Flags]
	public enum HatchLines
	{
		None = 0,

		/// <summary>Solid lines rising to the right: "/".</summary>
		Forward = 1,

		/// <summary>Solid lines falling to the right: "\".</summary>
		Backward = 2,

		/// <summary>Dashed lines rising to the right: "/" drawn as two dashes per tile.</summary>
		ForwardDashed = 4,
	}

	/// <summary>
	/// Diagonal hatching that fills a polygon instead of a solid colour, as maps mark a significant or restricted area.
	/// The pattern repeats every <see cref="TileSize"/> pixels across and down at each whole zoom level, and is fixed to the
	/// ground: it moves and turns with the map, and between whole levels it stretches with it (up to twice its size), new
	/// lines fading in half way between the old, so it never slides past the polygon it fills (<see cref="HatchZoom"/>).
	/// </summary>
	/// <param name="TileSize">The repeat, in pixels. Solid lines run through each tile's two diagonals and corners, so they are
	/// TileSize / sqrt(2) apart; dashed lines run only through one diagonal, twice as far apart.</param>
	/// <param name="LineWidth">The line thickness in pixels.</param>
	/// <param name="Lines">Which lines.</param>
	/// <remarks>
	/// The dashes sit at 9 to 41 and 59 to 91 percent along the tile's diagonal, so every gap is the same, across tile
	/// seams too. The lines are drawn in the fill layer's colour and opacity; the hatch has no background of its own (put a
	/// solid fill under it for one).
	/// </remarks>
	public sealed record FillHatch(float TileSize, float LineWidth, HatchLines Lines)
	{
		/// <summary>The fraction of the tile's diagonal each dash starts and ends at: two dashes, every gap the same.</summary>
		public static readonly (float Start, float End)[] Dashes = [(0.09f, 0.41f), (0.59f, 0.91f)];

		/// <summary>
		/// Whether the hatch inks the pattern point (<paramref name="x"/>, <paramref name="y"/>) in pixels: on a line, by
		/// its centre, within half the line width. The renderer's shader draws the same pattern, smoothing the edges; this is
		/// its reference, for tests and for anything drawing the hatch elsewhere (a legend swatch).
		/// </summary>
		public bool Inks(float x, float y)
		{
			var tile = TileSize;
			var qx = x - MathF.Floor(x / tile) * tile;
			var qy = y - MathF.Floor(y / tile) * tile;
			var half = LineWidth / 2;
			static float DistanceToNearest(float along, float tile) => MathF.Abs(along - MathF.Round(along / tile) * tile) / MathF.Sqrt(2);
			if (Lines.HasFlag(HatchLines.Forward) && DistanceToNearest(qx + qy, tile) <= half)
				return true;
			if (Lines.HasFlag(HatchLines.Backward) && DistanceToNearest(qx - qy, tile) <= half)
				return true;
			if (Lines.HasFlag(HatchLines.ForwardDashed) && MathF.Abs(qx + qy - tile) / MathF.Sqrt(2) <= half)
			{
				// How far along the tile's rising diagonal, from its bottom-left corner (0, tile) to its top-right (tile, 0).
				var u = (qx - qy + tile) / (2 * tile);
				foreach (var (start, end) in Dashes)
				{
					if (u >= start && u <= end)
						return true;
				}
			}
			return false;
		}
	}
}
