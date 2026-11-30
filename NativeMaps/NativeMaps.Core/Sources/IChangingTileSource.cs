using System;

namespace NativeMaps.Core.Sources
{
	/// <summary>
	/// A tile source whose tiles can change while it is on the map, such as data the app updates (live alerts, a moving
	/// vehicle, a user's drawing). A map showing it listens for <see cref="TilesChanged"/> and loads its tiles again.
	/// </summary>
	public interface IChangingTileSource : ITileSource
	{
		/// <summary>
		/// The source's tiles are different now. May be raised on any thread. A map keeps drawing the old tiles until the
		/// new ones are ready, so the change never blinks.
		/// </summary>
		event EventHandler? TilesChanged;
	}
}
