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
	public class LineLabelPlacerTests
	{
		// 12 px text along roads, with the default 250 px spacing and 45 degree bend limit.
		private static readonly MapStyle Style = new("roads",
		[
			new SymbolStyleLayer("road_names", "basemap", "roads", "name", 12, ColorRgba.FromHex("#555"))
			{
				Placement = SymbolPlacement.Line,
				Padding = 0,
			},
		]);

		// Zoom 3 over tile 3/4/4: the tile's 4096 units span exactly 512 pixels, top-left at screen (256, 256).
		private static MapCamera Camera()
		{
			var camera = new MapCamera { Zoom = 3 };
			camera.SetViewport(1024, 1024);
			camera.CenterWorld = new WorldPoint(4.5 / 8, 4.5 / 8);
			return camera;
		}

		private static readonly VisibleTile Tile = new(new TileCoord(3, 4, 4), 0);

		// A tile with roads given by screen points; the tile layer's extent is 512, so one tile unit is one pixel here.
		private static TileMesh Roads(params (string Name, (int X, int Y)[] Points)[] roads)
		{
			var builder = new MvtTileBuilder();
			var layer = builder.Layer("roads");
			layer.Extent = 512;
			foreach (var (name, points) in roads)
				layer.Feature(MvtGeometryType.LineString, GeometryCommands.Line(points.Select(p => (p.X - 256, p.Y - 256)).ToArray()), null, ("name", name));
			return new TileMeshBuilder(Style, "basemap").Build(Tile.Tile, MvtTile.Parse(builder.Build()));
		}

		private static IReadOnlyList<PlacedLabel> Place(TileMesh mesh) =>
			new LabelPlacer(new FakeTextEngine()).Place(Camera(), Style, [(Tile, mesh)]);

		[Fact]
		public void AStraightRoadGetsItsNameAlongIt_RepeatedEverySpacing()
		{
			// 500 px long: anchors at 125 and 375 px along, 250 px apart.
			var placed = Place(Roads(("Main St", [(260, 500), (760, 500)])));

			Assert.Equal(2, placed.Count);
			foreach (var label in placed)
			{
				var glyphs = label.LineGlyphs!;
				Assert.Equal(7, glyphs.Count);
				Assert.All(glyphs, g => Assert.Equal(0, g.Angle, 4));
				// Letters run left to right, 6 px apart (half an em at 12 px).
				for (var i = 1; i < glyphs.Count; i++)
					Assert.Equal(6, glyphs[i].Pen.X - glyphs[i - 1].Pen.X, 3);
				// The text's height is centred on the road: the baseline sits (0.8 - 0.2) / 2 * 12 = 3.6 px below it.
				Assert.All(glyphs, g => Assert.Equal(503.6, g.Pen.Y, 3));
			}
			Assert.Equal(new[] { 260 + 125 - 21f, 260 + 375 - 21f }, placed.Select(l => l.LineGlyphs![0].Pen.X).Order().Select(x => MathF.Round(x, 3)));
		}

		[Fact]
		public void ARoadDrawnRightToLeftStillReadsLeftToRight()
		{
			var placed = Place(Roads(("Main St", [(760, 500), (260, 500)])));

			Assert.NotEmpty(placed);
			foreach (var label in placed)
			{
				var glyphs = label.LineGlyphs!;
				Assert.All(glyphs, g => Assert.Equal(1, MathF.Cos(g.Angle), 4));
				for (var i = 1; i < glyphs.Count; i++)
					Assert.True(glyphs[i].Pen.X > glyphs[i - 1].Pen.X);
			}
		}

		[Fact]
		public void TextIsNotBentAroundASharpCorner()
		{
			// An L: 140 px east, then 300 px south. The 90 px name at the anchor 125 px in would bend over the corner at
			// 140 px, so it is skipped; the one 375 px in sits on the straight southern leg.
			var placed = Place(Roads(("Elm Street Name", [(260, 500), (400, 500), (400, 800)])));

			var label = Assert.Single(placed);
			Assert.All(label.LineGlyphs!, g => Assert.Equal(MathF.PI / 2, g.Angle, 4));
		}

		[Fact]
		public void TextNeverCurlsRoundToReadBackwards()
		{
			// A U-turn made of gentle 30 degree steps: no single bend is too sharp, but a name laid over the whole curve
			// would end with its last letters pointing back the way they came.
			var points = new List<(int X, int Y)>();
			for (var step = 0; step <= 6; step++)
			{
				var angle = step * Math.PI / 6;
				points.Add(((int)Math.Round(500 + 60 * Math.Sin(angle)), (int)Math.Round(440 + 60 - 60 * Math.Cos(angle))));
			}

			var placed = Place(Roads(("A Long Curving Road Name", points.ToArray())));

			Assert.All(placed.SelectMany(l => l.LineGlyphs!), g => Assert.True(MathF.Cos(g.Angle) >= -0.1f));
		}

		[Fact]
		public void ARoadTooShortForItsNameGetsNone()
		{
			Assert.Empty(Place(Roads(("A Very Long Avenue Name", [(400, 400), (430, 400)]))));
		}

		[Fact]
		public void OnlyAnchorsInsideTheTileAreUsed()
		{
			// The road lies in the tile's margin, left of its edge at x = 256: a neighbour's to label.
			Assert.Empty(Place(Roads(("Edge Rd", [(100, 500), (250, 500)]))));
		}

		[Fact]
		public void TheSameNameIsNotRepeatedCloseBy()
		{
			// Two parallel pieces of one street (as tiles often split them), 100 px apart: only one set of names.
			var placed = Place(Roads(("Oak St", [(260, 500), (760, 500)]), ("Oak St", [(260, 600), (760, 600)])));

			Assert.Equal(2, placed.Count);
			Assert.All(placed, l => Assert.Equal(503.6, l.LineGlyphs![0].Pen.Y, 3));
		}

		[Fact]
		public void DifferentNamesNearbyAreBothShown()
		{
			var placed = Place(Roads(("Oak St", [(260, 500), (760, 500)]), ("Pine St", [(260, 600), (760, 600)])));

			Assert.Equal(4, placed.Count);
		}
	}

	public class LineLabelGeometryTests
	{
		[Fact]
		public void EachLetterIsTurnedToItsAngle()
		{
			var layer = new SymbolStyleLayer("l", "basemap", "roads", "name", 16, ColorRgba.FromHex("#000")) { Placement = SymbolPlacement.Line };
			var shaped = new FakeTextEngine().Shape("A", LabelFonts.Default);
			var label = new PlacedLabel(layer, shaped, 0, 0, 16, [new PlacedGlyph(0, new Vector2(100, 100), MathF.PI / 2)]);
			var vertices = new List<TextVertex>();
			var indices = new List<uint>();

			LabelGeometry.Build([label], new GlyphAtlas(256, 256), new FakeTextEngine(), vertices, indices);

			// Running straight down the screen: "along" is (0, 1) and "down" is (-1, 0). The glyph's top-left at half
			// scale is 2 px before the pen and 13 px above the baseline, so it lands at (100 + 13, 100 - 2).
			Assert.Equal(4, vertices.Count);
			Assert.Equal(113, vertices[0].Position.X, 3);
			Assert.Equal(98, vertices[0].Position.Y, 3);
		}
	}

	public class LineLabelMeshTests
	{
		[Fact]
		public void LineFeaturesKeepTheirPathForLineLabels()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("roads")
				.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 0), (100, 0), (100, 50)), 1, ("name", "Main St"), ("kind", "major_road"), ("min_zoom", 9))
				.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 10), (100, 10)), 2, ("kind", "major_road"))
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(5, 5), 3, ("name", "Not a line"), ("kind", "major_road"));
			var style = new MapStyle("s",
			[
				new SymbolStyleLayer("road_names", "basemap", "roads", "name", 12, ColorRgba.FromHex("#000"))
				{
					Placement = SymbolPlacement.Line,
					SortKey = "min_zoom",
				},
			]);

			var mesh = new TileMeshBuilder(style, "basemap").Build(new TileCoord(5, 1, 1), MvtTile.Parse(builder.Build()));

			Assert.Empty(mesh.Labels);
			var label = Assert.Single(mesh.LineLabels);
			Assert.Equal("Main St", label.Text);
			Assert.Equal(9, label.SortKey);
			Assert.Equal(new[] { new Vector2(0, 0), new Vector2(100, 0), new Vector2(100, 50) }, label.Path);
			Assert.False(mesh.IsEmpty);
		}
	}
}
