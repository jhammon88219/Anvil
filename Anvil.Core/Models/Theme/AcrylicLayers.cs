using System;

namespace Anvil.Models
{
	/// <summary>One color with its alpha, 0 to 255 each (Core has no Windows color type).</summary>
	public readonly record struct AcrylicColor(byte A, byte R, byte G, byte B);

	/// <summary>
	/// The two colors WinUI's AcrylicBrush lays over its blur for a given tint: first one that sets how bright the picture
	/// is, then one that sets its hue. The same sums as WinUI's own AcrylicBrush.cpp, so a brush that draws these two over
	/// a 30 px blur looks like the real acrylic.
	/// </summary>
	/// <remarks>Used only by Anvil.App's AcrylicStandInBrush, where Windows' transparency effects are off.</remarks>
	public readonly record struct AcrylicLayers(AcrylicColor Luminosity, AcrylicColor Tint)
	{
		/// <summary>The blur's strength in WinUI's acrylic.</summary>
		public const float BlurAmount = 30f;

		/// <summary>How strongly the grain shows in WinUI's acrylic.</summary>
		public const float NoiseOpacity = 0.02f;

		/// <param name="tint">The brush's TintColor.</param>
		/// <param name="tintOpacity">The brush's TintOpacity, 0 to 1. TintLuminosityOpacity is taken as not set.</param>
		public static AcrylicLayers For(AcrylicColor tint, double tintOpacity)
		{
			tintOpacity = Math.Clamp(tintOpacity, 0, 1);
			var (hue, saturation, value) = ToHsv(tint);

			// The brightness layer: the tint with its brightness kept off pure black and white. It uses the tint opacity as
			// given, without the easing below.
			var bright = FromHsv(hue, saturation, Math.Clamp(value, 0.125, 0.965));
			var givenAlpha = Math.Round(tint.A * tintOpacity) / 255.0;
			var brightAlpha = Math.Min(1.0, 0.15 + givenAlpha * (1.03 - 0.15));

			return new AcrylicLayers(
				bright with { A = ToByte(brightAlpha) },
				tint with { A = (byte)Math.Round(tint.A * tintOpacity * TintOpacityEasing(saturation, value)) });
		}

		// WinUI thins the tint a little: most for white, less for black, least for mid tones and strong colors.
		private static double TintOpacityEasing(double saturation, double value)
		{
			const double mid = 0.5, midMax = 0.90, whiteMax = 0.45, blackMax = 0.85;
			if (value == mid) { return midMax; }
			var lowest = value > mid ? whiteMax : blackMax;
			var suppression = midMax - lowest;
			if (saturation > 0) { suppression *= Math.Max(1 - saturation * 2, 0); }
			return midMax - suppression * (Math.Abs(value - mid) / mid);
		}

		private static byte ToByte(double unit) => (byte)Math.Round(unit * 255);

		private static (double Hue, double Saturation, double Value) ToHsv(AcrylicColor color)
		{
			double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
			var max = Math.Max(r, Math.Max(g, b));
			var chroma = max - Math.Min(r, Math.Min(g, b));
			if (chroma == 0) { return (0, 0, max); }
			var sector = max == r ? (g - b) / chroma
				: max == g ? (b - r) / chroma + 2
				: (r - g) / chroma + 4;
			return (((sector * 60) + 360) % 360, chroma / max, max);
		}

		private static AcrylicColor FromHsv(double hue, double saturation, double value)
		{
			byte Channel(double n)
			{
				var k = (n + hue / 60) % 6;
				return ToByte(value - value * saturation * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)));
			}
			return new AcrylicColor(255, Channel(5), Channel(3), Channel(1));
		}
	}
}
