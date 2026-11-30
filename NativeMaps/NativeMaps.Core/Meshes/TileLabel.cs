using System.Numerics;

namespace NativeMaps.Core.Meshes
{
	/// <summary>
	/// A label a tile could show: the text for a symbol style layer at one point. Whether it is actually drawn is decided
	/// every frame by label placement, which leaves out labels that would collide.
	/// </summary>
	/// <param name="StyleLayerIndex">The symbol style layer the label belongs to.</param>
	/// <param name="Text">The text, already capitalised if the layer asks for it.</param>
	/// <param name="Position">The anchor point in tile coordinates (0 to <see cref="TileMesh.Extent"/>).</param>
	/// <param name="SortKey">The layer's ranking value for the feature; lower is placed first.</param>
	public readonly record struct TileLabel(int StyleLayerIndex, string Text, Vector2 Position, double SortKey);
}
