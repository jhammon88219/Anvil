using NativeMaps.Core.Cameras;

namespace NativeMaps.WinUI
{
	/// <summary>Where the pointer is (or a click landed): on the view, on Earth, and in which pane.</summary>
	/// <param name="position">On the view, in device-independent pixels from its top left.</param>
	/// <param name="location">The place on the map under it.</param>
	/// <param name="pane">The pane it is in (see <see cref="MapView.Panes"/>); 0 when the view is not split.</param>
	public sealed class MapPointerEventArgs(Windows.Foundation.Point position, GeoPoint location, int pane = 0) : EventArgs
	{
		public Windows.Foundation.Point Position { get; } = position;

		public GeoPoint Location { get; } = location;

		public int Pane { get; } = pane;
	}
}
