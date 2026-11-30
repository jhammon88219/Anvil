using System.Numerics;

namespace NativeMaps.Core.Tessellation
{
	/// <summary>
	/// One corner of the square a dot is drawn in. <see cref="Position"/> is the dot's centre; the shader moves it out to
	/// <see cref="Corner"/> times the dot's outer radius in pixels and draws the round dot inside the square, so a dot keeps
	/// its size at every zoom without being rebuilt.
	/// </summary>
	/// <param name="Position">The dot's centre, in tile coordinates.</param>
	/// <param name="Corner">Which corner: each of X and Y is -1 or 1.</param>
	public readonly record struct CircleVertex(Vector2 Position, Vector2 Corner);
}
