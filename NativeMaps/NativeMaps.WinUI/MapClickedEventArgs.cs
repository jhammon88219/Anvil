using NativeMaps.Core.Cameras;

namespace NativeMaps.WinUI
{
	/// <summary>Where a click on the map landed: on the view, and on Earth.</summary>
	/// <param name="Position">The click on the view, in device-independent pixels from its top left.</param>
	/// <param name="Location">The place on the map under it.</param>
	public sealed class MapClickedEventArgs(Windows.Foundation.Point position, GeoPoint location) : EventArgs
	{
		public Windows.Foundation.Point Position { get; } = position;

		public GeoPoint Location { get; } = location;
	}
}
