using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace NativeMaps.Core.Pmtiles.RangeSources
{
	/// <summary>
	/// Reads a local file with <see cref="RandomAccess"/>: each read names its own file position, so there is no shared
	/// "current position" to lock, and many tiles can load at once from different threads.
	/// </summary>
	public sealed class FileRangeSource : IRangeSource
	{
		private readonly SafeFileHandle _handle;

		public FileRangeSource(string path)
		{
			Path = path;
			_handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read,
				FileOptions.Asynchronous | FileOptions.RandomAccess);
			Length = RandomAccess.GetLength(_handle);
		}

		public string Path { get; }

		public long Length { get; }

		public async ValueTask<int> ReadAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
		{
			var total = 0;
			while (total < destination.Length)
			{
				var read = await RandomAccess.ReadAsync(_handle, destination[total..], offset + total, cancellationToken).ConfigureAwait(false);
				if (read == 0)
					break;
				total += read;
			}
			return total;
		}

		public void Dispose() => _handle.Dispose();
	}
}
