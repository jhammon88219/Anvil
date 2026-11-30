using System.Numerics;

namespace NativeMaps.Core.Tessellation
{
	/// <summary>
	/// One corner of a line's triangle strip. <see cref="Position"/> is the point on the line's centre; the shader moves
	/// it sideways by <see cref="Extrusion"/> times half the line width in pixels. Because the widening happens on the
	/// GPU in pixels, a line keeps its width at every zoom without its triangles being rebuilt.
	/// </summary>
	/// <param name="Position">The centre-line point, in tile coordinates.</param>
	/// <param name="Extrusion">The sideways direction, 1 long on straight stretches and longer at corners (the miter).</param>
	/// <param name="Distance">How far along the line this point is from where the line starts in the tile, in tile units:
	/// what a dashed line measures its dashes along.</param>
	public readonly record struct LineVertex(Vector2 Position, Vector2 Extrusion, float Distance = 0);
}
