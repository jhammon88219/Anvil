namespace NativeMaps.Core.Pmtiles
{
	/// <summary>How a part of a PMTiles archive is compressed. The byte values are the ones stored in the header.</summary>
	public enum PmtilesCompression : byte
	{
		Unknown = 0,
		None = 1,
		Gzip = 2,
		Brotli = 3,
		Zstd = 4,
	}
}
