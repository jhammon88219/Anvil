using System.Collections.Generic;
using System.Numerics;

namespace NativeMaps.Core.Meshes
{
	/// <summary>
	/// A label a tile could write along a line, such as a street name: the text and the line's path. Where along the
	/// path it appears, how often, and whether it fits at all are decided every frame by label placement.
	/// </summary>
	/// <param name="StyleLayerIndex">The symbol style layer the label belongs to.</param>
	/// <param name="Text">The text, already capitalised if the layer asks for it.</param>
	/// <param name="Path">The line, in tile coordinates (0 to <see cref="TileMesh.Extent"/>), at least two points.</param>
	/// <param name="SortKey">The layer's ranking value for the feature; lower is placed first.</param>
	public sealed record TileLineLabel(int StyleLayerIndex, string Text, IReadOnlyList<Vector2> Path, double SortKey);
}
