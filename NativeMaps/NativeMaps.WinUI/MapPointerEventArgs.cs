using NativeMaps.Core.Cameras;

namespace NativeMaps.WinUI
{
	/// <summary>Where the pointer is (or a click landed): on the view, and on Earth.</summary>
	/// <param name="position">On the view, in device-independent pixels from its top left.</param>
	/// <param name="location">The place on the map under it.</param>
	public sealed class MapPointerEventArgs(Windows.Foundation.Point position, GeoPoint location) : EventArgs
	{
		public Windows.Foundation.Point Position { get; } = position;

		public GeoPoint Location { get; } = location;
	}
}
