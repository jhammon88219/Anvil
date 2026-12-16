using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2, Inspect (cutover phase 4): one product's VALUES on one frame, laid on the same polar grid its image is
	/// drawn on, so the value read under the pointer is the painted gate's. The port of radar-decode.js buildGrid: each value
	/// rounded to a whole number of 1 / <see cref="Scale"/> and kept as a 16-bit number (radar-decode.js GRID_NODATA marks
	/// a gate with none). Like V1's grid it is NOT thresholded: a gate drawn as nothing (reflectivity under 10 dBZ) still
	/// reads its value. Built only while Inspect is on (radar-decode.js wantGrid), as it costs two bytes a gate.
	/// </summary>
	public sealed class RadarInspectGrid
	{
		/// <summary>A gate with no value (radar-decode.js GRID_NODATA).</summary>
		public const short NoData = short.MinValue;

		private RadarInspectGrid(RadarPolarGrid grid, short[] values, double scale, double? nyquist)
		{
			Grid = grid;
			Values = values;
			Scale = scale;
			Nyquist = nyquist;
		}

		/// <summary>The polar grid, the same one the frame's image of this product is drawn on.</summary>
		public RadarPolarGrid Grid { get; }

		/// <summary>Row (azimuth bin) by row, <see cref="RadarPolarGrid.Gates"/> to a row: value x <see cref="Scale"/>, rounded.</summary>
		public short[] Values { get; }

		public double Scale { get; }

		/// <summary>Velocity only: the sweep's Nyquist velocity (m/s), for the readout's fold line; null for other products.</summary>
		public double? Nyquist { get; }

		/// <summary>
		/// Lays <paramref name="sweep"/>'s values on its polar grid, binned exactly as <see cref="RadarSweepImage.BinByIndex"/>
		/// bins its image. <paramref name="valueAt"/> gives a gate's value from its index in the sweep (NaN = none).
		/// </summary>
		public static RadarInspectGrid Build(RadarSweep sweep, double siteLatitude, double siteLongitude, Func<int, double> valueAt,
			double scale, double? nyquist = null)
		{
			ArgumentNullException.ThrowIfNull(sweep);
			ArgumentNullException.ThrowIfNull(valueAt);
			var step = RadarSweepImage.AzimuthStep(sweep.Azimuths);
			var rows = (int)Math.Round(360 / step);
			var origin = RadarSweepImage.AzimuthOrigin(sweep.Azimuths, step);
			var grid = new RadarPolarGrid(siteLatitude, siteLongitude, RadarBeam.DrawnElevation(sweep.ElevationAngle), rows, origin,
				sweep.Gates, sweep.FirstGateMeters, sweep.GateSpacingMeters);
			var values = new short[rows * sweep.Gates];
			Array.Fill(values, NoData);
			for (var radial = 0; radial < sweep.Radials; radial++)
			{
				var row = RadarSweepImage.BinOf(sweep.Azimuths[radial], origin, step, rows);
				var from = radial * sweep.Gates;
				var to = row * sweep.Gates;
				for (var gate = 0; gate < sweep.Gates; gate++)
					values[to + gate] = Quantize(valueAt(from + gate), scale);
			}
			return new RadarInspectGrid(grid, values, scale, nyquist);
		}

		// radar-decode.js buildGrid: Math.round(v * scale), kept off the no-data mark and inside 16 bits.
		private static short Quantize(double value, double scale)
		{
			if (!double.IsFinite(value)) return NoData;
			var q = Math.Floor(value * scale + 0.5); // JS Math.round: halves go up
			if (q <= NoData) return NoData + 1;
			if (q > short.MaxValue) return short.MaxValue;
			return (short)q;
		}

		/// <summary>The value at a map place, or null where the grid has none (no data, or outside the sweep).</summary>
		public double? ValueAt(double longitude, double latitude)
		{
			if (Grid.CellAt(longitude, latitude) is not { } cell) return null;
			var q = Values[cell.Row * Grid.Gates + cell.Gate];
			return q == NoData ? null : q / Scale;
		}

		/// <summary>The median Nyquist velocity of a sweep's radials, to 0.1 m/s (radar-decode.js velNyq), or null for none.</summary>
		public static double? MedianNyquist(RadarSweep sweep)
		{
			ArgumentNullException.ThrowIfNull(sweep);
			var finite = sweep.Nyquist.Where(n => double.IsFinite(n) && n > 0).OrderBy(n => n).ToList();
			if (finite.Count == 0) return null;
			var mid = finite.Count / 2;
			var median = finite.Count % 2 == 1 ? finite[mid] : (finite[mid - 1] + finite[mid]) / 2;
			return Math.Floor(median * 10 + 0.5) / 10;
		}
	}

	/// <summary>
	/// RADAR ENGINE V2, Inspect: how each product's reading is kept (radar-decode.js buildGrid's scale and digits per product)
	/// and written in the readout box (the user's look B, 2026-12-02: a colour swatch, a short product tag, the value, and on
	/// velocity the dealias fold line, radar-inspect.js fillTip / velocityFold).
	/// </summary>
	public static class RadarInspect
	{
		/// <summary>A product's grid scale (1 / its step), its digits, the readout's tag, and whether the unit follows the value.</summary>
		public sealed record ProductSpec(double Scale, int Digits, string Tag, bool ShowsUnit = true);

		private static readonly Dictionary<string, ProductSpec> Specs = new(StringComparer.Ordinal)
		{
			["reflectivity"] = new(10, 1, "REF"),
			["velocity"] = new(10, 1, "VEL"),
			["srv"] = new(10, 1, "SRV"),
			["sw"] = new(100, 1, "SW"),
			// The ramp's unit for CC is its own name (pHV): beside the tag it would say CC twice.
			["cc"] = new(1000, 2, "CC", ShowsUnit: false),
			["zdr"] = new(100, 2, "ZDR"),
			["kdp"] = new(100, 2, "KDP"),
		};

		/// <summary>The product's spec, or null for one Inspect does not read.</summary>
		public static ProductSpec? Spec(string productId) => Specs.GetValueOrDefault(productId);

		/// <summary>
		/// The value line. A speed (unit "m/s": velocity, SRV, spectrum width) reads in the Settings speed unit with the
		/// radar's native m/s in brackets ("-64 mph (-28.6 m/s)"), or just "-28.6 m/s" when m/s is the choice (radar-inspect.js
		/// formatSpeed); any other product its value to its digits, then its unit.
		/// </summary>
		public static string Main(string productId, double value, string unit, UnitSet units)
		{
			ArgumentNullException.ThrowIfNull(units);
			if (unit == "m/s")
			{
				var native = value.ToString("F1", CultureInfo.InvariantCulture) + " m/s";
				return units.Speed == "ms" ? native : UnitFormat.SpeedFromMs(value, units) + " (" + native + ")";
			}
			var spec = Spec(productId);
			var text = value.ToString("F" + (spec?.Digits ?? 1), CultureInfo.InvariantCulture);
			return spec is { ShowsUnit: false } || string.IsNullOrEmpty(unit) ? text : text + " " + unit;
		}

		/// <summary>
		/// Velocity's dealias line for a dealiased value: what the radar measured (the value less the whole 2 x Nyquist folds
		/// the dealias added), the Nyquist, and the fold count ("raw 24, Nyq 26, -1 fold"), as radar-inspect.js velocityFold.
		/// Null without a Nyquist.
		/// </summary>
		public static string? Fold(double dealiased, double? nyquist)
		{
			if (nyquist is not { } nyq || !(nyq > 0)) return null;
			var folds = (int)Math.Floor(dealiased / (2 * nyq) + 0.5);
			var raw = dealiased - folds * 2 * nyq;
			var label = folds == 0 ? "no fold" : (folds > 0 ? "+" : "") + folds + " fold" + (Math.Abs(folds) == 1 ? "" : "s");
			return "raw " + raw.ToString("F0", CultureInfo.InvariantCulture) + " · Nyq " + nyq.ToString("F0", CultureInfo.InvariantCulture) + " · " + label;
		}
	}
}
