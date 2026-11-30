namespace NativeMaps.Core.Mvt
{
	/// <summary>The kind of shape a vector tile feature is. The values are the ones stored in the tile.</summary>
	public enum MvtGeometryType : byte
	{
		Unknown = 0,

		/// <summary>One or more points (a place label, a POI).</summary>
		Point = 1,

		/// <summary>One or more lines (a road, a river).</summary>
		LineString = 2,

		/// <summary>One or more polygons, each an outer ring plus optional holes (a lake, a park).</summary>
		Polygon = 3,
	}
}
