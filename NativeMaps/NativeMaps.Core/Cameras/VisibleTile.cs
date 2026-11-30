using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// A tile the camera can see. <see cref="WorldCopy"/> says which copy of the world it is drawn in: the map repeats
	/// east and west, so when zoomed out (or near the antimeridian) the same tile can appear at several places.
	/// 0 is the main copy, -1 the one to its west, 1 the one to its east.
	/// </summary>
	public readonly record struct VisibleTile(TileCoord Tile, int WorldCopy);
}
