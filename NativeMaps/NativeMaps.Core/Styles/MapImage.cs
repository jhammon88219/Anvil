using System;
using System.Collections.Generic;
using System.Numerics;
using NativeMaps.Core.Cameras;

namespace NativeMaps.Core.Styles
{
	/// <summary>
	/// The shape an image is draped over: points on the map, each with the place in the image it shows, joined into
	/// triangles. The image is stretched linearly (in Web Mercator) between the points, so a fine enough mesh puts a grid
	/// in any projection (a weather model's Lambert grid, a radar's polar sweep) on the map with no projection maths per
	/// pixel. Build it once and keep it: images that share a mesh share its GPU buffers.
	/// </summary>
	public sealed class MapImageMesh
	{
		/// <param name="points">Where each mesh point is on the map.</param>
		/// <param name="imageCoordinates">The place in the image each point shows, 0 to 1 across and down the image.</param>
		/// <param name="indices">Three points per triangle.</param>
		public MapImageMesh(IReadOnlyList<GeoPoint> points, IReadOnlyList<Vector2> imageCoordinates, IReadOnlyList<uint> indices)
		{
			ArgumentNullException.ThrowIfNull(points);
			ArgumentNullException.ThrowIfNull(imageCoordinates);
			ArgumentNullException.ThrowIfNull(indices);
			if (points.Count != imageCoordinates.Count)
				throw new ArgumentException("Every point needs its image coordinate.", nameof(imageCoordinates));
			if (indices.Count % 3 != 0)
				throw new ArgumentException("Indices come three to a triangle.", nameof(indices));
			Points = points;
			ImageCoordinates = imageCoordinates;
			Indices = indices;
			World = new Vector2[points.Count];
			for (var i = 0; i < points.Count; i++)
			{
				var world = WebMercator.ToWorld(points[i]);
				World[i] = new Vector2((float)world.X, (float)world.Y);
			}
		}

		public IReadOnlyList<GeoPoint> Points { get; }

		public IReadOnlyList<Vector2> ImageCoordinates { get; }

		public IReadOnlyList<uint> Indices { get; }

		/// <summary>The points in world coordinates (0 to 1 across the whole Web Mercator world), as the renderer draws them.</summary>
		public Vector2[] World { get; }

		/// <summary>
		/// A lattice mesh: (<paramref name="columns"/> + 1) by (<paramref name="rows"/> + 1) points given row by row, each
		/// on an even step across an image <paramref name="imageWidth"/> by <paramref name="imageHeight"/> cells, from cell
		/// (0, 0) to the last cell, showing that cell's centre. Row 0 of the points is row 0 of the image.
		/// </summary>
		public static MapImageMesh Lattice(int columns, int rows, IReadOnlyList<GeoPoint> points, int imageWidth, int imageHeight)
		{
			if (columns < 1 || rows < 1)
				throw new ArgumentOutOfRangeException(nameof(columns), "A lattice needs at least one cell each way.");
			if (points.Count != (columns + 1) * (rows + 1))
				throw new ArgumentException("A lattice has (columns + 1) x (rows + 1) points.", nameof(points));
			var coordinates = new Vector2[points.Count];
			for (int r = 0, k = 0; r <= rows; r++)
			{
				for (var c = 0; c <= columns; c++, k++)
				{
					coordinates[k] = new Vector2(
						(float)((c * (imageWidth - 1.0) / columns + 0.5) / imageWidth),
						(float)((r * (imageHeight - 1.0) / rows + 0.5) / imageHeight));
				}
			}
			var indices = new uint[columns * rows * 6];
			for (int r = 0, i = 0; r < rows; r++)
			{
				for (var c = 0; c < columns; c++)
				{
					var a = (uint)(r * (columns + 1) + c);
					var b = a + 1;
					var d = a + (uint)columns + 1;
					var e = d + 1;
					indices[i++] = a; indices[i++] = b; indices[i++] = e;
					indices[i++] = a; indices[i++] = e; indices[i++] = d;
				}
			}
			return new MapImageMesh(points, coordinates, indices);
		}
	}

	/// <summary>
	/// An image to draw on the map: a grid of one-byte codes, coloured through a 256-entry palette, draped over a
	/// <see cref="MapImageMesh"/>. Codes suit data images (a weather model field, a radar sweep): the palette is the colour
	/// table, and a code whose palette colour is transparent is not drawn. Cells are drawn crisp (no smoothing between them).
	/// </summary>
	/// <remarks>
	/// An image is uploaded to the GPU once and kept while it is drawn; a new frame is a new image. Keep the mesh and the
	/// palette and reuse them across frames, so only the codes are uploaded each time.
	/// </remarks>
	public sealed class MapImage
	{
		/// <param name="width">Cells across.</param>
		/// <param name="height">Cells down; row 0 is the image's top in image coordinates (0).</param>
		/// <param name="codes">One byte per cell, row by row.</param>
		/// <param name="palette">256 colours, one per code.</param>
		public MapImage(MapImageMesh mesh, int width, int height, ReadOnlyMemory<byte> codes, IReadOnlyList<ColorRgba> palette)
		{
			ArgumentNullException.ThrowIfNull(mesh);
			ArgumentNullException.ThrowIfNull(palette);
			if (width < 1 || height < 1)
				throw new ArgumentOutOfRangeException(nameof(width), "An image needs at least one cell.");
			if (codes.Length != width * height)
				throw new ArgumentException($"The image has {width} x {height} cells but {codes.Length} codes.", nameof(codes));
			if (palette.Count != 256)
				throw new ArgumentException("The palette needs 256 colours, one per code.", nameof(palette));
			Mesh = mesh;
			Width = width;
			Height = height;
			Codes = codes;
			Palette = palette;
		}

		public MapImageMesh Mesh { get; }

		public int Width { get; }

		public int Height { get; }

		public ReadOnlyMemory<byte> Codes { get; }

		public IReadOnlyList<ColorRgba> Palette { get; }

		/// <summary>The colour the image shows at an image coordinate (nearest cell), as the renderer draws it.</summary>
		public ColorRgba ColorAt(Vector2 imageCoordinate)
		{
			var x = Math.Clamp((int)(imageCoordinate.X * Width), 0, Width - 1);
			var y = Math.Clamp((int)(imageCoordinate.Y * Height), 0, Height - 1);
			return Palette[Codes.Span[y * Width + x]];
		}
	}
}
