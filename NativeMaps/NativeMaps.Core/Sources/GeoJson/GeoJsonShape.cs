using System.Collections.Generic;
using NativeMaps.Core.Mvt;

namespace NativeMaps.Core.Sources.GeoJson
{
	/// <summary>
	/// One GeoJSON feature's geometry of a single kind, projected to Web Mercator world units (0 to 1 across, 0 at the
	/// top), with its properties ready for a tile. A feature whose geometry mixes kinds (a GeometryCollection) becomes
	/// several shapes sharing the same properties, because a vector tile feature has exactly one kind.
	/// </summary>
	/// <param name="Parts">
	/// Each part's coordinates, interleaved x, y. Points: one part holding every point. Lines: one part per line.
	/// Polygons: the rings in order, each polygon's outer ring followed by its holes (<paramref name="IsOuterRing"/> says
	/// which is which), without repeating the first point at the end.
	/// </param>
	internal sealed record GeoJsonShape(
		MvtGeometryType Kind,
		double[][] Parts,
		bool[]? IsOuterRing,
		KeyValuePair<string, object>[] Properties,
		double MinX,
		double MinY,
		double MaxX,
		double MaxY);
}
