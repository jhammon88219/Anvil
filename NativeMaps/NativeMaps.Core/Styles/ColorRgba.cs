using System;
using System.Globalization;

namespace NativeMaps.Core.Styles
{
	/// <summary>A colour as four 0..1 channels, the form a shader takes. Alpha is straight (not premultiplied).</summary>
	public readonly record struct ColorRgba(float R, float G, float B, float A)
	{
		/// <summary>Parses "#rgb", "#rrggbb" or "#rrggbbaa".</summary>
		public static ColorRgba FromHex(string hex)
		{
			ArgumentNullException.ThrowIfNull(hex);
			var digits = hex.StartsWith('#') ? hex.AsSpan(1) : hex.AsSpan();
			switch (digits.Length)
			{
				case 3:
					return new ColorRgba(Nibble(digits[0]), Nibble(digits[1]), Nibble(digits[2]), 1f);
				case 6:
					return new ColorRgba(Byte(digits[0..2]), Byte(digits[2..4]), Byte(digits[4..6]), 1f);
				case 8:
					return new ColorRgba(Byte(digits[0..2]), Byte(digits[2..4]), Byte(digits[4..6]), Byte(digits[6..8]));
				default:
					throw new FormatException($"\"{hex}\" is not a #rgb, #rrggbb or #rrggbbaa colour.");
			}

			static float Nibble(char c) => int.Parse(c.ToString(), NumberStyles.HexNumber, CultureInfo.InvariantCulture) * 17 / 255f;

			static float Byte(ReadOnlySpan<char> pair) => int.Parse(pair, NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255f;
		}

		public ColorRgba WithAlpha(float alpha) => this with { A = alpha };
	}
}
