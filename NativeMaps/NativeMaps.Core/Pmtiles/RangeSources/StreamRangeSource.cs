using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NativeMaps.Core.Pmtiles.RangeSources
{
	/// <summary>
	/// Any seekable <see cref="Stream"/>. A stream has one shared position, so reads take turns behind a lock;
	/// prefer <see cref="FileRangeSource"/> for files, which has no such bottleneck.
	/// </summary>
	public sealed class StreamRangeSource : IRangeSource
	{
		private readonly Stream _stream;
		private readonly bool _leaveOpen;
		private readonly SemaphoreSlim _gate = new(1, 1);

		public StreamRangeSource(Stream stream, bool leaveOpen = false)
		{
			ArgumentNullException.ThrowIfNull(stream);
			if (!stream.CanSeek || !stream.CanRead)
				throw new ArgumentException("The stream must be readable and seekable.", nameof(stream));
			_stream = stream;
			_leaveOpen = leaveOpen;
		}

		public async ValueTask<int> ReadAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
		{
			await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
			try
			{
				_stream.Position = offset;
				var total = 0;
				while (total < destination.Length)
				{
					var read = await _stream.ReadAsync(destination[total..], cancellationToken).ConfigureAwait(false);
					if (read == 0)
						break;
					total += read;
				}
				return total;
			}
			finally
			{
				_gate.Release();
			}
		}

		public void Dispose()
		{
			if (!_leaveOpen)
				_stream.Dispose();
			_gate.Dispose();
		}
	}
}
