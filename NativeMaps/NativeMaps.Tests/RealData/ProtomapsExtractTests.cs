using System.Numerics;
using System.Text.Json;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Pmtiles;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Tessellation;
using NativeMaps.Core.Themes.Protomaps;
using NativeMaps.Core.Tiles;

namespace NativeMaps.Tests.RealData
{
	/// <summary>
	/// A test that runs only when the environment variable <see cref="Variable"/> names a real Protomaps basemap
	/// .pmtiles file, and is reported as skipped otherwise. Real files catch spec misreadings that the synthetic
	/// fixtures cannot, because the fixtures and the reader were written by the same hand.
	/// </summary>
	public sealed class RealDataFactAttribute : FactAttribute
	{
		public const string Variable = "NATIVEMAPS_TEST_PMTILES";

		public RealDataFactAttribute()
		{
			if (ArchivePath is null)
				Skip = $"Set {Variable} to a Protomaps basemap .pmtiles file to run the real-data tests.";
		}

		public static string? ArchivePath
		{
			get
			{
				var path = Environment.GetEnvironmentVariable(Variable);
				return !string.IsNullOrWhiteSpace(path) && File.Exists(path) ? path : null;
			}
		}
	}

	public class ProtomapsExtractTests
	{
		// Layer names of the Protomaps basemap schema; low-zoom tiles always have at least the first two.
		private static readonly string[] ProtomapsLayers = ["earth", "water", "landcover", "landuse", "roads", "boundaries", "places", "pois", "buildings", "transit"];

		[RealDataFact]
		public async Task HeaderAndMetadataDescribeAProtomapsVectorBasemap()
		{
			using var archive = await PmtilesArchive.OpenFileAsync(RealDataFactAttribute.ArchivePath!);

			Assert.Equal(PmtilesTileType.Mvt, archive.Header.TileType);
			Assert.True(archive.Header.MinZoom <= archive.Header.MaxZoom);
			Assert.True(archive.Header.MinLongitude < archive.Header.MaxLongitude);
			Assert.True(archive.Header.MinLatitude < archive.Header.MaxLatitude);

			using var metadata = JsonDocument.Parse(await archive.ReadMetadataAsync());
			Assert.True(metadata.RootElement.TryGetProperty("vector_layers", out var layers));
			var names = layers.EnumerateArray().Select(l => l.GetProperty("id").GetString()).ToArray();
			Assert.Contains("earth", names);
			Assert.Contains("water", names);
		}

		[RealDataFact]
		public async Task CityTilesDecodeCompletely()
		{
			using var archive = await PmtilesArchive.OpenFileAsync(RealDataFactAttribute.ArchivePath!);
			var buffer = new MvtGeometryBuffer();
			var decodedTiles = 0;

			foreach (var (tile, bytes) in await CityPath(archive))
			{
				var mvt = MvtTile.Parse(bytes);
				Assert.All(mvt.Layers, layer => Assert.Contains(layer.Name, ProtomapsLayers));
				foreach (var layer in mvt.Layers)
				{
					var extent = (int)layer.Extent;
					foreach (var feature in layer.Features)
					{
						foreach (var _ in feature.Properties)
						{
						}
						feature.DecodeGeometry(buffer);
						foreach (var point in buffer.Points)
						{
							// Shapes may spill a buffer past the tile edge, but never far.
							Assert.InRange(point.X, -extent, extent * 2);
							Assert.InRange(point.Y, -extent, extent * 2);
						}
						if (feature.GeometryType == MvtGeometryType.Polygon && buffer.PartCount > 0)
							Assert.True(MvtGeometryBuffer.TwiceSignedArea(buffer.GetPart(0)) > 0, $"{tile} {layer.Name}: a polygon's first ring must be an outer ring.");
					}
				}
				decodedTiles++;
			}

			Assert.True(decodedTiles > 0, "The archive had no tiles to follow down.");
		}

		[RealDataFact]
		public async Task CityTilesBuildMeshesWhosePolygonsAreFullyCovered()
		{
			using var archive = await PmtilesArchive.OpenFileAsync(RealDataFactAttribute.ArchivePath!);
			var builder = new TileMeshBuilder(ProtomapsTheme.Light, ProtomapsTheme.SourceName);
			var geometry = new MvtGeometryBuffer();
			int polygons = 0, mismatches = 0, meshesWithDraws = 0;

			foreach (var (tile, bytes) in await CityPath(archive))
			{
				var mvt = MvtTile.Parse(bytes);

				var mesh = builder.Build(tile, mvt);
				if (!mesh.IsEmpty)
					meshesWithDraws++;
				Assert.All(mesh.FillIndices.ToArray(), i => Assert.True(i < mesh.FillVertices.Length));
				Assert.All(mesh.LineIndices.ToArray(), i => Assert.True(i < mesh.LineVertices.Length));

				// For every water and earth polygon: the triangles' area must equal outer ring minus holes.
				foreach (var layerName in new[] { "earth", "water" })
				{
					var layer = mvt.GetLayer(layerName);
					if (layer == null)
						continue;
					foreach (var feature in layer.Features)
					{
						if (feature.GeometryType != MvtGeometryType.Polygon)
							continue;
						feature.DecodeGeometry(geometry);
						foreach (var (points, holes) in GroupPolygons(geometry))
						{
							polygons++;
							var indices = new List<uint>();
							PolygonTriangulator.Triangulate(points, holes, indices);
							var expected = Math.Abs(TwiceArea(points, 0, holes.Length > 0 ? holes[0] : points.Length));
							for (var h = 0; h < holes.Length; h++)
								expected -= Math.Abs(TwiceArea(points, holes[h], h + 1 < holes.Length ? holes[h + 1] : points.Length));
							double actual = 0;
							for (var i = 0; i < indices.Count; i += 3)
								actual += Math.Abs(TwiceArea([points[(int)indices[i]], points[(int)indices[i + 1]], points[(int)indices[i + 2]]], 0, 3));
							if (Math.Abs(actual - expected) > Math.Max(2, expected * 1e-6))
								mismatches++;
						}
					}
				}
			}

			Assert.True(meshesWithDraws > 0, "No tile produced anything to draw.");
			Assert.True(polygons > 0);
			// Real map data has the odd self-touching polygon that no triangulation covers exactly; allow very few.
			Assert.True(mismatches <= polygons / 200, $"{mismatches} of {polygons} polygons were not covered exactly.");
		}

		[RealDataFact]
		public async Task CityTilesCarryPlaceLabels()
		{
			using var archive = await PmtilesArchive.OpenFileAsync(RealDataFactAttribute.ArchivePath!);
			var builder = new TileMeshBuilder(ProtomapsTheme.Light, ProtomapsTheme.SourceName);
			var labels = new List<string>();

			foreach (var (tile, bytes) in await CityPath(archive))
			{
				if (tile.Z < 4 || tile.Z > 10)
					continue;
				var mesh = builder.Build(tile, MvtTile.Parse(bytes));
				foreach (var label in mesh.Labels)
				{
					Assert.False(string.IsNullOrWhiteSpace(label.Text));
					var layer = ProtomapsTheme.Light.Layers[label.StyleLayerIndex];
					Assert.IsType<NativeMaps.Core.Styles.StyleLayers.SymbolStyleLayer>(layer);
					labels.Add(label.Text);
				}
			}

			Assert.NotEmpty(labels);
		}

		[RealDataFact]
		public async Task CityTilesCarryRoadNames()
		{
			using var archive = await PmtilesArchive.OpenFileAsync(RealDataFactAttribute.ArchivePath!);
			var builder = new TileMeshBuilder(ProtomapsTheme.Light, ProtomapsTheme.SourceName);
			var names = new List<string>();

			foreach (var (tile, bytes) in await CityPath(archive))
			{
				if (tile.Z < 11)
					continue;
				foreach (var label in builder.Build(tile, MvtTile.Parse(bytes)).LineLabels)
				{
					Assert.True(label.Path.Count >= 2);
					names.Add(label.Text);
				}
			}

			Assert.NotEmpty(names);
		}

		private static IEnumerable<(Vector2[] Points, int[] Holes)> GroupPolygons(MvtGeometryBuffer geometry)
		{
			var points = new List<Vector2>();
			var holes = new List<int>();
			for (var part = 0; part < geometry.PartCount; part++)
			{
				var ring = geometry.GetPart(part);
				var area = MvtGeometryBuffer.TwiceSignedArea(ring);
				if (area == 0 || ring.Length < 3)
					continue;
				if (area > 0 && points.Count > 0)
				{
					yield return (points.ToArray(), holes.ToArray());
					points.Clear();
					holes.Clear();
				}
				else if (area < 0)
				{
					if (points.Count == 0)
						continue;
					holes.Add(points.Count);
				}
				foreach (var p in geometry.GetPart(part))
					points.Add(new Vector2(p.X, p.Y));
			}
			if (points.Count > 0)
				yield return (points.ToArray(), holes.ToArray());
		}

		private static double TwiceArea(ReadOnlySpan<Vector2> points, int start, int end)
		{
			double sum = 0;
			for (int i = start, j = end - 1; i < end; j = i++)
				sum += (double)points[j].X * points[i].Y - (double)points[i].X * points[j].Y;
			return sum;
		}

		[RealDataFact]
		public async Task RoadNamesArePlacedInACityView()
		{
			using var archive = await PmtilesArchive.OpenFileAsync(RealDataFactAttribute.ArchivePath!);
			var (cityTile, _) = (await CityPath(archive)).Last(t => t.Tile.Z <= 14);
			var camera = new MapCamera { Zoom = cityTile.Z + 0.5 };
			camera.SetViewport(1600, 1000);
			var tilesPerSide = (double)(1L << cityTile.Z);
			camera.CenterWorld = new WorldPoint((cityTile.X + 0.5) / tilesPerSide, (cityTile.Y + 0.5) / tilesPerSide);

			var tiles = new List<(VisibleTile, TileMesh)>();
			foreach (var visible in camera.GetVisibleTiles(archive.MinZoom, archive.MaxZoom))
			{
				var bytes = await archive.GetTileAsync(visible.Tile);
				if (bytes != null)
					tiles.Add((visible, new TileMeshBuilder(ProtomapsTheme.Light, ProtomapsTheme.SourceName).Build(visible.Tile, MvtTile.Parse(bytes))));
			}
			var placed = new NativeMaps.Core.Labels.LabelPlacer(new NativeMaps.Tests.Fixtures.FakeTextEngine()).Place(camera, ProtomapsTheme.Light, tiles);

			var roadNames = placed.Where(l => l.LineGlyphs != null).ToList();
			Assert.NotEmpty(roadNames);
			// Every letter of every placed road name lies on or near the screen, and none reads upside down.
			Assert.All(roadNames.SelectMany(l => l.LineGlyphs!), g =>
			{
				Assert.InRange(g.Pen.X, -100, 1700);
				Assert.InRange(g.Pen.Y, -100, 1100);
				Assert.True(MathF.Cos(g.Angle) >= -0.1f, "A letter reads upside down.");
			});
		}

		// Big cities on every inhabited continent, so any populated extract contains at least one.
		private static readonly (string Name, double Longitude, double Latitude)[] Cities =
		[
			("New York", -73.985, 40.758), ("Los Angeles", -118.244, 34.052), ("Oklahoma City", -97.516, 35.468),
			("Toronto", -79.383, 43.653), ("Mexico City", -99.133, 19.433), ("Sao Paulo", -46.633, -23.550),
			("London", -0.128, 51.507), ("Paris", 2.352, 48.857), ("Berlin", 13.405, 52.520), ("Cairo", 31.236, 30.044),
			("Lagos", 3.379, 6.524), ("Delhi", 77.209, 28.614), ("Tokyo", 139.767, 35.681), ("Shanghai", 121.474, 31.230),
			("Sydney", 151.209, -33.868),
		];

		// The tiles over the first big city the archive covers at its deepest zoom, one per zoom from shallowest to
		// deepest. The header's center and bounds cannot be relied on to point at data (an extract may keep world-wide
		// low zooms and record a center of 0, 0), but a big city inside the extract always has dense, named data.
		private static async Task<List<(TileCoord Tile, byte[] Bytes)>> CityPath(PmtilesArchive archive)
		{
			var header = archive.Header;
			foreach (var (_, longitude, latitude) in Cities)
			{
				if (await archive.GetTileAsync(TileAt(longitude, latitude, header.MaxZoom)) == null)
					continue;
				var path = new List<(TileCoord, byte[])>();
				for (int z = header.MinZoom; z <= header.MaxZoom; z++)
				{
					var tile = TileAt(longitude, latitude, z);
					if (await archive.GetTileAsync(tile) is { } bytes)
						path.Add((tile, bytes));
				}
				return path;
			}
			Assert.Fail("The archive covers none of the test cities at its deepest zoom.");
			return [];
		}

		// Web Mercator: longitude maps linearly to x; latitude goes through the Mercator projection to y.
		private static TileCoord TileAt(double longitude, double latitude, int z)
		{
			var world = WebMercator.ToWorld(new GeoPoint(longitude, latitude));
			var n = 1 << z;
			return new TileCoord(z, Math.Clamp((int)(world.X * n), 0, n - 1), Math.Clamp((int)(world.Y * n), 0, n - 1));
		}
	}
}
