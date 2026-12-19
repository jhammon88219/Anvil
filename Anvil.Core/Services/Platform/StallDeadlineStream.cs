using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Anvil.Services
{
	/// <summary>
	/// A response body that must keep moving: a read that gets nothing for <see cref="DefaultStallAfter"/> fails with an
	/// <see cref="IOException"/>, the same as a dropped connection.
	/// </summary>
	/// <remarks>
	/// Important: HttpClient.Timeout ends at the HEADERS for a streamed request (ResponseHeadersRead). Without this, a
	/// connection that goes silent mid-body waits forever, and a live poll waits while holding the loop gate (docs/bugs.md S48).
	/// The deadline is per READ, not for the whole body, so a big volume on a slow line is never cut off.
	/// </remarks>
	internal sealed class StallDeadlineStream : Stream
	{
		internal static readonly TimeSpan DefaultStallAfter = TimeSpan.FromSeconds(30);

		private readonly Stream _inner;
		private readonly TimeSpan _stallAfter;
		private readonly CancellationTokenSource _deadline = new();

		public StallDeadlineStream(Stream inner, TimeSpan? stallAfter = null)
		{
			_inner = inner;
			_stallAfter = stallAfter ?? DefaultStallAfter;
		}

		public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
		{
			// One source for the whole body (re-armed per read) rather than a linked one per 64 KB chunk.
			using var callerCancel = cancellationToken.UnsafeRegister(static s => ((CancellationTokenSource)s!).Cancel(), _deadline);
			_deadline.CancelAfter(_stallAfter);
			try
			{
				return await _inner.ReadAsync(buffer, _deadline.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException ex)
			{
				// The caller's cancel stays a cancel; our deadline is a failure (docs/bugs.md S1).
				cancellationToken.ThrowIfCancellationRequested();
				throw new IOException($"The download stalled: nothing arrived for {_stallAfter.TotalSeconds:0.#} seconds.", ex);
			}
			finally
			{
				_deadline.CancelAfter(Timeout.InfiniteTimeSpan); // time spent between reads is ours, not the server's
			}
		}

		public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
			ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

		public override int Read(byte[] buffer, int offset, int count) =>
			throw new NotSupportedException("Read asynchronously: a blocking read has no deadline.");

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				_deadline.Dispose();
				_inner.Dispose();
			}
			base.Dispose(disposing);
		}

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
	}
}
