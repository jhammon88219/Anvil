using System.Numerics;
using NativeMaps.Core.Features;
using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Tiles;
using NativeMaps.Tests.Fixtures;
using static NativeMaps.Core.Styles.FeatureFilter;

namespace NativeMaps.Tests.Meshes
{
	// Icons: small vector drawings placed at points, turned by a property, shifted off the point.
	public class IconTests
	{
		private static readonly ColorRgba Red = ColorRgba.FromHex("#f00");
		private static readonly ColorRgba Black = ColorRgba.FromHex("#000");

		// A 4 x 4 square centred on the anchor.
		private static readonly MapIcon Square = MapIcon.Create(icon => icon.Fill(Red, new(-2, -2), new(2, -2), new(2, 2), new(-2, 2)));

		private static readonly TileCoord Tile = new(10, 246, 408);

		[Fact]
		public void AFilledShapeIsTwoTrianglesInItsColour_AndItsRadiusIsItsFarthestCorner()
		{
			Assert.Equal(4, Square.Vertices.Count);
			Assert.Equal(6, Square.Indices.Count);
			Assert.All(Square.Vertices, v => Assert.Equal(Red, v.Color));
			Assert.Equal(MathF.Sqrt(8), Square.Radius, 4);
		}

		[Fact]
		public void AStrokeIsWidenedAroundItsLine_AndDrawsAfterTheFill()
		{
			var icon = MapIcon.Create(b => b
				.Fill(Red, new(-2, -2), new(2, -2), new(2, 2), new(-2, 2))
				.Stroke(Black, 2, closed: false, new(-4, 0), new(4, 0)));

			var stroke = icon.Vertices.Skip(4).ToList();
			Assert.All(stroke, v => Assert.Equal(Black, v.Color));
			// A straight 2 px line from x -4 to 4 along y 0: its corners sit 1 px either side.
			Assert.Equal(new[] { -1f, 1f }, stroke.Select(v => v.Offset.Y).Distinct().Order());
			Assert.True(icon.Indices.Skip(6).All(i => i >= 4), "the stroke's triangles come after the fill's");
		}

		private static TileMesh Build(IconStyleLayer layer, params (int X, int Y, double Turn)[] points)
		{
			var tile = new MvtTileBuilder();
			var markers = tile.Layer("markers");
			foreach (var (x, y, turn) in points)
				markers.Feature(MvtGeometryType.Point, GeometryCommands.Point(x, y), null, ("kind", "storm"), ("heading", turn));
			markers.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 0), (100, 0)), null, ("kind", "storm"));
			return new TileMeshBuilder(new MapStyle("icons", [layer]), "overlay").Build(Tile, MvtTile.Parse(tile.Build()));
		}

		[Fact]
		public void EachPointInsideTheTileGetsTheIcon_ShiftedThenTurned()
		{
			var layer = new IconStyleLayer("arrows", "overlay", "markers", Square) { RotationProperty = "heading", Offset = new Vector2(0, -10) };

			var mesh = Build(layer, (100, 200, 90), (-30, 200, 0));

			Assert.Equal(new TileMeshDraw(0, TileMeshDrawKind.Icon, 0, 6), Assert.Single(mesh.Draws));
			var vertices = mesh.IconVertices.ToArray();
			Assert.Equal(4, vertices.Length);                                   // the point in the margin is the neighbour's
			Assert.All(vertices, v => Assert.Equal(new Vector2(100, 200), v.Position));
			// Shifted 10 px up, then turned 90 degrees clockwise: it now sits 10 px to the right.
			var centre = vertices.Aggregate(Vector2.Zero, (sum, v) => sum + v.Offset) / vertices.Length;
			Assert.Equal(10, centre.X, 4);
			Assert.Equal(0, centre.Y, 4);
		}

		[Fact]
		public void AnIconsOpacityAndAlignmentKeepTheMeshes_ButItsTurnShiftAndFilterDoNot()
		{
			var filter = Is("kind", "storm");
			var layer = new IconStyleLayer("arrows", "overlay", "markers", Square) { Filter = filter, RotationProperty = "heading" };
			MapStyle Style(IconStyleLayer l) => new("s", [l]);

			Assert.True(TileMeshBuilder.BuildsSameMeshes(Style(layer), Style(layer with { Opacity = 0.3, Alignment = IconAlignment.Map }), "overlay"));
			Assert.False(TileMeshBuilder.BuildsSameMeshes(Style(layer), Style(layer with { Offset = new Vector2(1, 0) }), "overlay"));
			Assert.False(TileMeshBuilder.BuildsSameMeshes(Style(layer), Style(layer with { RotationProperty = null }), "overlay"));
			Assert.False(TileMeshBuilder.BuildsSameMeshes(Style(layer), Style(layer with { Filter = Is("kind", "other") }), "overlay"));
		}

		[Fact]
		public void AClickWithinTheIconsShiftAndSizeOfItsPointHitsIt()
		{
			// Point (100, 200) in a 4096 tile; at 512 px across, a pixel is 8 tile units. Reach = 10 shift + 2.83 size + 3.
			var layer = new IconStyleLayer("arrows", "overlay", "markers", Square) { Offset = new Vector2(0, -10) };
			var tile = new MvtTileBuilder();
			tile.Layer("markers").Feature(MvtGeometryType.Point, GeometryCommands.Point(100, 200), null, ("kind", "storm"));
			var mvt = MvtTile.Parse(tile.Build());
			List<FeatureHit> Find(double pixelsRight) =>
				FeatureQuery.Find(mvt, new MapStyle("s", [layer]), "overlay", 10, (100 + pixelsRight * 8) / 4096, 200.0 / 4096, 1.0 / 512);

			Assert.Single(Find(15));
			Assert.Empty(Find(17));
		}
	}
}
