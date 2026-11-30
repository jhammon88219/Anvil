using System.Numerics;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Labels;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Text;
using NativeMaps.Core.Tiles;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Labels
{
	public class CollisionGridTests
	{
		[Fact]
		public void OverlappingBoxesAreRefused_TouchingOnesAreFine()
		{
			var grid = new CollisionGrid();
			grid.Reset(800, 600);

			Assert.True(grid.TryInsert(new ScreenBox(100, 100, 200, 130)));
			Assert.False(grid.TryInsert(new ScreenBox(190, 120, 260, 150)));
			Assert.True(grid.TryInsert(new ScreenBox(200, 100, 300, 130)));
			Assert.True(grid.TryInsert(new ScreenBox(100, 130, 200, 160)));
			Assert.Equal(3, grid.Count);
		}

		[Fact]
		public void FindsOverlapsAcrossCells()
		{
			var grid = new CollisionGrid();
			grid.Reset(800, 600);

			Assert.True(grid.TryInsert(new ScreenBox(10, 10, 500, 20)));
			Assert.False(grid.TryInsert(new ScreenBox(400, 15, 410, 25)));
		}

		[Fact]
		public void BoxesPartlyOffScreenStillCollide()
		{
			var grid = new CollisionGrid();
			grid.Reset(800, 600);

			Assert.True(grid.TryInsert(new ScreenBox(-50, 580, 30, 620)));
			Assert.False(grid.TryInsert(new ScreenBox(0, 590, 10, 640)));
		}

		[Fact]
		public void ResetForgetsEverything()
		{
			var grid = new CollisionGrid();
			grid.Reset(800, 600);
			grid.TryInsert(new ScreenBox(0, 0, 100, 100));

			grid.Reset(800, 600);

			Assert.Equal(0, grid.Count);
			Assert.True(grid.TryInsert(new ScreenBox(0, 0, 100, 100)));
		}
	}

	public class LabelPlacerTests
	{
		private static readonly ColorRgba Grey = ColorRgba.FromHex("#555");

		// Towns at 10 px, countries at 20 px; countries are listed last, so they win.
		private static readonly MapStyle Style = new("labels",
		[
			new SymbolStyleLayer("towns", "basemap", "places", "name", 10, Grey) { SortKey = "min_zoom", Padding = 0 },
			new SymbolStyleLayer("countries", "basemap", "places", "name", 20, Grey) { Padding = 0, MaxZoom = 9 },
		]);

		// A camera at zoom 3 looking at the middle of tile 3/4/4, whose 4096 units span exactly 512 pixels: 8 units a pixel.
		private static MapCamera Camera()
		{
			var camera = new MapCamera { Zoom = 3 };
			camera.SetViewport(1024, 1024);
			camera.CenterWorld = new WorldPoint(4.5 / 8, 4.5 / 8);
			return camera;
		}

		private static readonly VisibleTile Tile = new(new TileCoord(3, 4, 4), 0);

		// Tile units for a screen point, given the camera above: the tile's top-left is at screen (256, 256).
		private static Vector2 At(double screenX, double screenY) => new((float)((screenX - 256) * 8), (float)((screenY - 256) * 8));

		private static TileMesh Mesh(params TileLabel[] labels)
		{
			// Built through the real builder so the mesh is a genuine one; labels are then swapped in via a tile.
			var builder = new MvtTileBuilder();
			var places = builder.Layer("places");
			foreach (var label in labels)
			{
				var styleKind = label.StyleLayerIndex == 0 ? "town" : "country";
				places.Feature(MvtGeometryType.Point, GeometryCommands.Point((int)(label.Position.X / 8), (int)(label.Position.Y / 8)), null,
					("name", label.Text), ("kind", styleKind), ("min_zoom", label.SortKey));
			}
			places.Extent = 512;
			var style = new MapStyle("split",
			[
				new SymbolStyleLayer("towns", "basemap", "places", "name", 10, Grey) { Filter = FeatureFilter.Is("kind", "town"), SortKey = "min_zoom" },
				new SymbolStyleLayer("countries", "basemap", "places", "name", 20, Grey) { Filter = FeatureFilter.Is("kind", "country") },
			]);
			return new TileMeshBuilder(style, "basemap").Build(Tile.Tile, MvtTile.Parse(builder.Build()));
		}

		private static IReadOnlyList<PlacedLabel> Place(MapCamera camera, params (VisibleTile, TileMesh)[] tiles) =>
			new LabelPlacer(new FakeTextEngine()).Place(camera, Style, tiles);

		[Fact]
		public void CentresTheTextOnItsPoint()
		{
			var mesh = Mesh(new TileLabel(0, "Tulsa", At(500, 400), 5));

			var placed = Assert.Single(Place(Camera(), (Tile, mesh)));

			// "Tulsa" is 5 x 0.5 em = 25 px wide at 10 px; the line is 10 px tall with the baseline 8 px down.
			Assert.Equal("Tulsa", string.Concat(placed.Text.Glyphs.Select(g => (char)g.Glyph.GlyphIndex)));
			Assert.Equal(500 - 12.5, placed.OriginX, 3);
			Assert.Equal(400 - 5 + 8, placed.BaselineY, 3);
			Assert.Equal(10, placed.Size);
		}

		private static IReadOnlyList<PlacedLabel> PlaceTowns(SymbolStyleLayer towns, TileMesh mesh) =>
			new LabelPlacer(new FakeTextEngine()).Place(Camera(), new MapStyle("towns", [towns, Style.Layers[1]]), [(Tile, mesh)]);

		[Fact]
		public void AnAnchoredLabelSitsBesideItsPoint_ShiftedByItsOffset()
		{
			var mesh = Mesh(new TileLabel(0, "Tulsa", At(500, 400), 5));
			var towns = (SymbolStyleLayer)Style.Layers[0];

			// Left: the text starts at the point (plus the shift), centred down.
			var left = Assert.Single(PlaceTowns(towns with { Anchor = LabelAnchor.Left, Offset = new Vector2(23, 0) }, mesh));
			Assert.Equal(523, left.OriginX, 3);
			Assert.Equal(400 - 5 + 8, left.BaselineY, 3);

			// Top: the text hangs below the point, centred across.
			var top = Assert.Single(PlaceTowns(towns with { Anchor = LabelAnchor.Top, Offset = new Vector2(0, 9) }, mesh));
			Assert.Equal(500 - 12.5, top.OriginX, 3);
			Assert.Equal(400 + 9 + 8, top.BaselineY, 3);

			// Right and bottom: the text ends at the point, or stands on it.
			Assert.Equal(500 - 25, Assert.Single(PlaceTowns(towns with { Anchor = LabelAnchor.Right }, mesh)).OriginX, 3);
			Assert.Equal(400 - 10 + 8, Assert.Single(PlaceTowns(towns with { Anchor = LabelAnchor.Bottom }, mesh)).BaselineY, 3);
		}

		[Fact]
		public void OverlappingLabelsThatAllowItAreAllPlaced()
		{
			var mesh = Mesh(new TileLabel(0, "Norman", At(500, 500), 7), new TileLabel(0, "Moore", At(505, 503), 4));
			var towns = (SymbolStyleLayer)Style.Layers[0];

			Assert.Equal(2, PlaceTowns(towns with { AllowOverlap = true }, mesh).Count);
		}

		[Fact]
		public void LabelsFarApartAreAllPlaced()
		{
			var mesh = Mesh(new TileLabel(0, "Tulsa", At(300, 300), 5), new TileLabel(0, "Lawton", At(600, 600), 6));

			Assert.Equal(2, Place(Camera(), (Tile, mesh)).Count);
		}

		[Fact]
		public void OfTwoCollidingLabelsTheLowerSortKeyWins()
		{
			var mesh = Mesh(new TileLabel(0, "Norman", At(500, 500), 7), new TileLabel(0, "Moore", At(505, 503), 4));

			var placed = Assert.Single(Place(Camera(), (Tile, mesh)));

			Assert.Equal(5, placed.Text.Glyphs.Count); // Moore
		}

		[Fact]
		public void LaterStyleLayersWinOverEarlierOnes()
		{
			var mesh = Mesh(new TileLabel(0, "Town", At(500, 500), 0), new TileLabel(1, "USA", At(505, 500), 0));

			var placed = Assert.Single(Place(Camera(), (Tile, mesh)));

			Assert.Equal("countries", placed.Layer.Id);
		}

		[Fact]
		public void LayersOutsideTheirZoomRangeAreSkipped()
		{
			var mesh = Mesh(new TileLabel(1, "USA", At(500, 500), 0));
			var camera = Camera();
			camera.Zoom = 9.5;

			Assert.Empty(Place(camera, (Tile, mesh)));
		}

		[Fact]
		public void ALabelOutsideItsTilesSquareIsLeftToTheNeighbour()
		{
			// Point 10 pixels left of the tile's left edge: in the tile's margin, owned by the tile to the west.
			var mesh = Mesh(new TileLabel(0, "Edge", At(246, 400), 0));

			Assert.Empty(Place(Camera(), (Tile, mesh)));
		}

		[Fact]
		public void TheSameTileTwiceGivesOneLabel()
		{
			var mesh = Mesh(new TileLabel(0, "Tulsa", At(500, 400), 5));

			Assert.Single(Place(Camera(), (Tile, mesh), (Tile, mesh)));
		}

		[Fact]
		public void LabelsOffScreenAreSkipped()
		{
			var mesh = Mesh(new TileLabel(0, "Tulsa", At(700, 700), 5));
			var camera = Camera();
			camera.Pan(512, 512, 0, 0); // moves the tile 512 px up and left: the label lands at (188, 188)... still on screen
			camera.Pan(0, 0, -600, -600);  // and now off the top-left

			Assert.Empty(Place(camera, (Tile, mesh)));
		}

		[Fact]
		public void TheSameViewAlwaysGivesTheSameLabels()
		{
			var labels = Enumerable.Range(0, 60).Select(i => new TileLabel(0, $"P{i}", At(260 + i * 37 % 500, 260 + i * 53 % 500), i % 7)).ToArray();
			var mesh = Mesh(labels);

			var first = Place(Camera(), (Tile, mesh)).Select(l => l.OriginX).ToArray();
			var second = Place(Camera(), (Tile, mesh)).Select(l => l.OriginX).ToArray();

			Assert.Equal(first, second);
		}
	}

	public class LabelGeometryTests
	{
		private static PlacedLabel Label(string text, float size = 16)
		{
			var layer = new SymbolStyleLayer("l", "basemap", "places", "name", size, ColorRgba.FromHex("#123456")) { HaloColor = ColorRgba.FromHex("#fff"), HaloWidth = 1.5 };
			return new PlacedLabel(layer, new FakeTextEngine().Shape(text, LabelFonts.Default), 100, 200, size);
		}

		[Fact]
		public void OneQuadPerGlyphWithInk()
		{
			var vertices = new List<TextVertex>();
			var indices = new List<uint>();

			Assert.True(LabelGeometry.Build([Label("A B")], new GlyphAtlas(256, 256), new FakeTextEngine(), vertices, indices));

			Assert.Equal(8, vertices.Count);
			Assert.Equal(12, indices.Count);
		}

		[Fact]
		public void GlyphsAreScaledFromTheAtlasSizeAndPlacedAlongThePen()
		{
			var vertices = new List<TextVertex>();
			var indices = new List<uint>();
			var atlas = new GlyphAtlas(256, 256);

			LabelGeometry.Build([Label("AB", 16)], atlas, new FakeTextEngine(), vertices, indices);

			// At 16 px the atlas glyph (32 px) is drawn at half size. 'A' starts at the pen (100), buffer 4 -> 2 px left.
			Assert.Equal(98, vertices[0].Position.X, 3);
			// 'B' starts half an em (8 px) further along.
			Assert.Equal(106, vertices[4].Position.X, 3);
			// The glyph's top: 22 px tall at 32 px, so 11 px above the baseline, plus 2 px of buffer.
			Assert.Equal(200 - 11 - 2, vertices[0].Position.Y, 3);
			// The distance field changes by 1 / (scale * radius) = 1 / (0.5 * 8) per screen pixel.
			Assert.Equal(0.25f, vertices[0].FieldPerPixel, 5);
			Assert.Equal(1.5f, vertices[0].HaloWidth);
		}

		[Fact]
		public void ReportsAFullAtlas()
		{
			var vertices = new List<TextVertex>();
			var indices = new List<uint>();

			Assert.False(LabelGeometry.Build([Label("ABCDEFGH")], new GlyphAtlas(64, 64), new FakeTextEngine(), vertices, indices));
		}
	}

	public class SymbolLayerMeshTests
	{
		[Fact]
		public void PointFeaturesBecomeLabels_WithFilterCaseAndSortKey()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("places")
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(100, 200), 1, ("name", "Oklahoma"), ("kind", "region"), ("min_zoom", 3.5))
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(10, 20), 2, ("name", "Tulsa"), ("kind", "locality"))
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(30, 40), 3, ("kind", "region"))
				.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 0), (5, 5)), 4, ("name", "Not a point"), ("kind", "region"));
			var style = new MapStyle("s",
			[
				new SymbolStyleLayer("regions", "basemap", "places", "name", 12, ColorRgba.FromHex("#000"))
				{
					Filter = FeatureFilter.Is("kind", "region"),
					Uppercase = true,
					SortKey = "min_zoom",
				},
			]);

			var mesh = new TileMeshBuilder(style, "basemap").Build(new TileCoord(5, 1, 1), MvtTile.Parse(builder.Build()));

			var label = Assert.Single(mesh.Labels);
			Assert.Equal(new TileLabel(0, "OKLAHOMA", new Vector2(100, 200), 3.5), label);
			Assert.False(mesh.IsEmpty);
		}
	}
}
