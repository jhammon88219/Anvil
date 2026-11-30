namespace NativeMaps.Core.Cameras
{
	/// <summary>A place on Earth in degrees: longitude east of Greenwich, latitude north of the equator.</summary>
	public readonly record struct GeoPoint(double Longitude, double Latitude);
}
