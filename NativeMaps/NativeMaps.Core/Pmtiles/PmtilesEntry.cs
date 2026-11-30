namespace NativeMaps.Core.Pmtiles
{
	/// <summary>
	/// One entry of a PMTiles directory. With <see cref="RunLength"/> of 1 or more, it covers that many consecutive tile
	/// ids starting at <see cref="TileId"/>, all sharing the same tile bytes (a run of identical ocean tiles costs one
	/// entry). With <see cref="RunLength"/> 0, it points at a leaf directory that covers ids from <see cref="TileId"/>
	/// up to the next entry's id.
	/// </summary>
	/// <param name="TileId">The first tile id the entry covers.</param>
	/// <param name="Offset">Where the bytes start: from the tile data section for tiles, from the leaf directories section for leaves.</param>
	/// <param name="Length">How many bytes, still compressed.</param>
	/// <param name="RunLength">How many consecutive ids share the bytes, or 0 for a leaf directory pointer.</param>
	public readonly record struct PmtilesEntry(ulong TileId, ulong Offset, uint Length, uint RunLength)
	{
		public bool IsLeafPointer => RunLength == 0;
	}
}
