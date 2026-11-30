namespace NativeMaps.Core.Cameras
{
	/// <summary>
	/// A place on the flat Web Mercator world, scaled so the whole world is the square 0..1 by 0..1: X grows east from
	/// the antimeridian, Y grows south from the top edge (about 85.05 degrees north). Tile maths is simplest here.
	/// </summary>
	public readonly record struct WorldPoint(double X, double Y);
}
