using System.Numerics;
using NativeMaps.Core.Cameras;
using NativeMaps.Core.Styles;

namespace NativeMaps.Tests.Styles
{
	// Images on the map: a lattice mesh's image coordinates and triangles, and what an image shows where.
	public class MapImageTests
	{
		private static List<GeoPoint> Lattice(int columns, int rows) =>
			Enumerable.Range(0, rows + 1).SelectMany(r => Enumerable.Range(0, columns + 1).Select(c => new GeoPoint(-100 + c, 30 + r))).ToList();

		[Fact]
		public void ALatticeShowsEachCellsCentre_CornerToCorner_InTwoTrianglesPerSquare()
		{
			// A 2 x 1 lattice over a 5 x 3 image: points at cells 0, 2 and 4 across, 0 and 2 down.
			var mesh = MapImageMesh.Lattice(2, 1, Lattice(2, 1), 5, 3);

			Assert.Equal(new Vector2(0.5f / 5, 0.5f / 3), mesh.ImageCoordinates[0]);
			Assert.Equal(new Vector2(2.5f / 5, 0.5f / 3), mesh.ImageCoordinates[1]);
			Assert.Equal(new Vector2(4.5f / 5, 2.5f / 3), mesh.ImageCoordinates[5]);
			Assert.Equal(2 * 1 * 6, mesh.Indices.Count);
			Assert.Equal(new uint[] { 0, 1, 4, 0, 4, 3 }, mesh.Indices.Take(6));
			// World coordinates: longitude -100 is 80/360 across.
			Assert.Equal(80f / 360, mesh.World[0].X, 5);
		}

		[Fact]
		public void AnImageShowsItsNearestCellsPaletteColour()
		{
			var palette = Enumerable.Range(0, 256).Select(i => new ColorRgba(i / 255f, 0, 0, i == 0 ? 0 : 1)).ToArray();
			var mesh = MapImageMesh.Lattice(1, 1, Lattice(1, 1), 2, 2);
			var image = new MapImage(mesh, 2, 2, new byte[] { 0, 10, 20, 30 }, palette);

			Assert.Equal(0, image.ColorAt(new Vector2(0.1f, 0.1f)).A);               // code 0: transparent
			Assert.Equal(10 / 255f, image.ColorAt(new Vector2(0.9f, 0.1f)).R, 5);
			Assert.Equal(30 / 255f, image.ColorAt(new Vector2(0.9f, 0.9f)).R, 5);
		}

		[Fact]
		public void AnImageMustHaveOneCodePerCell_AndAFullPalette()
		{
			var mesh = MapImageMesh.Lattice(1, 1, Lattice(1, 1), 2, 2);
			var palette = new ColorRgba[256];

			Assert.Throws<ArgumentException>(() => new MapImage(mesh, 2, 2, new byte[3], palette));
			Assert.Throws<ArgumentException>(() => new MapImage(mesh, 2, 2, new byte[4], new ColorRgba[255]));
		}
	}
}
