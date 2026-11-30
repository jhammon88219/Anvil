using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Sources.GeoJson;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.RealData
{
	/// <summary>Runs only when <see cref="Variable"/> names a real GeoJSON file (such as a day of warning polygons).</summary>
	public sealed class RealGeoJsonFactAttribute : FactAttribute
	{
		public const string Variable = "NATIVEMAPS_TEST_GEOJSON";

		public RealGeoJsonFactAttribute()
		{
			if (FilePath is null)
				Skip = $"Set {Variable} to a GeoJSON file to run the real GeoJSON test.";
		}

		public static string? FilePath
		{
			get
			{
				var path = Environment.GetEnvironmentVariable(Variable);
				return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;
			}
		}
	}

	public class GeoJsonFileTests
	{
		// Every zoom-5 tile: each one cut from the file decodes, keeps its shapes inside the tile plus margin, gives
		// polygons the tile winding, and builds filled and outlined meshes.
		[RealGeoJsonFact]
		public async Task EveryTileOfARealFileCutsDecodesAndBuilds()
		{
			var source = new GeoJsonSource();
			source.SetData(await File.ReadAllBytesAsync(RealGeoJsonFactAttribute.FilePath!));
			Assert.True(source.ShapeCount > 0);
			var builder = new TileMeshBuilder(new MapStyle("test",
			[
				new FillStyleLayer("fill", "overlay", GeoJsonSource.DefaultLayerName, ColorRgba.FromHex("#f00")),
				new LineStyleLayer("line", "overlay", GeoJsonSource.DefaultLayerName, ColorRgba.FromHex("#f00"), 2),
			]), "overlay");
			var geometry = new MvtGeometryBuffer();
			int tiles = 0, features = 0;

			for (var x = 0; x < 32; x++)
			{
				for (var y = 0; y < 32; y++)
				{
					var tile = new TileCoord(5, x, y);
					if (await source.GetTileAsync(tile) is not { } bytes)
						continue;
					tiles++;
					var layer = MvtTile.Parse(bytes).GetLayer(GeoJsonSource.DefaultLayerName)!;
					foreach (var feature in layer.Features)
					{
						features++;
						feature.DecodeGeometry(geometry);
						Assert.All(geometry.Points.ToArray(), p =>
						{
							Assert.InRange(p.X, -GeoJsonTiler.Buffer, GeoJsonTiler.Extent + GeoJsonTiler.Buffer);
							Assert.InRange(p.Y, -GeoJsonTiler.Buffer, GeoJsonTiler.Extent + GeoJsonTiler.Buffer);
						});
						if (feature.GeometryType == MvtGeometryType.Polygon)
							Assert.True(MvtGeometryBuffer.TwiceSignedArea(geometry.GetPart(0)) > 0, $"{tile}: a polygon must start with an outer ring.");
					}
					var mesh = builder.Build(tile, MvtTile.Parse(bytes));
					Assert.False(mesh.IsEmpty, $"{tile} has features but built nothing.");
				}
			}

			Assert.True(tiles > 0 && features > 0);
		}
	}
}
