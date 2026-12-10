using System;
using System.Collections.Generic;

namespace Anvil.Models
{
	/// <summary>
	/// The hatch scrubber's OWN look (Settings -> Radar Console). Defaults = the user's picks from the mock-up: accent,
	/// 5 px spacing, 1.0 px lines, 60%. Spacing and weight are measured on a 35 px band (<see cref="HatchScrubberStrip.ReferenceDepth"/>)
	/// and scaled to the strip.
	/// </summary>
	public static class HatchScrubberLook
	{
		/// <summary>The colour that means the ACCENT (the "A" chip).</summary>
		public const string Accent = "";

		public const double DefaultSpacing = 5, DefaultWeight = 1, DefaultOpacity = 60;
		public const double MinSpacing = 3, MaxSpacing = 12;
		public const double MinWeight = 0.5, MaxWeight = 2;
		public const double MinOpacity = 10, MaxOpacity = 100;

		/// <summary>The colour presets in picker order: hex ("" = accent) and a tooltip name.</summary>
		public static IReadOnlyList<(string Hex, string Name)> Presets { get; } = new[]
		{
			(Accent, "Accent (follows Windows)"),
			("#9CA3AF", "Grey"),
			("#FFFFFF", "White"),
			("#22D3EE", "Cyan"),
			("#FFD60A", "Yellow"),
			("#FF9F1A", "Orange"),
			("#FF4FD8", "Magenta"),
		};

		/// <summary>An upper-case <c>#RRGGBB</c>, or <see cref="Accent"/> for empty / unrecognized.</summary>
		public static string NormalizeColor(string? token) => ScopeColors.Normalize(token);

		/// <summary>The preset index of a colour; -1 for a custom colour.</summary>
		public static int IndexOf(string? token)
		{
			var hex = NormalizeColor(token);
			for (int i = 0; i < Presets.Count; i++)
			{
				if (Presets[i].Hex == hex) { return i; }
			}
			return -1;
		}

		public static string FromIndex(int index) => Presets[Math.Clamp(index, 0, Presets.Count - 1)].Hex;

		/// <summary>Whole pixels.</summary>
		public static double Spacing(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v), MinSpacing, MaxSpacing) : DefaultSpacing;

		/// <summary>Half-pixel steps.</summary>
		public static double Weight(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v * 2) / 2, MinWeight, MaxWeight) : DefaultWeight;

		/// <summary>Percent, whole steps.</summary>
		public static double Opacity(double v) => double.IsFinite(v) ? Math.Clamp(Math.Round(v), MinOpacity, MaxOpacity) : DefaultOpacity;
	}

	/// <summary>One hatch line, in BAND coordinates: the edge runs along y = 0, x in [0, length]; y grows away from it.</summary>
	public readonly record struct HatchSegment(double X1, double Y1, double X2, double Y2);

	/// <summary>
	/// The HATCH scrubber's lines (Primitives/HatchScrubber; pure, so it's tested). Two families of 45 deg lines start every
	/// <c>spacing</c> along the strip and run up into it. THINNING: each line reaches a share of the depth by its index -
	/// 1 in 2 lines stops at 1/4, 1 in 4 at 1/2, 1 in 8 at 3/4, the rest run the full depth - so the crossing grid halves
	/// its density at each step and dissolves. Spacing and weight are scaled by depth / <see cref="ReferenceDepth"/>.
	/// <para>PROGRESS: each line belongs to the frame its BASE point falls in (equal slots, the host's pointer rule) and
	/// reaches its share x that frame's fill (<c>RadarFrameSegment.Fill</c>, 1 only when lit) - a loading frame's lines
	/// grow out of the edge. The frame ON SCREEN's lines come back apart, so the scrubber draws them bolder.</para>
	/// </summary>
	public static class HatchScrubberStrip
	{
		/// <summary>The strip's height, px (the user's pick from the mock-up, 2026-11-01). The console's hit strip is 20;
		/// the lines bleed 4 px above it.</summary>
		public const double Depth = 24;

		/// <summary>The band depth the look's spacing and weight are measured on (the pattern's proportions at any height).</summary>
		public const double ReferenceDepth = 35;

		/// <summary>The current frame's lines are this much heavier (and drawn at full opacity).</summary>
		public const double CurrentWeight = 1.75;

		/// <summary>A spacing or weight from the look, scaled to a strip <paramref name="depth"/> deep.</summary>
		public static double Scaled(double value, double depth) => value * depth / ReferenceDepth;

		/// <summary>
		/// The strip's lines in band coordinates (edge along y = 0): <paramref name="fills"/> = each frame's fill, 0-1;
		/// <paramref name="current"/> = the frame on screen (-1 = none). <paramref name="spacing"/> is the look's, scaled here.
		/// </summary>
		public static (List<HatchSegment> Lines, List<HatchSegment> Current) Build(
			double length, double depth, double spacing, IReadOnlyList<double> fills, int current)
		{
			var lines = new List<HatchSegment>();
			var onScreen = new List<HatchSegment>();
			int count = fills.Count;
			if (count == 0 || !(length > 0) || !(depth > 0) || !double.IsFinite(length) || !double.IsFinite(depth)) { return (lines, onScreen); }
			double step = Math.Max(1, Scaled(double.IsFinite(spacing) ? spacing : HatchScrubberLook.DefaultSpacing, depth));
			double slot = length / count;

			int first = -(int)Math.Ceiling(depth / step) - 1;
			int last = (int)Math.Ceiling(length / step) + 1;
			for (int k = first; k <= last; k++)
			{
				double x0 = k * step;
				int frame = FrameOf(x0, slot, count);
				double fill = Math.Clamp(double.IsFinite(fills[frame]) ? fills[frame] : 0, 0, 1);
				double reach = Reach(Math.Abs(k) + 1) * depth * fill;
				if (!(reach > 0)) { continue; }
				var into = frame == current ? onScreen : lines;
				foreach (var dir in new[] { 1, -1 })
				{
					// x(t) = x0 + dir * t, y(t) = t, t in [0, reach]; keep the part with x in [0, length].
					double lo = dir > 0 ? -x0 : x0 - length;
					double hi = dir > 0 ? length - x0 : x0;
					double t0 = Math.Max(0, lo), t1 = Math.Min(reach, hi);
					if (t1 <= t0) { continue; }
					into.Add(new HatchSegment(x0 + dir * t0, t0, x0 + dir * t1, t1));
				}
			}
			return (lines, onScreen);
		}

		/// <summary>The frame a base point at <paramref name="x"/> belongs to: its equal slot, clamped (base points past
		/// either end belong to the end frames).</summary>
		public static int FrameOf(double x, double slot, int count) =>
			Math.Clamp((int)Math.Floor(x / slot), 0, count - 1);

		/// <summary>How far line <paramref name="i"/> (1-based) reaches, as a share of the depth.</summary>
		internal static double Reach(int i)
		{
			int zeros = 0;
			while (i > 0 && i % 2 == 0 && zeros < 3) { i /= 2; zeros++; }
			return (zeros + 1) / 4.0;
		}
	}
}
