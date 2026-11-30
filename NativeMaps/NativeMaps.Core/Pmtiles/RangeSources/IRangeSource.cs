using System;
using System.Threading;
using System.Threading.Tasks;

namespace NativeMaps.Core.Pmtiles.RangeSources
{
	/// <summary>
	/// Somewhere a PMTiles archive's bytes can be read from at any position: a local file, a stream, memory, or later
	/// perhaps HTTP range requests. The archive only ever asks for "these bytes at this offset".
	/// </summary>
	public interface IRangeSource : IDisposable
	{
		/// <summary>
		/// Fills <paramref name="destination"/> with the bytes starting at <paramref name="offset"/> and returns how
		/// many were read. Fewer than asked for means the source ended. Safe to call from several threads at once.
		/// </summary>
		ValueTask<int> ReadAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default);
	}
}
