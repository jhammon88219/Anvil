using System;

namespace NativeMaps.Core.Text
{
	/// <summary>
	/// Turns a glyph's coverage bitmap into a signed distance field (SDF): an image where each pixel holds how far it is
	/// from the glyph's outline, inside or out, instead of how dark it is.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Why: a coverage bitmap looks blurry or blocky when scaled; a distance field can be scaled, and given a halo, with
	/// crisp edges, because the shader decides per screen pixel which side of the outline it is on. One small bitmap per
	/// glyph then serves every text size. This is the technique MapLibre and most game engines use for text.
	/// </para>
	/// <para>
	/// Values are stored in one byte: the outline sits at 192 (0.75); every <see cref="GlyphAtlas.Radius"/> pixels
	/// outward lowers the value by 255, inward raises it, clamped to 0..255. Anti-aliased edge pixels give sub-pixel
	/// accuracy. Distances use the exact Euclidean distance transform of Felzenszwalb and Huttenlocher
	/// ("Distance Transforms of Sampled Functions", 2012), run once from the outside and once from the inside.
	/// </para>
	/// </remarks>
	public static class SignedDistanceField
	{
		/// <summary>Where the outline sits in a stored value: 1 - Cutoff, so 0.75 (192 of 255).</summary>
		public const float Cutoff = 0.25f;

		private const double Infinity = 1e20;

		/// <summary>
		/// The distance field of a <paramref name="width"/> x <paramref name="height"/> coverage bitmap, with
		/// <paramref name="buffer"/> empty pixels added on every side so halos have room. The result is
		/// (width + 2 * buffer) x (height + 2 * buffer) bytes, row by row.
		/// </summary>
		public static byte[] Generate(ReadOnlySpan<byte> coverage, int width, int height, int buffer, float radius)
		{
			if (width < 0 || height < 0 || buffer < 0 || coverage.Length < width * height)
				throw new ArgumentException("The coverage bitmap does not match its size.");
			if (!(radius > 0))
				throw new ArgumentOutOfRangeException(nameof(radius));

			var fullWidth = width + 2 * buffer;
			var fullHeight = height + 2 * buffer;
			var size = fullWidth * fullHeight;

			// Squared distance to the nearest inside pixel (outer) and to the nearest outside pixel (inner).
			var outer = new double[size];
			var inner = new double[size];
			Array.Fill(outer, Infinity);

			for (var y = 0; y < height; y++)
			{
				for (var x = 0; x < width; x++)
				{
					var a = coverage[y * width + x] / 255.0;
					var j = (y + buffer) * fullWidth + x + buffer;
					if (a >= 1)
					{
						outer[j] = 0;
						inner[j] = Infinity;
					}
					else if (a > 0)
					{
						// A partly covered pixel: the outline crosses it, about (0.5 - coverage) pixels from its centre.
						var d = 0.5 - a;
						outer[j] = d > 0 ? d * d : 0;
						inner[j] = d < 0 ? d * d : 0;
					}
				}
			}

			var scratch = new Scratch(Math.Max(fullWidth, fullHeight));
			Transform2D(outer, fullWidth, fullHeight, scratch);
			Transform2D(inner, fullWidth, fullHeight, scratch);

			var result = new byte[size];
			for (var i = 0; i < size; i++)
			{
				var distance = Math.Sqrt(outer[i]) - Math.Sqrt(inner[i]);
				var value = Math.Round(255 - 255 * (distance / radius + Cutoff));
				result[i] = (byte)Math.Clamp(value, 0, 255);
			}
			return result;
		}

		private sealed class Scratch(int length)
		{
			public readonly double[] F = new double[length];
			public readonly double[] Z = new double[length + 1];
			public readonly int[] V = new int[length];
		}

		// The 2D transform is the 1D transform down every column, then along every row.
		private static void Transform2D(double[] grid, int width, int height, Scratch scratch)
		{
			for (var x = 0; x < width; x++)
				Transform1D(grid, x, width, height, scratch);
			for (var y = 0; y < height; y++)
				Transform1D(grid, y * width, 1, width, scratch);
		}

		// For each sample, the smallest (distance squared + value) over all samples on the line: the lower envelope of
		// parabolas, built left to right and then read off.
		private static void Transform1D(double[] grid, int offset, int stride, int length, Scratch scratch)
		{
			var f = scratch.F;
			var z = scratch.Z;
			var v = scratch.V;

			v[0] = 0;
			z[0] = -Infinity;
			z[1] = Infinity;
			f[0] = grid[offset];

			for (int q = 1, k = 0; q < length; q++)
			{
				f[q] = grid[offset + q * stride];
				var q2 = (double)q * q;
				double s;
				do
				{
					var r = v[k];
					s = (f[q] - f[r] + q2 - (double)r * r) / (q - r) / 2;
				}
				while (s <= z[k] && --k > -1);

				k++;
				v[k] = q;
				z[k] = s;
				z[k + 1] = Infinity;
			}

			for (int q = 0, k = 0; q < length; q++)
			{
				while (z[k + 1] < q)
					k++;
				var r = v[k];
				var qr = (double)q - r;
				grid[offset + q * stride] = f[r] + qr * qr;
			}
		}
	}
}
