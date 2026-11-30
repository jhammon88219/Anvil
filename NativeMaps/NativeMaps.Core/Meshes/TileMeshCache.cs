using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Core.Meshes
{
	/// <summary>
	/// Loads one source's tiles, builds their meshes for a style in the background and keeps the most recently used ones.
	/// </summary>
	/// <remarks>
	/// A renderer asks <see cref="TryGet"/> for each visible tile every frame. A miss starts a load (only one per tile,
	/// however often it is asked) and returns false; when the mesh is ready <see cref="TileLoaded"/> fires so the view can
	/// draw again. A tile the source does not have, or one that fails to decode, is stored as an empty mesh so it is not
	/// fetched again and again; decode failures also raise <see cref="TileFailed"/>.
	/// <para>
	/// A tile the SOURCE fails to deliver (a dropped connection, a timeout, a server error) is not stored: the next ask
	/// tries again, but only after a wait that doubles with each failure in a row (1 second, 2, 4 and so on, at most a
	/// minute), so an offline map does not hammer the network. <see cref="TileFailed"/> says how long the wait is, and
	/// <see cref="RetryDue"/> fires when it is over so the view can draw again and ask. A tile is only tried again when
	/// it is asked for, so tiles that have scrolled out of view are left alone.
	/// </para>
	/// A cache serves one style: when the style changes, make a new cache.
	/// </remarks>
	public sealed class TileMeshCache
	{
		private static readonly TimeSpan FirstRetryWait = TimeSpan.FromSeconds(1);
		private static readonly TimeSpan LongestRetryWait = TimeSpan.FromMinutes(1);

		private readonly ITileSource _source;
		private readonly MapStyle _style;
		private readonly int _capacity;
		private readonly TimeProvider _time;
		private readonly Lock _gate = new();
		private readonly Dictionary<TileCoord, LinkedListNode<TileMesh>> _meshes = new();
		private readonly LinkedList<TileMesh> _newestFirst = new();
		private readonly Dictionary<TileCoord, Task<TileMesh>> _loading = new();
		private readonly Dictionary<TileCoord, SourceFailure> _failures = new();

		/// <param name="source">Where the tiles come from.</param>
		/// <param name="sourceName">The name the style's layers use for this source.</param>
		/// <param name="style">The style to build meshes for.</param>
		/// <param name="capacity">How many meshes to keep.</param>
		/// <param name="timeProvider">The clock for retry waits; tests pass one they can move forward by hand.</param>
		public TileMeshCache(ITileSource source, string sourceName, MapStyle style, int capacity = 256,
			TimeProvider? timeProvider = null)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(sourceName);
			ArgumentNullException.ThrowIfNull(style);
			if (capacity < 1)
				throw new ArgumentOutOfRangeException(nameof(capacity));
			_source = source;
			SourceName = sourceName;
			_style = style;
			_capacity = capacity;
			_time = timeProvider ?? TimeProvider.System;
		}

		// How many times in a row the source has failed this tile, and when it may be asked for again.
		private readonly record struct SourceFailure(int Attempts, DateTimeOffset RetryAt);

		public ITileSource Source => _source;

		public string SourceName { get; }

		/// <summary>A tile's mesh is ready. Raised on a background thread.</summary>
		public event EventHandler<TileCoord>? TileLoaded;

		/// <summary>
		/// A tile could not be read or decoded. <see cref="TileLoadFailedEventArgs.RetryAfter"/> says whether it will be
		/// tried again. Raised on a background thread.
		/// </summary>
		public event EventHandler<TileLoadFailedEventArgs>? TileFailed;

		/// <summary>
		/// A failed tile's wait is over: asking for it again (<see cref="TryGet"/>) will fetch it. Raised on a background
		/// thread; a view answers by drawing again.
		/// </summary>
		public event EventHandler<TileCoord>? RetryDue;

		public MapStyle Style => _style;

		public int Count
		{
			get
			{
				lock (_gate)
					return _meshes.Count;
			}
		}

		/// <summary>The mesh if it is ready; otherwise starts loading it (once) and returns false.</summary>
		public bool TryGet(TileCoord tile, [NotNullWhen(true)] out TileMesh? mesh)
		{
			lock (_gate)
			{
				if (TryGetCached(tile, out mesh))
					return true;
				StartLoad(tile);
				return false;
			}
		}

		/// <summary>
		/// The mesh only if it is already loaded; never starts a load. Used to find a parent or child tile to show in
		/// place of one still loading, without fetching tiles nobody asked for.
		/// </summary>
		public bool TryPeek(TileCoord tile, [NotNullWhen(true)] out TileMesh? mesh)
		{
			lock (_gate)
				return TryGetCached(tile, out mesh);
		}

		/// <summary>
		/// The mesh, loading it if needed. A tile the source lacks, or one it failed to deliver (and is still waiting to
		/// retry), gives an empty mesh.
		/// </summary>
		public Task<TileMesh> GetAsync(TileCoord tile)
		{
			lock (_gate)
			{
				if (TryGetCached(tile, out var mesh))
					return Task.FromResult(mesh);
				return StartLoad(tile) ?? Task.FromResult(TileMesh.Empty(tile));
			}
		}

		// Call with the lock held.
		private bool TryGetCached(TileCoord tile, [NotNullWhen(true)] out TileMesh? mesh)
		{
			if (_meshes.TryGetValue(tile, out var node))
			{
				_newestFirst.Remove(node);
				_newestFirst.AddFirst(node);
				mesh = node.Value;
				return true;
			}
			mesh = null;
			return false;
		}

		// Call with the lock held. Null while the tile is waiting out a retry.
		private Task<TileMesh>? StartLoad(TileCoord tile)
		{
			if (_loading.TryGetValue(tile, out var running))
				return running;
			if (_failures.TryGetValue(tile, out var failed) && _time.GetUtcNow() < failed.RetryAt)
				return null;
			var task = Task.Run(() => LoadAsync(tile));
			_loading[tile] = task;
			return task;
		}

		private async Task<TileMesh> LoadAsync(TileCoord tile)
		{
			byte[]? bytes;
			try
			{
				bytes = await _source.GetTileAsync(tile).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				return SourceFailed(tile, exception);
			}

			TileMesh mesh;
			Exception? failure = null;
			try
			{
				mesh = bytes is null
					? TileMesh.Empty(tile)
					: new TileMeshBuilder(_style, SourceName).Build(tile, MvtTile.Parse(bytes));
			}
			catch (Exception exception)
			{
				// The bytes arrived but are not a tile we can draw: fetching them again would give the same bytes.
				failure = exception;
				mesh = TileMesh.Empty(tile);
			}

			lock (_gate)
			{
				_loading.Remove(tile);
				_failures.Remove(tile);
				if (!_meshes.ContainsKey(tile))
				{
					_meshes[tile] = _newestFirst.AddFirst(mesh);
					while (_meshes.Count > _capacity)
					{
						var oldest = _newestFirst.Last!;
						_newestFirst.RemoveLast();
						_meshes.Remove(oldest.Value.Tile);
					}
				}
			}

			if (failure != null)
				TileFailed?.Invoke(this, new TileLoadFailedEventArgs(tile, failure));
			TileLoaded?.Invoke(this, tile);
			return mesh;
		}

		// The source could not deliver the tile. Nothing is cached, so a later ask fetches it again once the wait is over.
		private TileMesh SourceFailed(TileCoord tile, Exception exception)
		{
			TimeSpan wait;
			lock (_gate)
			{
				_loading.Remove(tile);
				var attempts = _failures.TryGetValue(tile, out var previous) ? previous.Attempts + 1 : 1;
				wait = RetryWait(attempts);
				var now = _time.GetUtcNow();
				_failures[tile] = new SourceFailure(attempts, now + wait);
				ForgetFinishedWaits(now);
			}

			_ = RaiseRetryDueAsync(tile, wait);
			TileFailed?.Invoke(this, new TileLoadFailedEventArgs(tile, exception, wait));
			return TileMesh.Empty(tile);
		}

		// 1 second after the first failure, doubling each time, never more than a minute.
		private static TimeSpan RetryWait(int attempts)
		{
			var doublings = Math.Min(attempts - 1, 10);
			var wait = FirstRetryWait * (1 << doublings);
			return wait < LongestRetryWait ? wait : LongestRetryWait;
		}

		// Call with the lock held. Keeps the failure list from growing without end while panning offline: once it holds
		// more tiles than the cache does, tiles whose wait is over are forgotten (if asked for again they simply start
		// over at a 1 second wait).
		private void ForgetFinishedWaits(DateTimeOffset now)
		{
			if (_failures.Count <= _capacity)
				return;
			foreach (var (tile, failure) in _failures)
			{
				if (failure.RetryAt <= now)
					_failures.Remove(tile);
			}
		}

		private async Task RaiseRetryDueAsync(TileCoord tile, TimeSpan wait)
		{
			await Task.Delay(wait, _time).ConfigureAwait(false);
			RetryDue?.Invoke(this, tile);
		}
	}
}
