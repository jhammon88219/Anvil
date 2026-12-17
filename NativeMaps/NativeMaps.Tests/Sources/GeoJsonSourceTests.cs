using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Sources;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.Sources
{
	public class GeoJsonSourceTests
	{
		private static readonly TileCoord World = new(0, 0, 0);

		// A 20-degree square around 0,0 with one property of every kind.
		private const string Square = """
			{"type":"Feature",
			 "properties":{"kind":"warning","tier":2,"score":1.5,"active":true,"extra":{"a":1},"gone":null},
			 "geometry":{"type":"Polygon","coordinates":[[[-10,-10],[10,-10],[10,10],[-10,10],[-10,-10]]]}}
			""";

		private static GeoJsonSource Source(string geoJson)
		{
			var source = new GeoJsonSource();
			source.SetData(geoJson);
			return source;
		}

		private static async Task<MvtLayer?> LayerAsync(ITileSource source, TileCoord tile)
		{
			var bytes = await source.GetTileAsync(tile);
			return bytes is null ? null : MvtTile.Parse(bytes).GetLayer(GeoJsonSource.DefaultLayerName);
		}

		private static MvtPoint[][] Parts(MvtFeature feature)
		{
			var buffer = new MvtGeometryBuffer();
			feature.DecodeGeometry(buffer);
			return Enumerable.Range(0, buffer.PartCount).Select(i => buffer.GetPart(i).ToArray()).ToArray();
		}

		[Fact]
		public void GetOutlines_GivesTheMatchingPolygonsRings_AsPlaces()
		{
			var source = Source(Square);

			var ring = Assert.Single(source.GetOutlines(p => (string)p["kind"] == "warning" && (long)p["tier"] == 2));

			Assert.Equal(4, ring.Count); // the repeated closing point is dropped
			Assert.Equal(-10, ring[0].Longitude, 9);
			Assert.Equal(-10, ring[0].Latitude, 9);
			Assert.Equal(10, ring[2].Longitude, 9);
			Assert.Equal(10, ring[2].Latitude, 9);
			Assert.Empty(source.GetOutlines(p => (string)p["kind"] == "watch"));
		}

		[Fact]
		public async Task APolygonBecomesAnOuterRingInTileCoordinates()
		{
			var layer = await LayerAsync(Source(Square), World);

			var feature = Assert.Single(layer!.Features);
			Assert.Equal(MvtGeometryType.Polygon, feature.GeometryType);
			Assert.Equal(4096u, layer.Extent);
			var ring = Assert.Single(Parts(feature));
			Assert.Equal(4, ring.Length); // the repeated closing point is dropped
			Assert.True(MvtGeometryBuffer.TwiceSignedArea(ring) > 0);
			// -10 and 10 degrees of longitude, 4096 steps across the world.
			Assert.Equal(1934, ring.Min(p => p.X));
			Assert.Equal(2162, ring.Max(p => p.X));
			// Latitude is stretched (Web Mercator) but still symmetric about the equator.
			Assert.Equal(4096, ring.Min(p => p.Y) + ring.Max(p => p.Y));
		}

		[Fact]
		public async Task PropertiesKeepTheirKinds_AndNullsAreLeftOut()
		{
			var feature = Assert.Single((await LayerAsync(Source(Square), World))!.Features);

			Assert.True(feature.TryGetProperty("kind", out var kind) && kind.TryGetString(out var text) && text == "warning");
			Assert.True(feature.TryGetProperty("tier", out var tier) && tier.TryGetInt64(out var whole) && whole == 2);
			Assert.Equal("2", tier.ToString());
			Assert.True(feature.TryGetProperty("score", out var score) && score.TryGetDouble(out var number) && number == 1.5);
			Assert.True(feature.TryGetProperty("active", out var active) && active.TryGetBool(out var flag) && flag);
			Assert.True(feature.TryGetProperty("extra", out var extra) && extra.TryGetString(out var json) && json == """{"a":1}""");
			Assert.False(feature.TryGetProperty("gone", out _));
		}

		[Fact]
		public async Task StyleFiltersWorkOnTheProperties()
		{
			var feature = Assert.Single((await LayerAsync(Source(Square), World))!.Features);

			Assert.True(FeatureFilter.Is("kind", "warning").Matches(feature));
			Assert.True(FeatureFilter.Is("tier", 2).Matches(feature));
			Assert.False(FeatureFilter.Is("tier", 1).Matches(feature));
		}

		[Fact]
		public async Task RingsGetTheTileWindingWhicheverWayTheyWereGiven()
		{
			// Outer ring clockwise and hole counterclockwise: the opposite of what RFC 7946 asks, which real data often is.
			const string json = """
				{"type":"Polygon","coordinates":[
				  [[-20,-20],[-20,20],[20,20],[20,-20],[-20,-20]],
				  [[-5,-5],[5,-5],[5,5],[-5,5],[-5,-5]]]}
				""";

			var rings = Parts(Assert.Single((await LayerAsync(Source(json), World))!.Features));

			Assert.Equal(2, rings.Length);
			Assert.True(MvtGeometryBuffer.TwiceSignedArea(rings[0]) > 0);
			Assert.True(MvtGeometryBuffer.TwiceSignedArea(rings[1]) < 0);
		}

		[Fact]
		public async Task APolygonBiggerThanTheTileIsCutToTheTileAndItsMargin()
		{
			const string json = """{"type":"Polygon","coordinates":[[[-170,-80],[170,-80],[170,80],[-170,80],[-170,-80]]]}""";

			var ring = Assert.Single(Parts(Assert.Single((await LayerAsync(Source(json), new TileCoord(3, 4, 3)))!.Features)));

			Assert.All(ring, p => Assert.InRange(p.X, -GeoJsonTilerMargin, 4096 + GeoJsonTilerMargin));
			Assert.All(ring, p => Assert.InRange(p.Y, -GeoJsonTilerMargin, 4096 + GeoJsonTilerMargin));
			Assert.True(MvtGeometryBuffer.TwiceSignedArea(ring) > 0);
		}

		private const int GeoJsonTilerMargin = 64;

		[Fact]
		public async Task ALineThatLeavesTheTileAndComesBackBecomesTwoLines()
		{
			// Tile 1/0/0 is the north-west quarter: out east across longitude 0, then back.
			const string json = """{"type":"LineString","coordinates":[[-90,40],[90,40],[-90,30]]}""";

			var lines = Parts(Assert.Single((await LayerAsync(Source(json), new TileCoord(1, 0, 0)))!.Features));

			Assert.Equal(2, lines.Length);
			Assert.All(lines.SelectMany(l => l), p => Assert.InRange(p.X, -GeoJsonTilerMargin, 4096 + GeoJsonTilerMargin));
		}

		[Fact]
		public async Task PointsOutsideTheTileAreLeftOut()
		{
			const string json = """{"type":"MultiPoint","coordinates":[[-90,40],[90,40]]}""";

			var points = Assert.Single(Parts(Assert.Single((await LayerAsync(Source(json), new TileCoord(1, 0, 0)))!.Features)));

			Assert.Single(points);
		}

		[Fact]
		public async Task ATileNothingReachesIsNull()
		{
			Assert.Null(await new GeoJsonSource().GetTileAsync(World));
			Assert.Null(await Source(Square).GetTileAsync(new TileCoord(5, 0, 0)));
		}

		[Fact]
		public async Task AGeometryCollectionBecomesOneFeaturePerKind_SharingTheProperties()
		{
			const string json = """
				{"type":"Feature","properties":{"name":"route"},"geometry":{"type":"GeometryCollection","geometries":[
				  {"type":"Point","coordinates":[0,0]},
				  {"type":"LineString","coordinates":[[0,0],[10,10]]}]}}
				""";

			var features = (await LayerAsync(Source(json), World))!.Features;

			Assert.Equal([MvtGeometryType.Point, MvtGeometryType.LineString], features.Select(f => f.GeometryType));
			Assert.All(features, f => Assert.True(f.TryGetProperty("name", out _)));
		}

		[Fact]
		public void NewDataRaisesTilesChanged_AndBadDataKeepsTheOld()
		{
			var source = Source(Square);
			var changes = 0;
			source.TilesChanged += (_, _) => changes++;

			Assert.Throws<InvalidDataException>(() => source.SetData("not json"));
			Assert.Throws<InvalidDataException>(() => source.SetData("""{"type":"Banana","coordinates":[]}"""));
			Assert.Equal(1, source.ShapeCount);
			Assert.Equal(0, changes);

			source.SetData("""{"type":"FeatureCollection","features":[]}""");
			Assert.Equal(0, source.ShapeCount);
			Assert.Equal(1, changes);
		}

		// The whole way through: GeoJSON to a tile to a mesh, styled like any other source.
		[Fact]
		public async Task ItsTilesBuildFilledAndOutlinedMeshes()
		{
			var cache = Cache(Source(Square));

			var mesh = await cache.GetAsync(World);

			Assert.True(mesh.FillIndices.Length > 0);
			Assert.True(mesh.LineIndices.Length > 0);
		}

		[Fact]
		public async Task AfterNewDataTheOldMeshShowsUntilTheNewOneIsReady()
		{
			var source = Source(Square);
			var cache = Cache(source);
			var before = await cache.GetAsync(World);

			source.SetData("""{"type":"FeatureCollection","features":[]}""");
			cache.Reload();

			Assert.True(cache.TryGet(World, out var meanwhile));
			Assert.Same(before, meanwhile);
			Assert.True((await cache.GetAsync(World)).IsEmpty);
		}

		// A replay's time filter: as the shown moment moves, the cache is restyled in place and the old mesh shows until
		// the new one is built.
		[Fact]
		public async Task RestylingShowsTheOldMeshUntilTheNewFilterIsApplied()
		{
			const string json = """
				{"type":"FeatureCollection","features":[
				  {"type":"Feature","properties":{"t0":100,"t1":200},"geometry":{"type":"Polygon","coordinates":[[[-10,-10],[10,-10],[10,10],[-10,-10]]]}},
				  {"type":"Feature","properties":{"t0":200,"t1":300},"geometry":{"type":"Polygon","coordinates":[[[20,20],[30,20],[30,30],[20,20]]]}}]}
				""";
			static MapStyle At(double time) => new("replay",
			[
				new FillStyleLayer("fill", "overlay", GeoJsonSource.DefaultLayerName, ColorRgba.FromHex("#f00"))
				{
					Filter = FeatureFilter.All(
						FeatureFilter.Compare("t0", Comparison.LessOrEqual, time),
						FeatureFilter.Compare("t1", Comparison.Greater, time)),
				},
			]);
			var cache = new TileMeshCache(Source(json), "overlay", At(150));
			var first = await cache.GetAsync(World);
			Assert.Equal(3, first.FillIndices.Length); // one triangle: only the first feature

			cache.Restyle(At(250));
			Assert.True(cache.TryGet(World, out var meanwhile));
			Assert.Same(first, meanwhile);

			var second = await cache.GetAsync(World);
			Assert.Equal(3, second.FillIndices.Length);
			Assert.NotEqual(first.FillVertices.ToArray(), second.FillVertices.ToArray()); // the other triangle
		}

		// A mask: the whole world with a round hole (a region to show through). In every tile the triangles drawn must
		// cover exactly the clipped polygon (outer minus holes), including tiles where the hole is cut by the tile's edge
		// and meets the clipped outer ring along it.
		[Fact]
		public async Task AWorldMaskWithAHoleIsFilledExactly_InEveryTile()
		{
			var hole = Enumerable.Range(0, 64)
				.Select(i => i * Math.PI * 2 / 64)
				.Select(a => $"[{-98 + 20 * Math.Cos(a):R},{39 + 12 * Math.Sin(a):R}]")
				.ToList();
			hole.Add(hole[0]);
			var json = $$"""
				{"type":"Polygon","coordinates":[
				  [[-180,-85.05],[180,-85.05],[180,85.05],[-180,85.05],[-180,-85.05]],
				  [{{string.Join(",", hole)}}]]}
				""";
			var source = Source(json);
			var builder = new TileMeshBuilder(new MapStyle("mask",
				[new FillStyleLayer("mask", "overlay", GeoJsonSource.DefaultLayerName, ColorRgba.FromHex("#000"))]), "overlay");
			var geometry = new MvtGeometryBuffer();

			for (var x = 0; x < 8; x++)
			{
				for (var y = 0; y < 8; y++)
				{
					var tile = new TileCoord(3, x, y);
					var bytes = (await source.GetTileAsync(tile))!;
					var feature = Assert.Single(MvtTile.Parse(bytes).GetLayer(GeoJsonSource.DefaultLayerName)!.Features);
					feature.DecodeGeometry(geometry);
					double polygonArea = 0;
					for (var part = 0; part < geometry.PartCount; part++)
						polygonArea += MvtGeometryBuffer.TwiceSignedArea(geometry.GetPart(part)) / 2.0;

					var mesh = builder.Build(tile, MvtTile.Parse(bytes));
					var vertices = mesh.FillVertices.Span;
					var indices = mesh.FillIndices.Span;
					double trianglesArea = 0;
					for (var i = 0; i < indices.Length; i += 3)
					{
						var (a, b, c) = (vertices[(int)indices[i]], vertices[(int)indices[i + 1]], vertices[(int)indices[i + 2]]);
						trianglesArea += Math.Abs((b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y)) / 2;
					}

					Assert.True(Math.Abs(trianglesArea - polygonArea) <= polygonArea * 1e-6 + 1,
						$"{tile}: triangles cover {trianglesArea}, the polygon is {polygonArea}.");
				}
			}
		}

		private static TileMeshCache Cache(GeoJsonSource source) => new(source, "overlay", new MapStyle("test",
		[
			new FillStyleLayer("fill", "overlay", GeoJsonSource.DefaultLayerName, ColorRgba.FromHex("#f00")),
			new LineStyleLayer("line", "overlay", GeoJsonSource.DefaultLayerName, ColorRgba.FromHex("#f00"), 2),
		]));
	}
}
