namespace Anvil.Models
{
	/// <summary>
	/// Warnings to SHOW on the map: the camera frames their box and their outlines flash. Raised by
	/// <c>WarningsViewModel.FocusRequested</c> for a NowCast tile's arrows (one warning), a tile's state line (that state's
	/// set) and a Warnings list row (one warning); the native map's alerts overlay does the fly and the flash.
	/// </summary>
	/// <param name="GeometryJson">The outline to flash as a GeoJSON geometry: one polygon, or a GeometryCollection of a
	/// state's set. It comes with the request, so the flash shows even while the warning layer or that type is hidden.</param>
	/// <param name="West">The box to frame: the union of the warnings' boxes, in degrees.</param>
	public sealed record WarningFocus(string GeometryJson, double West, double South, double East, double North);
}
