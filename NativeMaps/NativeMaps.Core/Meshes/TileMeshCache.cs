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
	/// <para>
	/// When the source's data changes, <see cref="Reload"/> marks every kept mesh as out of date. An out-of-date mesh is
	/// still handed out while its replacement loads, so changing data never blinks off and back on. <see cref="Restyle"/>
	/// does the same for a style whose layers sit where they did but pick features differently (a changed filter).
	/// </para>
	/// Any other style change needs a new cache.
	/// </remarks>
	public sealed class TileMeshCache
	{
		private static readonly TimeSpan FirstRetryWait = TimeSpan.FromSeconds(1);
		private static readonly TimeSpan LongestRetryWait = TimeSpan.FromMinutes(1);

		private readonly ITileSource _source;
		private MapStyle _style;
		private readonly int _capacity;
		private readonly TimeProvider _time;

		// Taken only through Hold, never with the lock keyword: see Hold.
		private readonly Lock _gate = new();
		private readonly Dictionary<TileCoord, LinkedListNode<CachedMesh>> _meshes = new();
		private readonly LinkedList<CachedMesh> _newestFirst = new();
		private readonly Dictionary<TileCoord, Loading> _loading = new();
		private readonly Dictionary<TileCoord, SourceFailure> _failures = new();

		// Which version of the source's data is current. Reload moves it on; a mesh or load from an older version is out
		// of date.
		private int _generation;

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

		// Takes the gate without ever blocking the thread. The UI thread calls TryGet every frame from inside XAML's
		// Rendering event. When a background load holds the gate, a blocking wait on that thread (an STA thread) pumps
		// window messages while it waits; XAML then runs again inside its own Rendering event and ends the app with
		// "Reentrancy was detected" (0xC000027B), which was the intermittent start-up crash. The gate is only held for
		// a few dictionary steps, so spinning until it is free costs next to nothing, and spinning never pumps messages.
		private Held Hold()
		{
			var spin = new SpinWait();
			while (!_gate.TryEnter())
				spin.SpinOnce();
			return new Held(_gate);
		}

		// Releases the gate at the end of a using block.
		private readonly ref struct Held
		{
			private readonly Lock _gate;

			public Held(Lock gate) => _gate = gate;

			public void Dispose() => _gate.Exit();
		}

		// A kept mesh and the data version it was built from.
		private readonly record struct CachedMesh(TileMesh Mesh, int Generation);

		// A load in flight and the data version it started under.
		private readonly record struct Loading(Task<TileMesh> Task, int Generation);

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

		/// <summary>The style meshes are being built for now.</summary>
		public MapStyle Style
		{
			get
			{
				using (Hold())
					return _style;
			}
		}

		public int Count
		{
			get
			{
				using (Hold())
					return _meshes.Count;
			}
		}

		/// <summary>
		/// The source's data changed (see <see cref="IChangingTileSource"/>): every kept mesh is loaded again the next time
		/// it is asked for, and handed out as it is until then. Failed tiles are tried again at once.
		/// </summary>
		public void Reload()
		{
			using (Hold())
			{
				_generation++;
				_failures.Clear();
			}
		}

		/// <summary>
		/// Builds meshes for <paramref name="style"/> from now on, showing the kept ones until each is rebuilt, as
		/// <see cref="Reload"/> does. Only for a style with this source's layers at the same positions and of the same
		/// kinds (<see cref="TileMeshBuilder.HasSameLayout"/>): a kept mesh still names its layers by position, so it must
		/// still draw with the right ones while it waits.
		/// </summary>
		public void Restyle(MapStyle style)
		{
			ArgumentNullException.ThrowIfNull(style);
			using (Hold())
			{
				_style = style;
				_generation++;
			}
		}

		/// <summary>
		/// The mesh if one is kept, even an out-of-date one (its replacement then starts loading); otherwise starts loading
		/// it (once) and returns false.
		/// </summary>
		public bool TryGet(TileCoord tile, [NotNullWhen(true)] out TileMesh? mesh)
		{
			using (Hold())
			{
				if (TryGetCached(tile, out var cached))
				{
					if (cached.Generation != _generation)
						StartLoad(tile);
					mesh = cached.Mesh;
					return true;
				}
				StartLoad(tile);
				mesh = null;
				return false;
			}
		}

		/// <summary>
		/// The mesh only if it is already loaded; never starts a load. Used to find a parent or child tile to show in
		/// place of one still loading, without fetching tiles nobody asked for.
		/// </summary>
		public bool TryPeek(TileCoord tile, [NotNullWhen(true)] out TileMesh? mesh)
		{
			using (Hold())
			{
				var found = TryGetCached(tile, out var cached);
				mesh = found ? cached.Mesh : null;
				return found;
			}
		}

		/// <summary>
		/// The up-to-date mesh, loading it if needed. A tile the source lacks, or one it failed to deliver (and is still
		/// waiting to retry), gives an empty mesh, or the out-of-date one if there is one.
		/// </summary>
		public Task<TileMesh> GetAsync(TileCoord tile)
		{
			using (Hold())
			{
				var found = TryGetCached(tile, out var cached);
				if (found && cached.Generation == _generation)
					return Task.FromResult(cached.Mesh);
				return StartLoad(tile) ?? Task.FromResult(found ? cached.Mesh : TileMesh.Empty(tile));
			}
		}

		// Call with the lock held.
		private bool TryGetCached(TileCoord tile, out CachedMesh cached)
		{
			if (_meshes.TryGetValue(tile, out var node))
			{
				_newestFirst.Remove(node);
				_newestFirst.AddFirst(node);
				cached = node.Value;
				return true;
			}
			cached = default;
			return false;
		}

		// Call with the lock held. Null while the tile is waiting out a retry. A load started under older data does not
		// count: a new one starts beside it.
		private Task<TileMesh>? StartLoad(TileCoord tile)
		{
			if (_loading.TryGetValue(tile, out var running) && running.Generation == _generation)
				return running.Task;
			if (_failures.TryGetValue(tile, out var failed) && _time.GetUtcNow() < failed.RetryAt)
				return null;
			var generation = _generation;
			var style = _style;
			var task = Task.Run(() => LoadAsync(tile, generation, style));
			_loading[tile] = new Loading(task, generation);
			return task;
		}

		// The style is taken when the load starts, with its generation, so a mesh is always built for the style its
		// generation stands for.
		private async Task<TileMesh> LoadAsync(TileCoord tile, int generation, MapStyle style)
		{
			byte[]? bytes;
			try
			{
				bytes = await _source.GetTileAsync(tile).ConfigureAwait(false);
			}
			catch (Exception exception)
			{
				return SourceFailed(tile, generation, exception);
			}

			TileMesh mesh;
			Exception? failure = null;
			try
			{
				mesh = bytes is null
					? TileMesh.Empty(tile)
					: new TileMeshBuilder(style, SourceName).Build(tile, MvtTile.Parse(bytes));
			}
			catch (Exception exception)
			{
				// The bytes arrived but are not a tile we can draw: fetching them again would give the same bytes.
				failure = exception;
				mesh = TileMesh.Empty(tile);
			}

			using (Hold())
			{
				FinishLoading(tile, generation);
				if (generation == _generation)
					_failures.Remove(tile);
				if (_meshes.TryGetValue(tile, out var node))
				{
					// Never replace a mesh with one built from older data (two loads can finish out of order).
					if (node.Value.Generation <= generation)
						node.Value = new CachedMesh(mesh, generation);
				}
				else
				{
					_meshes[tile] = _newestFirst.AddFirst(new CachedMesh(mesh, generation));
					while (_meshes.Count > _capacity)
					{
						var oldest = _newestFirst.Last!;
						_newestFirst.RemoveLast();
						_meshes.Remove(oldest.Value.Mesh.Tile);
					}
				}
			}

			if (failure != null)
				TileFailed?.Invoke(this, new TileLoadFailedEventArgs(tile, failure));
			TileLoaded?.Invoke(this, tile);
			return mesh;
		}

		// Call with the lock held. Only forgets the load if it is still the one on record (a newer one may have replaced it).
		private void FinishLoading(TileCoord tile, int generation)
		{
			if (_loading.TryGetValue(tile, out var running) && running.Generation == generation)
				_loading.Remove(tile);
		}

		// The source could not deliver the tile. Nothing is cached, so a later ask fetches it again once the wait is over.
		// A failure under data that has since changed is not counted: the new data gets a fresh try.
		private TileMesh SourceFailed(TileCoord tile, int generation, Exception exception)
		{
			TimeSpan wait;
			using (Hold())
			{
				FinishLoading(tile, generation);
				if (generation != _generation)
					return TileMesh.Empty(tile);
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
