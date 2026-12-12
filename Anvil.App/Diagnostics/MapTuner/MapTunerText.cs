using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using NativeMaps.Core.Styles;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// How the Debug-only Map Tuner writes every kind of style value as text (for the overrides file and the editors) and
	/// reads it back. All numbers are invariant culture.
	/// </summary>
	/// <remarks>
	/// Forms: a colour is #RRGGBBAA; "none" is an optional colour switched off; a zoom value is either one number (a
	/// constant) or "base|zoom:value,zoom:value"; a bool is true or false; an enum is its name; an offset is "x, y";
	/// dashes are "4, 3" (empty for a solid line).
	/// </remarks>
	internal static class MapTunerText
	{
		public const string None = "none";

		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

		public static string Number(double value) => Math.Round(value, 3).ToString("0.###", Inv);

		public static bool TryNumber(string text, out double value) =>
			double.TryParse(text.Trim(), NumberStyles.Float, Inv, out value) && double.IsFinite(value);

		public static string Color(ColorRgba c) =>
			$"#{Channel(c.R):X2}{Channel(c.G):X2}{Channel(c.B):X2}{Channel(c.A):X2}";

		private static int Channel(float v) => (int)Math.Round(Math.Clamp(v, 0f, 1f) * 255);

		public static bool TryColor(string text, out ColorRgba color)
		{
			color = default;
			var t = text.Trim();
			if (!t.StartsWith('#')) t = "#" + t;
			if (t.Length is not (4 or 7 or 9)) return false;
			// Checked first so a font name or a number asked "is this a colour?" doesn't throw and catch every time.
			for (var i = 1; i < t.Length; i++)
				if (!Uri.IsHexDigit(t[i])) return false;
			try
			{
				color = ColorRgba.FromHex(t);
				return true;
			}
			catch (FormatException)
			{
				return false;
			}
		}

		public static string Zoom(ZoomValue value) => value.IsConstant
			? Number(value.Stops[0].Value)
			: Number(value.Base) + "|" + string.Join(",", value.Stops.Select(s => Number(s.Zoom) + ":" + Number(s.Value)));

		public static bool TryZoom(string text, out ZoomValue value)
		{
			value = ZoomValue.Constant(0);
			var t = text.Trim();
			if (!t.Contains('|'))
			{
				if (!TryNumber(t, out var constant)) return false;
				value = ZoomValue.Constant(constant);
				return true;
			}
			var parts = t.Split('|');
			if (parts.Length != 2 || !TryNumber(parts[0], out var b) || !(b > 0)) return false;
			var stops = new List<(double, double)>();
			foreach (var pair in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
			{
				var zv = pair.Split(':');
				if (zv.Length != 2 || !TryNumber(zv[0], out var z) || !TryNumber(zv[1], out var v)) return false;
				stops.Add((z, v));
			}
			if (stops.Count == 0) return false;
			try
			{
				value = ZoomValue.Exponential(b, stops.ToArray());
				return true;
			}
			catch (ArgumentException)
			{
				return false; // zooms not increasing
			}
		}

		public static string Offset(Vector2 v) => Number(v.X) + ", " + Number(v.Y);

		public static bool TryOffset(string text, out Vector2 value)
		{
			value = default;
			var parts = text.Split(',');
			if (parts.Length != 2 || !TryNumber(parts[0], out var x) || !TryNumber(parts[1], out var y)) return false;
			value = new Vector2((float)x, (float)y);
			return true;
		}

		public static string Dashes(IReadOnlyList<float>? dashes) =>
			dashes is null ? "" : string.Join(", ", dashes.Select(d => Number(d)));

		public static bool TryDashes(string text, out IReadOnlyList<float>? value)
		{
			value = null;
			if (string.IsNullOrWhiteSpace(text)) return true;
			var list = new List<float>();
			foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
			{
				if (!TryNumber(part, out var d) || d < 0) return false;
				list.Add((float)d);
			}
			if (list.Count is 0 or > 4) return false;
			value = list;
			return true;
		}
	}
}
