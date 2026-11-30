using NativeMaps.Core.Features;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.Features
{
	// What a click lands on. All on the world tile 0/0/0, where longitude -180..180 runs 0..1 across.
	public class FeatureQueryTests
	{
		private const string Source = "overlay";
		private const string Layer = GeoJsonSource.DefaultLayerName;

		// A square from -90 to 90 longitude with a hole from -30 to 30, and a north-south line at longitude 135.
		private const string Shapes = """
			{"type":"FeatureCollection","features":[
			  {"type":"Feature","properties":{"key":"square","rank":2},"geometry":{"type":"Polygon","coordinates":[
			    [[-90,-60],[90,-60],[90,60],[-90,60],[-90,-60]],
			    [[-30,-20],[30,-20],[30,20],[-30,20],[-30,-20]]]}},
			  {"type":"Feature","properties":{"key":"line"},"geometry":{"type":"LineString","coordinates":[[135,-60],[135,60]]}},
			  {"type":"Feature","properties":{"key":"dot"},"geometry":{"type":"Point","coordinates":[-135,0]}}]}
			""";

		// Radius 6 and a 2 px ring: the dot reaches 8 px from its point.
		private static readonly CircleStyleLayer Dot = new("dot", Source, Layer, ColorRgba.FromHex("#0f0"), 6) { StrokeWidth = 2 };

		private static readonly FillStyleLayer Fill = new("fill", Source, Layer, ColorRgba.FromHex("#f00"));
		private static readonly LineStyleLayer Line = new("line", Source, Layer, ColorRgba.FromHex("#00f"), 4);

		// A tile 512 pixels across: one pixel is 1/512 of it.
		private const double TilePerPixel = 1.0 / 512;

		private static async Task<MvtTile> TileAsync()
		{
			var source = new GeoJsonSource();
			source.SetData(Shapes);
			return MvtTile.Parse((await source.GetTileAsync(new TileCoord(0, 0, 0)))!);
		}

		private static async Task<List<FeatureHit>> FindAsync(double x, double y, params StyleLayer[] layers) =>
			FeatureQuery.Find(await TileAsync(), new MapStyle("test", layers), Source, zoom: 2, x, y, TilePerPixel);

		[Fact]
		public async Task APointInsideAFillHitsIt_WithItsProperties()
		{
			var hit = Assert.Single(await FindAsync(0.3, 0.5, Fill));

			Assert.Same(Fill, hit.Layer);
			Assert.Equal(MvtGeometryType.Polygon, hit.GeometryType);
			Assert.Equal("square", hit.Properties["key"]);
			Assert.Equal(2L, hit.Properties["rank"]);
		}

		[Fact]
		public async Task APointInAHoleOrOutsideMisses()
		{
			Assert.Empty(await FindAsync(0.5, 0.5, Fill));  // the hole
			Assert.Empty(await FindAsync(0.05, 0.5, Fill)); // west of the square
		}

		[Fact]
		public async Task ALineIsHitWithinHalfItsWidthPlusTheTolerance()
		{
			// Longitude 135 is 0.875 across. Half the 4 px width plus 3 px tolerance = 5 px = 5/512 of the tile.
			Assert.Single(await FindAsync(0.875 + 4.0 / 512, 0.5, Line));
			Assert.Empty(await FindAsync(0.875 + 7.0 / 512, 0.5, Line));
		}

		[Fact]
		public async Task ADotIsHitWithinItsRadiusAndRingPlusTheTolerance()
		{
			// Longitude -135 is 0.125 across. 8 px reach plus 3 px tolerance = 11 px.
			Assert.Equal("dot", Assert.Single(await FindAsync(0.125 + 10.0 / 512, 0.5, Dot)).Properties["key"]);
			Assert.Empty(await FindAsync(0.125 + 12.0 / 512, 0.5, Dot));
			// A dot layer ignores lines and polygons, and fills and lines ignore points.
			Assert.Empty(await FindAsync(0.3, 0.5, Dot));
			Assert.Empty(await FindAsync(0.125, 0.5, Fill, Line));
		}

		[Fact]
		public async Task APolygonsOutlineCountsForALineLayer_ButItsInsideDoesNot()
		{
			// The square's east edge (longitude 90) is 0.75 across.
			Assert.Equal("square", Assert.Single(await FindAsync(0.75, 0.5, Line)).Properties["key"]);
			Assert.Empty(await FindAsync(0.3, 0.5, Line));
		}

		[Fact]
		public async Task OnlyWhatIsDrawnCounts_ByFilterZoomAndSource()
		{
			Assert.Empty(await FindAsync(0.3, 0.5, Fill with { Filter = FeatureFilter.Is("key", "other") }));
			Assert.Empty(await FindAsync(0.3, 0.5, Fill with { MinZoom = 5 }));
			Assert.Empty(await FindAsync(0.3, 0.5, Fill with { Source = "basemap" }));
		}

		[Fact]
		public async Task HitsComeTopmostFirst()
		{
			// On the square's edge: both its outline (drawn on top) and its fill.
			var hits = await FindAsync(0.749, 0.5, Fill, Line);

			Assert.Equal([Line, Fill], hits.Select(h => (StyleLayer)h.Layer));
			Assert.Equal([1, 0], hits.Select(h => h.LayerIndex));
		}
	}
}
