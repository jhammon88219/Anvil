using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Cameras
{
	/// <summary>A tile the camera can see. There is one world, so each tile appears at most once.</summary>
	public readonly record struct VisibleTile(TileCoord Tile);
}
