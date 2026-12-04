using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2: one product's colour scale, assembled from the NWS tables as V1's radar-ramps.js assembles it
	/// (officialRamp): banded <see cref="Stops"/>, plus, for the 254-level tables, <see cref="Index"/>, the arithmetic
	/// that finds a value's band directly.
	/// </summary>
	public sealed record RadarRamp(string Id, string Label, string Unit, double Min, double Max,
		IReadOnlyList<RadarRampBand> Stops, RadarRampIndex? Index, bool Interpolate = false);

	/// <summary>A band of a ramp: the colour from <see cref="Value"/> up to the next band's value.</summary>
	public readonly record struct RadarRampBand(double Value, RadarColor Color);

	/// <summary>The 254-level tables' direct lookup: level = value * Scale + Offset; colours are levels 2 to 255.</summary>
	public sealed record RadarRampIndex(double Scale, double Offset, IReadOnlyList<RadarColor> Colors);

	public readonly record struct RadarColor(byte R, byte G, byte B)
	{
		public static RadarColor FromHex(string hex)
		{
			var h = hex.TrimStart('#');
			return new RadarColor(
				byte.Parse(h.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
				byte.Parse(h.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
				byte.Parse(h.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
		}
	}

	/// <summary>
	/// RADAR ENGINE V2: the radar colour scales, read at run time from the GENERATED Assets/Radar/radar-ramp-tables.js
	/// (its TABLES object is JSON; tools/make_radar_ramp_catalog.py writes it), so there is one source for every radar colour.
	/// The file sat in V1's map page until V1 was archived (2026-12-04); its JavaScript-module shape is kept from then.
	/// </summary>
	public static class RadarRamps
	{
		/// <summary>
		/// Which official variant each product draws with: copied from RAMP_STYLE in V1's radar-ramps.js (now in
		/// Archive/RadarEngineV1), because that choice was code there, not data. Spectrum width is V1's own design.
		/// </summary>
		public static IReadOnlyDictionary<string, string> Styles { get; } = new Dictionary<string, string>
		{
			["reflectivity"] = "bands16",
			["velocity"] = "levels256",
			["srv"] = "levels256",
			["cc"] = "levels256",
			["kdp"] = "levels256",
			["zdr"] = "levels256",
		};

		/// <summary>The lowest reflectivity drawn, in dBZ (radar.js MIN_DBZ).</summary>
		public const double MinReflectivity = 10;

		// radar-ramps.js LEVEL_EPS: one level-unit ULP of slack so a band's own value never floors into the band below.
		private const double LevelEpsilon = 1e-6;

		/// <summary>The ramps the file describes, by product id, plus its range-folded colour.</summary>
		public static (IReadOnlyDictionary<string, RadarRamp> Ramps, RadarColor RangeFolded) Read(string tablesJs)
		{
			ArgumentNullException.ThrowIfNull(tablesJs);
			var tables = JsonDocument.Parse(ObjectAfter(tablesJs, "export const TABLES"), new JsonDocumentOptions { AllowTrailingCommas = true });
			var folded = RadarColor.FromHex(StringAfter(tablesJs, "export const RANGE_FOLDED_HEX"));
			var ramps = new Dictionary<string, RadarRamp>();
			foreach (var (id, style) in Styles)
			{
				if (!tables.RootElement.TryGetProperty(id, out var table) || !table.TryGetProperty(style, out var variant)
					|| !variant.TryGetProperty("verified", out var verified) || !verified.GetBoolean())
					throw new FormatException($"The radar colour tables have no verified {style} table for {id}.");
				var label = table.GetProperty("label").GetString() ?? id;
				var unit = table.GetProperty("unit").GetString() ?? "";
				var min = table.GetProperty("min").GetDouble();
				var max = table.GetProperty("max").GetDouble();
				if (style == "bands16")
				{
					var stops = variant.GetProperty("stops").EnumerateArray()
						.Select(s => new RadarRampBand(s.GetProperty("v").GetDouble(), RadarColor.FromHex(s.GetProperty("color").GetString()!)))
						.ToList();
					ramps[id] = new RadarRamp(id, label, unit, min, max, stops, null);
				}
				else
				{
					var scale = variant.GetProperty("scale").GetDouble();
					var offset = variant.GetProperty("offset").GetDouble();
					var colors = variant.GetProperty("colors").EnumerateArray().Select(c => RadarColor.FromHex(c.GetString()!)).ToList();
					var stops = colors.Select((c, i) => new RadarRampBand((i + 2 - offset) / scale, c)).ToList();
					ramps[id] = new RadarRamp(id, label, unit, min, max, stops, new RadarRampIndex(scale, offset, colors));
				}
			}
			ramps[SpectrumWidth.Id] = SpectrumWidth;
			return (ramps, folded);
		}

		/// <summary>
		/// The legend table the page pushes once (map.js radarRamps): every ramp by id, as label, unit, range, smooth or
		/// banded, and its stops with [r, g, b] colours. Cutover phase 2 compares it with the page's.
		/// </summary>
		public static Dictionary<string, RadarRampInfo> Legend(IReadOnlyDictionary<string, RadarRamp> ramps) =>
			ramps.Values.ToDictionary(r => r.Id, r => new RadarRampInfo
			{
				Id = r.Id,
				Label = r.Label,
				Unit = r.Unit,
				Min = r.Min,
				Max = r.Max,
				Interpolate = r.Interpolate,
				Stops = r.Stops.Select(s => new RadarRampStop { V = s.Value, Color = [s.Color.R, s.Color.G, s.Color.B] }).ToList(),
			});

		/// <summary>The colour of <paramref name="value"/> under <paramref name="ramp"/> (radar-ramps.js rampColor): the band it falls in, clamped at the ends.</summary>
		public static RadarColor ColorAt(RadarRamp ramp, double value)
		{
			if (ramp.Index is { } index)
			{
				var i = (int)Math.Floor(value * index.Scale + index.Offset + LevelEpsilon) - 2;
				return index.Colors[Math.Clamp(i, 0, index.Colors.Count - 1)];
			}
			var stops = ramp.Stops;
			if (value <= stops[0].Value)
				return stops[0].Color;
			if (value >= stops[^1].Value)
				return stops[^1].Color;
			var band = 0;
			while (band + 1 < stops.Count && value >= stops[band + 1].Value)
				band++;
			if (!ramp.Interpolate)
				return stops[band].Color;
			// A smooth ramp: between the two stops, each channel truncated as radar-ramps.js does with "| 0".
			var lo = stops[band];
			var hi = stops[band + 1];
			var t = (value - lo.Value) / (hi.Value - lo.Value);
			return new RadarColor(
				(byte)(int)(lo.Color.R + (hi.Color.R - lo.Color.R) * t),
				(byte)(int)(lo.Color.G + (hi.Color.G - lo.Color.G) * t),
				(byte)(int)(lo.Color.B + (hi.Color.B - lo.Color.B) * t));
		}

		/// <summary>
		/// Spectrum width's ramp: V1's OWN design, copied from SPECTRUM_WIDTH_RAMP in V1's radar-ramps.js (archived), because the
		/// official table's mapping could not be verified (see the note there). Smooth, 0 to 14 m/s, clamped at the ends.
		/// </summary>
		public static RadarRamp SpectrumWidth { get; } = new("sw", "Spectrum Width", "m/s", 0, 14,
		[
			new(0, new RadarColor(0x20, 0x20, 0x30)),
			new(2, new RadarColor(0x00, 0x50, 0xb0)),
			new(4, new RadarColor(0x00, 0xb0, 0x90)),
			new(6, new RadarColor(0x60, 0xd0, 0x00)),
			new(8, new RadarColor(0xf0, 0xd0, 0x00)),
			new(10, new RadarColor(0xff, 0x80, 0x00)),
			new(12, new RadarColor(0xff, 0x10, 0x10)),
			new(14, new RadarColor(0xff, 0x40, 0xff)),
		], null, Interpolate: true);

		/// <summary>
		/// The 256-colour table for a moment's raw codes (value = (code - offset) / scale): code 0 (below threshold) and 1
		/// (range folded) are not drawn, nor any value under <paramref name="minValue"/>; every other code takes its value's
		/// colour. Opaque colours as (R, G, B, A).
		/// </summary>
		public static (byte R, byte G, byte B, byte A)[] Palette(RadarRamp ramp, double scale, double offset, double minValue = double.NegativeInfinity)
		{
			var palette = new (byte, byte, byte, byte)[256];
			for (var code = 2; code < 256; code++)
			{
				var value = (code - offset) / scale;
				if (value < minValue)
					continue;
				var c = ColorAt(ramp, value);
				palette[code] = (c.R, c.G, c.B, 255);
			}
			return palette;
		}

		// The {...} after a declaration, braces matched (none of the table's strings hold a brace).
		private static string ObjectAfter(string text, string declaration)
		{
			var at = text.IndexOf(declaration, StringComparison.Ordinal);
			var open = at < 0 ? -1 : text.IndexOf('{', at);
			if (open < 0)
				throw new FormatException($"The radar colour tables have no {declaration}.");
			var depth = 0;
			for (var i = open; i < text.Length; i++)
			{
				if (text[i] == '{')
					depth++;
				else if (text[i] == '}' && --depth == 0)
					return text[open..(i + 1)];
			}
			throw new FormatException($"The radar colour tables' {declaration} never closes.");
		}

		// The "..." after a declaration.
		private static string StringAfter(string text, string declaration)
		{
			var at = text.IndexOf(declaration, StringComparison.Ordinal);
			var open = at < 0 ? -1 : text.IndexOf('"', at);
			var close = open < 0 ? -1 : text.IndexOf('"', open + 1);
			if (close < 0)
				throw new FormatException($"The radar colour tables have no {declaration}.");
			return text[(open + 1)..close];
		}
	}
}
