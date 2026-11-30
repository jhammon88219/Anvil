namespace NativeMaps.Core.Pmtiles
{
	/// <summary>What kind of tiles a PMTiles archive holds. The byte values are the ones stored in the header.</summary>
	public enum PmtilesTileType : byte
	{
		Unknown = 0,

		/// <summary>Mapbox Vector Tiles (protobuf), the format of the Protomaps basemap.</summary>
		Mvt = 1,

		Png = 2,
		Jpeg = 3,
		Webp = 4,
		Avif = 5,
	}
}
