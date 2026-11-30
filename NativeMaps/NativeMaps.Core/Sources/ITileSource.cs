using System.Threading;
using System.Threading.Tasks;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Sources
{
	/// <summary>
	/// Anywhere vector tiles come from: a local PMTiles file, PMTiles over HTTP, a tile server, a database, or tiles an
	/// app makes itself. A map can show several sources at once; each style layer names the source it draws from.
	/// </summary>
	/// <remarks>
	/// Implementations must be safe to call from several threads at once, since tiles load in parallel in the background.
	/// </remarks>
	public interface ITileSource
	{
		/// <summary>The shallowest zoom the source has tiles for.</summary>
		int MinZoom { get; }

		/// <summary>The deepest zoom the source has tiles for; deeper views enlarge these tiles ("overzoom").</summary>
		int MaxZoom { get; }

		/// <summary>The tile as Mapbox Vector Tile bytes, decompressed, or null if the source has no such tile.</summary>
		ValueTask<byte[]?> GetTileAsync(TileCoord tile, CancellationToken cancellationToken = default);
	}
}
