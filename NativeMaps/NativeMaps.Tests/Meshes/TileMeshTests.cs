using System.Numerics;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Pmtiles.RangeSources;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Tiles;
using NativeMaps.Tests.Fixtures;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Tests.Meshes
{
	public class TileMeshBuilderTests
	{
		private static readonly ColorRgba Blue = ColorRgba.FromHex("#00f");
		private static readonly ColorRgba White = ColorRgba.FromHex("#fff");

		private const string Basemap = "basemap";

		private static readonly MapStyle Style = new("test",
		[
			new BackgroundStyleLayer("background", Blue),
			new FillStyleLayer("water", Basemap, "water", Blue),
			new LineStyleLayer("highways", Basemap, "roads", White, 2) { Filter = Is("kind", "highway") },
			new LineStyleLayer("water_outline", Basemap, "water", White, 1),
			new FillStyleLayer("nothing_here", Basemap, "buildings", White),
		]);

		private static readonly TileCoord Tile = new(10, 246, 408);

		private static TileMesh Build(byte[] tile) => new TileMeshBuilder(Style, Basemap).Build(Tile, MvtTile.Parse(tile));

		[Fact]
		public void OnlyLayersOfTheTilesOwnSourceAreBuilt()
		{
			var tile = new MvtTileBuilder();
			tile.Layer("water").Feature(MvtGeometryType.Polygon, GeometryCommands.Polygon(new[] { (0, 0), (10, 0), (10, 10), (0, 10) }));
			var style = new MapStyle("two sources",
			[
				new FillStyleLayer("basemap_water", Basemap, "water", Blue),
				new FillStyleLayer("overlay_water", "overlay", "water", White),
			]);

			var basemapMesh = new TileMeshBuilder(style, Basemap).Build(Tile, MvtTile.Parse(tile.Build()));
			var overlayMesh = new TileMeshBuilder(style, "overlay").Build(Tile, MvtTile.Parse(tile.Build()));

			Assert.Equal(0, Assert.Single(basemapMesh.Draws).StyleLayerIndex);
			Assert.Equal(1, Assert.Single(overlayMesh.Draws).StyleLayerIndex);
		}

		[Fact]
		public void DrawsFollowTheStyleOrder_AndSkipEmptyLayers()
		{
			var tile = new MvtTileBuilder();
			tile.Layer("roads")
				.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 0), (100, 0)), 1, ("kind", "highway"))
				.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 50), (100, 50)), 2, ("kind", "minor_road"));
			tile.Layer("water").Feature(MvtGeometryType.Polygon, GeometryCommands.Polygon(new[] { (0, 0), (10, 0), (10, 10), (0, 10) }));

			var mesh = Build(tile.Build());

			Assert.Equal(Tile, mesh.Tile);
			Assert.Equal(new[] { 1, 2, 3 }, mesh.Draws.Select(d => d.StyleLayerIndex));
			Assert.Equal(new[] { TileMeshDrawKind.Fill, TileMeshDrawKind.Line, TileMeshDrawKind.Line }, mesh.Draws.Select(d => d.Kind));

			// Water: a square, two triangles.
			Assert.Equal(new TileMeshDraw(1, TileMeshDrawKind.Fill, 0, 6), mesh.Draws[0]);
			// Highways: only the one road, one quad.
			Assert.Equal(new TileMeshDraw(2, TileMeshDrawKind.Line, 0, 6), mesh.Draws[1]);
			// The water outline is a closed ring of 4 sides, after the highway's indexes.
			Assert.Equal(new TileMeshDraw(3, TileMeshDrawKind.Line, 6, 24), mesh.Draws[2]);
			Assert.Equal(6, mesh.FillIndices.Length);
			Assert.Equal(30, mesh.LineIndices.Length);
		}

		[Fact]
		public void DotsGetOneSquareEach_OnlyForPointsInsideTheTile()
		{
			var tile = new MvtTileBuilder();
			tile.Layer("places")
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(100, 200), 1, ("kind", "town"))
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(-30, 200), 2, ("kind", "town"))  // in the margin
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(300, 300), 3, ("kind", "city"))  // filtered out
				.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 0), (100, 0)), 4, ("kind", "town"));
			var style = new MapStyle("dots",
			[
				new CircleStyleLayer("towns", Basemap, "places", Blue, 5) { Filter = Is("kind", "town") },
			]);

			var mesh = new TileMeshBuilder(style, Basemap).Build(Tile, MvtTile.Parse(tile.Build()));

			Assert.Equal(new TileMeshDraw(0, TileMeshDrawKind.Circle, 0, 6), Assert.Single(mesh.Draws));
			Assert.Equal(4, mesh.CircleVertices.Length);
			Assert.All(mesh.CircleVertices.ToArray(), v => Assert.Equal(new Vector2(100, 200), v.Position));
			Assert.Equal(new[] { new Vector2(-1, -1), new(1, -1), new(1, 1), new(-1, 1) }, mesh.CircleVertices.ToArray().Select(v => v.Corner));
		}

		[Fact]
		public void ADotsColourSizeAndRingKeepTheMeshes_ButItsFilterDoesNot()
		{
			var filter = Is("kind", "town");
			var built = new MapStyle("a", [new CircleStyleLayer("towns", Basemap, "places", Blue, 5) { Filter = filter }]);
			var repainted = new MapStyle("b", [new CircleStyleLayer("towns", Basemap, "places", White, 8) { Filter = filter, StrokeWidth = 2, Opacity = 0.5 }]);
			var refiltered = new MapStyle("c", [new CircleStyleLayer("towns", Basemap, "places", Blue, 5) { Filter = Is("kind", "city") }]);

			Assert.True(TileMeshBuilder.BuildsSameMeshes(built, repainted, Basemap));
			Assert.False(TileMeshBuilder.BuildsSameMeshes(built, refiltered, Basemap));
		}

		[Fact]
		public void PolygonsWithHolesAndSeveralOuterRingsAreGroupedCorrectly()
		{
			var tile = new MvtTileBuilder();
			tile.Layer("water").Feature(MvtGeometryType.Polygon, GeometryCommands.Polygon(
				new[] { (0, 0), (100, 0), (100, 100), (0, 100) },
				new[] { (20, 20), (20, 80), (80, 80), (80, 20) },
				new[] { (200, 0), (300, 0), (300, 100), (200, 100) }));

			var mesh = Build(tile.Build());

			// Square with a hole: 8 triangles. Second square: 2 triangles.
			Assert.Equal((8 + 2) * 3, mesh.FillIndices.Length);
			Assert.Equal(12, mesh.FillVertices.Length);
			var area = 0.0;
			var vertices = mesh.FillVertices.Span;
			var indices = mesh.FillIndices.Span;
			for (var i = 0; i < indices.Length; i += 3)
			{
				var (a, b, c) = (vertices[(int)indices[i]], vertices[(int)indices[i + 1]], vertices[(int)indices[i + 2]]);
				area += Math.Abs((double)(b.X - a.X) * (c.Y - a.Y) - (double)(c.X - a.X) * (b.Y - a.Y)) / 2;
			}
			Assert.Equal(100 * 100 - 60 * 60 + 100 * 100, area, 3);
		}

		[Fact]
		public void LayersWithAnotherExtentAreRescaledTo4096()
		{
			var tile = new MvtTileBuilder();
			var water = tile.Layer("water");
			water.Extent = 512;
			water.Feature(MvtGeometryType.Polygon, GeometryCommands.Polygon(new[] { (0, 0), (512, 0), (512, 512), (0, 512) }));

			var mesh = Build(tile.Build());

			Assert.Contains(new Vector2(4096, 4096), mesh.FillVertices.ToArray());
		}

		[Fact]
		public void FillLayersIgnoreLinesAndPoints()
		{
			var tile = new MvtTileBuilder();
			tile.Layer("water")
				.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 0), (10, 10)))
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(5, 5));

			var mesh = Build(tile.Build());

			Assert.Empty(mesh.FillIndices.ToArray());
			// The line still gets the water outline style.
			Assert.Single(mesh.Draws);
		}

		[Fact]
		public void ATileWithNothingStyledIsEmpty()
		{
			var tile = new MvtTileBuilder();
			tile.Layer("places").Feature(MvtGeometryType.Point, GeometryCommands.Point(1, 1));

			var mesh = Build(tile.Build());

			Assert.True(mesh.IsEmpty);
			Assert.Equal(0, mesh.ByteSize);
		}
	}

	public class TileMeshCacheTests
	{
		private const string Source = "basemap";

		private static readonly MapStyle Style = new("test",
		[
			new FillStyleLayer("water", Source, "water", ColorRgba.FromHex("#00f")),
		]);

		private static TileMeshCache Cache(ITileSource source, int capacity = 256) => new(source, Source, Style, capacity);

		private static byte[] WaterTile()
		{
			var tile = new MvtTileBuilder();
			tile.Layer("water").Feature(MvtGeometryType.Polygon, GeometryCommands.Polygon(new[] { (0, 0), (10, 0), (10, 10), (0, 10) }));
			return tile.Build();
		}

		private static async Task<PmtilesArchive> Archive(params TileCoord[] tiles)
		{
			var builder = new PmtilesArchiveBuilder();
			foreach (var tile in tiles)
				builder.AddTile(tile.Z, tile.X, tile.Y, WaterTile());
			return await PmtilesArchive.OpenAsync(new MemoryRangeSource(builder.Build()));
		}

		[Fact]
		public async Task AMissStartsALoad_AndTheMeshIsThereAfterwards()
		{
			var tile = new TileCoord(2, 1, 1);
			using var archive = await Archive(tile);
			var cache = Cache(archive);
			var loaded = new TaskCompletionSource<TileCoord>();
			cache.TileLoaded += (_, t) => loaded.TrySetResult(t);

			Assert.False(cache.TryGet(tile, out _));
			Assert.Equal(tile, await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10)));

			Assert.True(cache.TryGet(tile, out var mesh));
			Assert.Equal(6, mesh.FillIndices.Length);
		}

		[Fact]
		public async Task AnyTileSourceWorks_NotJustPmtiles()
		{
			var tile = new TileCoord(3, 2, 2);
			var source = new DictionaryTileSource(new Dictionary<TileCoord, byte[]> { [tile] = WaterTile() });
			var cache = Cache(source);

			var mesh = await cache.GetAsync(tile);

			Assert.Equal(6, mesh.FillIndices.Length);
			Assert.True((await cache.GetAsync(new TileCoord(3, 0, 0))).IsEmpty);
		}

		// Tiles an app makes itself, straight from memory: the smallest possible ITileSource.
		private sealed class DictionaryTileSource(Dictionary<TileCoord, byte[]> tiles) : ITileSource
		{
			public int MinZoom => 0;

			public int MaxZoom => 14;

			public ValueTask<byte[]?> GetTileAsync(TileCoord tile, CancellationToken cancellationToken = default) =>
				ValueTask.FromResult(tiles.TryGetValue(tile, out var bytes) ? bytes : null);
		}

		[Fact]
		public async Task PeekingNeverStartsALoad()
		{
			var tile = new TileCoord(2, 1, 1);
			using var archive = await Archive(tile);
			var cache = Cache(archive);
			var loads = 0;
			cache.TileLoaded += (_, _) => Interlocked.Increment(ref loads);

			Assert.False(cache.TryPeek(tile, out _));
			await Task.Delay(200);
			Assert.Equal(0, loads);
			Assert.Equal(0, cache.Count);

			await cache.GetAsync(tile);
			Assert.True(cache.TryPeek(tile, out var mesh));
			Assert.Equal(6, mesh.FillIndices.Length);
		}

		[Fact]
		public async Task ManyRequestsForOneTileLoadItOnce()
		{
			var tile = new TileCoord(2, 1, 1);
			using var archive = await Archive(tile);
			var cache = Cache(archive);
			var loads = 0;
			cache.TileLoaded += (_, _) => Interlocked.Increment(ref loads);

			var meshes = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => cache.GetAsync(tile)));

			Assert.Equal(1, loads);
			Assert.All(meshes, m => Assert.Same(meshes[0], m));
		}

		[Fact]
		public async Task AMissingTileIsAnEmptyMesh()
		{
			using var archive = await Archive(new TileCoord(2, 1, 1));
			var cache = Cache(archive);

			var mesh = await cache.GetAsync(new TileCoord(5, 0, 0));

			Assert.True(mesh.IsEmpty);
		}

		[Fact]
		public async Task ACorruptTileIsReportedAndCachedAsEmpty()
		{
			var builder = new PmtilesArchiveBuilder();
			builder.AddTile(1, 0, 0, [0xFF, 0xFF, 0xFF]);
			using var archive = await PmtilesArchive.OpenAsync(new MemoryRangeSource(builder.Build()));
			var cache = Cache(archive);
			TileLoadFailedEventArgs? failure = null;
			cache.TileFailed += (_, e) => failure = e;

			var mesh = await cache.GetAsync(new TileCoord(1, 0, 0));

			Assert.True(mesh.IsEmpty);
			Assert.NotNull(failure);
			Assert.IsType<InvalidDataException>(failure!.Exception);
			Assert.Null(failure.RetryAfter); // the same bytes would fail again, so it is not retried
			Assert.True(cache.TryPeek(new TileCoord(1, 0, 0), out _));
		}

		[Fact]
		public async Task AFailedFetchIsNotKept_AndIsTriedAgainOnceTheWaitIsOver()
		{
			var tile = new TileCoord(2, 1, 1);
			var source = new FlakySource(WaterTile(), failuresFirst: 1);
			var clock = new ManualClock();
			var cache = new TileMeshCache(source, Source, Style, timeProvider: clock);
			TileLoadFailedEventArgs? failure = null;
			cache.TileFailed += (_, e) => failure = e;
			var retryDue = new TaskCompletionSource<TileCoord>(TaskCreationOptions.RunContinuationsAsynchronously);
			cache.RetryDue += (_, t) => retryDue.TrySetResult(t);

			Assert.True((await cache.GetAsync(tile)).IsEmpty);
			Assert.IsType<HttpRequestException>(failure!.Exception);
			Assert.Equal(TimeSpan.FromSeconds(1), failure.RetryAfter);
			Assert.False(cache.TryPeek(tile, out _)); // nothing was stored

			// Still waiting: asking again does not fetch.
			Assert.False(cache.TryGet(tile, out _));
			Assert.True((await cache.GetAsync(tile)).IsEmpty);
			Assert.Equal(1, source.Calls);

			clock.Advance(TimeSpan.FromSeconds(1));
			Assert.Equal(tile, await retryDue.Task.WaitAsync(TimeSpan.FromSeconds(10)));

			var mesh = await cache.GetAsync(tile);
			Assert.Equal(6, mesh.FillIndices.Length);
			Assert.Equal(2, source.Calls);
		}

		[Fact]
		public async Task TheWaitDoublesWithEachFailureInARow_UpToAMinute()
		{
			var tile = new TileCoord(2, 1, 1);
			var source = new FlakySource(WaterTile(), failuresFirst: int.MaxValue);
			var clock = new ManualClock();
			var cache = new TileMeshCache(source, Source, Style, timeProvider: clock);
			var waits = new List<double>();
			cache.TileFailed += (_, e) => waits.Add(e.RetryAfter!.Value.TotalSeconds);

			for (var i = 0; i < 9; i++)
			{
				await cache.GetAsync(tile);
				clock.Advance(TimeSpan.FromSeconds(waits[^1]));
			}

			Assert.Equal([1, 2, 4, 8, 16, 32, 60, 60, 60], waits);
		}

		[Fact]
		public async Task ASuccessStartsTheWaitOverAfterTheNextFailure()
		{
			var tile = new TileCoord(2, 1, 1);
			var other = new TileCoord(2, 0, 0);
			var source = new FlakySource(WaterTile(), failuresFirst: 2);
			var clock = new ManualClock();
			var cache = new TileMeshCache(source, Source, Style, capacity: 1, timeProvider: clock);
			var waits = new List<double>();
			cache.TileFailed += (_, e) => waits.Add(e.RetryAfter!.Value.TotalSeconds);

			await cache.GetAsync(tile);                     // fails: 1 s
			clock.Advance(TimeSpan.FromSeconds(1));
			await cache.GetAsync(tile);                     // fails: 2 s
			clock.Advance(TimeSpan.FromSeconds(2));
			Assert.False((await cache.GetAsync(tile)).IsEmpty); // arrives
			await cache.GetAsync(other);                    // pushes it out of the 1-mesh cache
			source.FailNext(1);
			await cache.GetAsync(tile);                     // fails again: back to 1 s

			Assert.Equal([1, 2, 1], waits);
		}

		// Fails with a network error a set number of times, then serves the same tile bytes for every tile.
		private sealed class FlakySource(byte[] tile, int failuresFirst) : ITileSource
		{
			private int _failuresLeft = failuresFirst;
			private int _calls;

			public int Calls => _calls;

			public int MinZoom => 0;

			public int MaxZoom => 14;

			public void FailNext(int count) => _failuresLeft = count;

			public ValueTask<byte[]?> GetTileAsync(TileCoord coord, CancellationToken cancellationToken = default)
			{
				Interlocked.Increment(ref _calls);
				if (_failuresLeft > 0)
				{
					_failuresLeft--;
					throw new HttpRequestException("offline");
				}
				return ValueTask.FromResult<byte[]?>(tile);
			}
		}

		[Fact]
		public async Task TheLeastRecentlyUsedMeshIsDroppedWhenFull()
		{
			var a = new TileCoord(1, 0, 0);
			var b = new TileCoord(1, 1, 0);
			var c = new TileCoord(1, 0, 1);
			using var archive = await Archive(a, b, c);
			var cache = Cache(archive, capacity: 2);

			await cache.GetAsync(a);
			await cache.GetAsync(b);
			Assert.True(cache.TryGet(a, out _)); // a is now the most recently used
			await cache.GetAsync(c);              // so b goes

			Assert.Equal(2, cache.Count);
			Assert.True(cache.TryGet(a, out _));
			Assert.True(cache.TryGet(c, out _));
			Assert.False(cache.TryGet(b, out _));
		}
	}
}
