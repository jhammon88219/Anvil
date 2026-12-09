using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	// ===== EDGE-HATCH (experimental bolt-on, the user's call 2026-10-30 - grep EDGE-HATCH to find every piece) =====
	// A cross-hatch band where the chrome meets the map - above the bottom tiers and along an open temporal pane's map
	// side - whose lines thin out and/or fade toward the map, in place of the black cast shadow. Settings -> Edges.

	/// <summary>The hatch's look, as persisted tokens (<c>AppSettings.EdgeHatchStyle</c>). Shadow = the old black cast shadow.</summary>
	public static class EdgeHatchStyles
	{
		public const string Thin = "thin";
		public const string Fade = "fade";
		public const string Both = "both";
		public const string Shadow = "shadow";

		public static readonly IReadOnlyList<string> Tokens = new[] { Thin, Fade, Both, Shadow };
		public static readonly IReadOnlyList<string> Labels = new[] { "Thinning", "Fading", "Both", "Black shadow" };

		/// <summary>A known token, else <see cref="Both"/> (the default).</summary>
		public static string Normalize(string? token) => token is not null && Tokens.Contains(token) ? token : Both;

		public static int IndexOf(string? token) => Tokens.ToList().IndexOf(Normalize(token));

		public static string At(int index) => Tokens[Math.Clamp(index, 0, Tokens.Count - 1)];

		/// <summary>A hatch draws (anything but the black shadow).</summary>
		public static bool IsHatch(string? token) => Normalize(token) != Shadow;

		/// <summary>Lines drop out with distance (Thinning or Both).</summary>
		public static bool Thins(string? token) => Normalize(token) is Thin or Both;

		/// <summary>Lines fade with distance (Fading or Both).</summary>
		public static bool Fades(string? token) => Normalize(token) is Fade or Both;
	}

	/// <summary>
	/// The band's PATTERN (<c>AppSettings.EdgeHatchPattern</c>): crossing lines (the hatch) or a dot-matrix fade - two
	/// visual directions kept side by side (the user's call, 2026-10-30), like the console's Classic / Dot matrix
	/// scrubbers. The style (thin / fade / both), colour, opacity and band width apply to either; for Dots, spacing is
	/// the dot PITCH and weight the dot SIZE.
	/// </summary>
	public static class EdgeHatchPatterns
	{
		public const string Hatch = "hatch";
		public const string Dots = "dots";

		public static readonly IReadOnlyList<string> Tokens = new[] { Hatch, Dots };
		public static readonly IReadOnlyList<string> Labels = new[] { "Hatch", "Dots" };

		/// <summary>A known token, else <see cref="Hatch"/>.</summary>
		public static string Normalize(string? token) => token == Dots ? Dots : Hatch;

		public static int IndexOf(string? token) => Normalize(token) == Dots ? 1 : 0;

		public static string At(int index) => index == 1 ? Dots : Hatch;
	}

	/// <summary>
	/// The hatch's line colour (<c>AppSettings.EdgeHatchColor</c>): a <c>#RRGGBB</c>, or empty = the SURFACE the band hangs
	/// on (the tier, or the pane - the chrome dissolving into the map, themed). Presets + any custom colour (the swatch
	/// picker's "+" chip), the scope-colour pattern (<see cref="ScopeColors"/>).
	/// </summary>
	/// <remarks>
	/// The surface colour is nearly black in the dark theme, so over a dark basemap it only shows where something bright
	/// is under it (the user's note, 2026-10-30) - hence the presets lean light / vivid. The old tokens ("surface",
	/// "black", "white" = 35% white) migrate on read; the 35% now lives in the line-opacity slider.
	/// </remarks>
	public static class EdgeHatchColors
	{
		/// <summary>The surface the band hangs on - the default, and what anything unrecognized falls back to.</summary>
		public const string Surface = "";

		/// <summary>The presets in picker order: hex (or empty) and a name for the tooltip.</summary>
		public static IReadOnlyList<(string Hex, string Name)> Presets { get; } = new[]
		{
			(Surface, "Bar surface (follows the theme)"),
			("#9CA3AF", "Grey"),
			("#FFFFFF", "White"),
			("#22D3EE", "Cyan"),
			("#FFD60A", "Yellow"),
			("#FF9F1A", "Orange"),
			("#FF4FD8", "Magenta"),
			("#000000", "Black"),
		};

		/// <summary>An upper-case <c>#RRGGBB</c>, or <see cref="Surface"/> for empty / unrecognized. Migrates the retired tokens.</summary>
		public static string Normalize(string? token) => token switch
		{
			"surface" => Surface,
			"black" => "#000000",
			"white" => "#FFFFFF",
			_ => ScopeColors.Normalize(token),
		};

		/// <summary>The preset index of a colour; -1 for a valid hex that isn't a preset (a custom colour).</summary>
		public static int IndexOf(string? token)
		{
			var hex = Normalize(token);
			for (int i = 0; i < Presets.Count; i++)
			{
				if (Presets[i].Hex == hex) { return i; }
			}
			return -1;
		}

		public static string FromIndex(int index) => Presets[Math.Clamp(index, 0, Presets.Count - 1)].Hex;

		/// <summary>The retired "white" token meant white at this line opacity, percent.</summary>
		internal const double RetiredWhiteOpacity = 35;
	}

	/// <summary>The hatch's numbers: defaults (the user's picks from the mock-up, 2026-10-30) and ranges.</summary>
	public static class EdgeHatchSizes
	{
		public const double DefaultWidth = 35, MinWidth = 16, MaxWidth = 72;
		public const double DefaultSpacing = 5, MinSpacing = 3, MaxSpacing = 12;
		public const double DefaultWeight = 2, MinWeight = 0.5, MaxWeight = 2;
		public const double DefaultOpacity = 100, MinOpacity = 10, MaxOpacity = 100;

		/// <summary>The lines' opacity, percent (whole steps).</summary>
		public static double Opacity(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v), MinOpacity, MaxOpacity) : DefaultOpacity;

		public static double Width(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v), MinWidth, MaxWidth) : DefaultWidth;

		public static double Spacing(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v), MinSpacing, MaxSpacing) : DefaultSpacing;

		/// <summary>Half-pixel steps.</summary>
		public static double Weight(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v * 2) / 2, MinWeight, MaxWeight) : DefaultWeight;
	}

	/// <summary>Which way a hatch band runs from the edge it hangs on.</summary>
	public enum EdgeHatchDirection
	{
		/// <summary>Up from its bottom edge (above the bottom tiers).</summary>
		Up,
		/// <summary>Right from its left edge (a left-edge pane's map side).</summary>
		Right,
		/// <summary>Left from its right edge (ForeCast's map side).</summary>
		Left,
		/// <summary>Down from its top edge (under a pane header - the map frame's top side, 2026-11-20).</summary>
		Down,
	}

	/// <summary>
	/// THE MAP FRAME's corners (2026-11-20, the user's call: "the effect should always TURN with the corner"). Each side's
	/// band is cut at 45 deg where it meets the next side - a MITRE - so two bands meet on the diagonal instead of
	/// overlapping into a doubled square. Pure, so it's tested. Band coordinates as <see cref="HatchSegment"/>: the edge
	/// along y = 0, x in [0, length], y grows into the map; START = x 0, END = x length.
	/// </summary>
	public static class EdgeMitre
	{
		/// <summary>The band's outline as a trapezoid (edge first, then the far side): a mitred end steps in by the depth.</summary>
		public static (double X, double Y)[] Trapezoid(double length, double depth, bool mitreStart, bool mitreEnd) =>
			new[]
			{
				(0.0, 0.0),
				(length, 0.0),
				(mitreEnd ? Math.Max(0, length - depth) : length, depth),
				(mitreStart ? Math.Min(length, depth) : 0.0, depth),
			};

		/// <summary>The hatch lines kept inside the mitres (each segment clipped to x >= y at a mitred start and x <= length - y
		/// at a mitred end); a DOT (a segment shorter than 2 x <see cref="EdgeHatchGeometry.DotNudge"/>) is kept or dropped
		/// whole, never shortened.</summary>
		public static IReadOnlyList<HatchSegment> Clip(IReadOnlyList<HatchSegment> segments, double length, bool mitreStart, bool mitreEnd)
		{
			if (!mitreStart && !mitreEnd) { return segments; }
			var kept = new List<HatchSegment>(segments.Count);
			foreach (var s in segments)
			{
				bool dot = Math.Abs(s.X2 - s.X1) + Math.Abs(s.Y2 - s.Y1) < 2 * EdgeHatchGeometry.DotNudge;
				if (dot)
				{
					if ((!mitreStart || s.X1 >= s.Y1) && (!mitreEnd || s.X1 <= length - s.Y1)) { kept.Add(s); }
					continue;
				}
				double t0 = 0, t1 = 1;
				// Half-planes a, x + b, y + c >= 0: start x - y >= 0; end -x - y + length >= 0.
				if (mitreStart && !ClipTo(s, 1, -1, 0, ref t0, ref t1)) { continue; }
				if (mitreEnd && !ClipTo(s, -1, -1, length, ref t0, ref t1)) { continue; }
				double dx = s.X2 - s.X1, dy = s.Y2 - s.Y1;
				kept.Add(new HatchSegment(s.X1 + dx * t0, s.Y1 + dy * t0, s.X1 + dx * t1, s.Y1 + dy * t1));
			}
			return kept;
		}

		// Narrows [t0, t1] to the part of the segment where a, x + b, y + c >= 0; false = nothing left.
		private static bool ClipTo(HatchSegment s, double a, double b, double c, ref double t0, ref double t1)
		{
			double f0 = a * s.X1 + b * s.Y1 + c;
			double f1 = a * s.X2 + b * s.Y2 + c;
			if (f0 < 0 && f1 < 0) { return false; }
			if (f0 >= 0 && f1 >= 0) { return t1 > t0; }
			double t = f0 / (f0 - f1);
			if (f0 < 0) { t0 = Math.Max(t0, t); } else { t1 = Math.Min(t1, t); }
			return t1 > t0;
		}
	}

	/// <summary>One hatch line, in BAND coordinates: the edge runs along y = 0, x in [0, length]; y grows into the map.</summary>
	public readonly record struct HatchSegment(double X1, double Y1, double X2, double Y2);

	/// <summary>
	/// The hatch's lines (pure, so it's tested). Two families of 45 deg lines start every <c>spacing</c> along the edge and
	/// run into the band. THINNING = each line reaches a share of the depth by its index - 1 in 2 lines stops at 1/4, 1 in
	/// 4 at 1/2, 1 in 8 at 3/4, the rest run the full depth - so the crossing grid halves its density at each step and
	/// dissolves. Without thinning every line runs the full depth (the fade, if any, is the brush's). Everything is
	/// clipped to the band.
	/// </summary>
	public static class EdgeHatchGeometry
	{
		public static IReadOnlyList<HatchSegment> Build(double length, double depth, double spacing, bool thin)
		{
			var lines = new List<HatchSegment>();
			if (!(length > 0) || !(depth > 0) || !double.IsFinite(length) || !double.IsFinite(depth)) { return lines; }
			spacing = Math.Max(1, double.IsFinite(spacing) ? spacing : EdgeHatchSizes.DefaultSpacing);

			int first = -(int)Math.Ceiling(depth / spacing) - 1;
			int last = (int)Math.Ceiling(length / spacing) + 1;
			for (int k = first; k <= last; k++)
			{
				double x0 = k * spacing;
				double reach = (thin ? Reach(Math.Abs(k) + 1) : 1) * depth;
				foreach (var dir in new[] { 1, -1 })
				{
					// x(t) = x0 + dir, t, y(t) = t, t in [0, reach]; keep the part with x in [0, length].
					double lo = dir > 0 ? -x0 : x0 - length;
					double hi = dir > 0 ? length - x0 : x0;
					double t0 = Math.Max(0, lo), t1 = Math.Min(reach, hi);
					if (t1 <= t0) { continue; }
					lines.Add(new HatchSegment(x0 + dir * t0, t0, x0 + dir * t1, t1));
				}
			}
			return lines;
		}

		/// <summary>A dot is drawn as a stroke this long with ROUND caps (the dot's diameter = the stroke weight), so dots
		/// and lines share one Path, one brush set and one fade.</summary>
		public const double DotNudge = 0.01;

		// Ordered (Bayer 4x4) dither thresholds, /16: a cell keeps its dot while its threshold is below the local density.
		private static readonly int[,] Bayer = { { 0, 8, 2, 10 }, { 12, 4, 14, 6 }, { 3, 11, 1, 9 }, { 15, 7, 13, 5 } };

		/// <summary>
		/// The DOT-MATRIX pattern: a grid at <paramref name="pitch"/>, a dot at each cell centre. THINNING = an ordered
		/// (Bayer) dither against the density 1 - distance/depth, so dots drop out in a fixed scattered order and the
		/// field dissolves without banding; without it every dot stays (the fade, if any, is the brush's). Each dot is a
		/// <see cref="DotNudge"/>-long segment in band coordinates (edge along y = 0).
		/// </summary>
		public static IReadOnlyList<HatchSegment> BuildDots(double length, double depth, double pitch, bool thin)
		{
			var dots = new List<HatchSegment>();
			if (!(length > 0) || !(depth > 0) || !double.IsFinite(length) || !double.IsFinite(depth)) { return dots; }
			pitch = Math.Max(1, double.IsFinite(pitch) ? pitch : EdgeHatchSizes.DefaultSpacing);

			int rows = (int)Math.Floor(depth / pitch), cols = (int)Math.Floor(length / pitch);
			for (int j = 0; j < rows; j++)
			{
				double y = (j + 0.5) * pitch;
				double density = 1 - y / depth;
				for (int i = 0; i < cols; i++)
				{
					if (thin && Bayer[j % 4, i % 4] / 16.0 >= density) { continue; }
					double x = (i + 0.5) * pitch;
					dots.Add(new HatchSegment(x, y, Math.Min(length, x + DotNudge), y));
				}
			}
			return dots;
		}

		/// <summary>How far line <paramref name="i"/> (1-based) reaches, as a share of the depth.</summary>
		internal static double Reach(int i)
		{
			int zeros = 0;
			while (i > 0 && i % 2 == 0 && zeros < 3) { i /= 2; zeros++; }
			return (zeros + 1) / 4.0;
		}
	}
}
