namespace NativeMaps.Core.Meshes
{
	/// <summary>Whether a draw uses the fill, line, circle or icon buffers of a <see cref="TileMesh"/>.</summary>
	public enum TileMeshDrawKind
	{
		Fill,
		Line,
		Circle,
		Icon,
	}

	/// <summary>
	/// One style layer's share of a tile mesh: which index range to draw for the style layer at
	/// <see cref="StyleLayerIndex"/>. Colours, widths and opacity are not baked in; they are applied when drawing, so
	/// zoom-dependent values change smoothly without rebuilding the mesh.
	/// </summary>
	public readonly record struct TileMeshDraw(int StyleLayerIndex, TileMeshDrawKind Kind, int IndexStart, int IndexCount);
}
