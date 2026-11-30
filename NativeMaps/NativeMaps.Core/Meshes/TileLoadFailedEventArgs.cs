using System;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Meshes
{
	/// <summary>Which tile <see cref="TileMeshCache"/> could not load, why, and whether it will be tried again.</summary>
	public sealed class TileLoadFailedEventArgs(TileCoord tile, Exception exception, TimeSpan? retryAfter = null) : EventArgs
	{
		public TileCoord Tile { get; } = tile;

		public Exception Exception { get; } = exception;

		/// <summary>
		/// How long until the tile may be asked for again, when the source failed to deliver it (a dropped connection, a
		/// timeout, a server error). Null when the tile arrived but could not be decoded: it stays blank for good.
		/// </summary>
		public TimeSpan? RetryAfter { get; } = retryAfter;
	}
}
