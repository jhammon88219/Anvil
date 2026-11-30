using System.Numerics;
using NativeMaps.Core.Styles;

namespace NativeMaps.Core.Tessellation
{
	/// <summary>
	/// One corner of an icon placed at a point of a tile. <see cref="Position"/> is the point; the shader moves the corner
	/// <see cref="Offset"/> pixels from it (on the map or on the screen, as the layer's alignment says), so an icon keeps
	/// its size at every zoom without being rebuilt.
	/// </summary>
	/// <param name="Position">The point the icon is placed on, in tile coordinates.</param>
	/// <param name="Offset">The corner's place in pixels from the point, already shifted and turned (x right, y down).</param>
	/// <param name="Color">The corner's colour, straight alpha.</param>
	public readonly record struct PlacedIconVertex(Vector2 Position, Vector2 Offset, ColorRgba Color);
}
