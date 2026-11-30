using NativeMaps.Core.Styles;
using NativeMaps.Core.Text;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Text
{
	public class SignedDistanceFieldTests
	{
		// A 20 x 20 solid square, with a 4-pixel buffer: 28 x 28 out.
		private static byte[] Square(int size = 20, int buffer = 4, float radius = 8) =>
			SignedDistanceField.Generate(Enumerable.Repeat((byte)255, size * size).ToArray(), size, size, buffer, radius);

		private static byte At(byte[] field, int x, int y, int width = 28) => field[y * width + x];

		[Fact]
		public void AddsTheBufferOnEverySide()
		{
			Assert.Equal(28 * 28, Square().Length);
		}

		[Fact]
		public void TheOutlineSitsAtThreeQuarters()
		{
			var field = Square();

			// Pixel centres just inside and just outside the left edge (which runs between x = 3 and x = 4).
			var inside = At(field, 4, 14) / 255.0;
			var outside = At(field, 3, 14) / 255.0;

			// Solid pixels on either side are each one pixel from the nearest pixel of the other kind: 1/8 of the radius
			// either side of 0.75, so the outline sits exactly between them.
			// Within one stored step (1/255), since the field is kept in whole bytes.
			Assert.Equal(0.75 + 1.0 / 8, inside, 1.0 / 255);
			Assert.Equal(0.75 - 1.0 / 8, outside, 1.0 / 255);
		}

		[Fact]
		public void ValuesFallWithDistanceOutsideAndRiseInside()
		{
			var field = Square();
			var row = Enumerable.Range(0, 14).Select(x => At(field, x, 14)).ToArray();

			for (var x = 1; x < row.Length; x++)
				Assert.True(row[x] >= row[x - 1], $"x = {x}: {row[x]} < {row[x - 1]}");
			Assert.True(At(field, 14, 14) > 240);   // deep inside
			// The buffer's corner is 5.66 pixels from the square's corner: 255 - 255 * (5.66 / 8 + 0.25) = 11.
			Assert.Equal(11, At(field, 0, 0));
		}

		[Fact]
		public void DistanceIsEuclidean()
		{
			var field = Square(radius: 8);

			// 3 pixels straight out from the left edge, and 3 pixels diagonally out from the top-left corner.
			var straight = 0.75 - 255 * (3.0 / 8) / 255;
			var diagonal = 0.75 - 255 * (Math.Sqrt(3 * 3 + 3 * 3) / 8) / 255;
			Assert.Equal(straight, At(field, 1, 14) / 255.0, 1);
			Assert.True(At(field, 1, 1) / 255.0 < straight);
			Assert.Equal(Math.Max(0, diagonal), At(field, 1, 1) / 255.0, 1);
		}

		[Fact]
		public void AnEmptyBitmapIsAllOutside()
		{
			var field = SignedDistanceField.Generate(new byte[16], 4, 4, 2, 8);

			Assert.All(field, value => Assert.Equal(0, value));
		}
	}

	public class GlyphAtlasTests
	{
		private static GlyphKey Glyph(char c) => new(LabelFonts.Default, c);

		[Fact]
		public void AddsAGlyphOnceAndReturnsTheSamePlaceAfterwards()
		{
			var engine = new FakeTextEngine();
			var atlas = new GlyphAtlas(256, 256);

			Assert.True(atlas.TryGet(Glyph('A'), engine, out var first));
			Assert.True(atlas.TryGet(Glyph('A'), engine, out var again));

			Assert.Equal(first, again);
			Assert.Equal(1, engine.RasterizeCalls);
			// 16 x 22 pixels at the atlas's 32 px size, plus a 4-pixel buffer each side.
			Assert.Equal(16 + 8, first.Width);
			Assert.Equal(22 + 8, first.Height);
			Assert.Equal(-4, first.Left);
			Assert.Equal(-22 - 4, first.Top);
		}

		[Fact]
		public void GlyphsDoNotOverlap()
		{
			var engine = new FakeTextEngine();
			var atlas = new GlyphAtlas(256, 256);
			var placed = new List<AtlasGlyph>();
			foreach (var c in "ABCDEFGHIJKLMNOPQRSTUVWXYZ")
			{
				Assert.True(atlas.TryGet(Glyph(c), engine, out var glyph));
				placed.Add(glyph);
			}

			foreach (var a in placed)
			{
				foreach (var b in placed.Where(b => b != a))
					Assert.False(a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height);
				Assert.InRange(a.X + a.Width, 1, 256);
				Assert.InRange(a.Y + a.Height, 1, 256);
			}
		}

		[Fact]
		public void AGlyphWithNoInkTakesNoSpace()
		{
			var atlas = new GlyphAtlas(256, 256);

			Assert.True(atlas.TryGet(Glyph(' '), new FakeTextEngine(), out var space));

			Assert.True(space.IsEmpty);
			Assert.False(atlas.TakeDirtyRows(out _, out _));
		}

		[Fact]
		public void ReportsFullAndStartsAgainAfterClear()
		{
			var engine = new FakeTextEngine();
			var atlas = new GlyphAtlas(64, 64);

			// Each fake glyph is 24 x 30 with its buffer: two shelves of two fit in 64 x 64, a fifth does not.
			foreach (var c in "ABCD")
				Assert.True(atlas.TryGet(Glyph(c), engine, out _));
			Assert.False(atlas.TryGet(Glyph('E'), engine, out _));

			atlas.Clear();
			Assert.Equal(0, atlas.GlyphCount);
			Assert.True(atlas.TryGet(Glyph('E'), engine, out var e));
			Assert.Equal(0, e.X);
			Assert.Equal(0, e.Y);
		}

		[Fact]
		public void TracksWhichRowsChanged()
		{
			var engine = new FakeTextEngine();
			var atlas = new GlyphAtlas(256, 256);

			atlas.TryGet(Glyph('A'), engine, out var a);

			Assert.True(atlas.TakeDirtyRows(out var top, out var bottom));
			Assert.Equal(a.Y, top);
			Assert.Equal(a.Y + a.Height - 1, bottom);
			Assert.False(atlas.TakeDirtyRows(out _, out _));
			Assert.True(atlas.Pixels[(a.Y + a.Height / 2) * 256 + a.X + a.Width / 2] > 200);
		}
	}
}
