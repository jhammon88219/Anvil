using System;
using System.Threading;
using System.Threading.Tasks;

namespace NativeMaps.Core.Pmtiles.RangeSources
{
	/// <summary>An archive already in memory: tests, or a small archive embedded in an app.</summary>
	public sealed class MemoryRangeSource : IRangeSource
	{
		private readonly ReadOnlyMemory<byte> _data;

		public MemoryRangeSource(ReadOnlyMemory<byte> data) => _data = data;

		public long Length => _data.Length;

		public ValueTask<int> ReadAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
		{
			cancellationToken.ThrowIfCancellationRequested();
			if (offset < 0)
				throw new ArgumentOutOfRangeException(nameof(offset));
			if (offset >= _data.Length)
				return new ValueTask<int>(0);
			var available = _data.Span[(int)offset..];
			var count = Math.Min(available.Length, destination.Length);
			available[..count].CopyTo(destination.Span);
			return new ValueTask<int>(count);
		}

		public void Dispose()
		{
		}
	}
}
