using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>Which cut of a tilt file a product is read from.</summary>
	public enum RadarCut
	{
		/// <summary>The lowest elevation number: reflectivity and the dual-pol moments.</summary>
		Surveillance,

		/// <summary>The lowest elevation number carrying velocity: velocity and spectrum width.</summary>
		Doppler,
	}

	/// <summary>
	/// RADAR ENGINE V2: a product drawn straight from one Level II moment (no dealiasing, no derivation), as V1's
	/// radar-decode.js builds it: its id (the products' shared ids, radar-products.js / RadarProductOptions), the moment,
	/// the cut, whether range-folded gates get the range-folded colour, and the lowest value drawn.
	/// </summary>
	public sealed record RadarProduct(string Id, string Moment, RadarCut Cut, bool DrawsRangeFolded, double MinValue = double.NegativeInfinity)
	{
		/// <summary>Velocity: the moment is dealiased first (<see cref="RadarVelocity"/>), so its values are not raw codes.</summary>
		public bool IsDealiased { get; init; }

		/// <summary>SRV: velocity minus the loop's storm motion (<see cref="RadarVelocity.StormRelative"/>); built only once it is known.</summary>
		public bool IsStormRelative { get; init; }

		/// <summary>KDP: derived from PhiDP (<see cref="RadarKdp"/>), so its values are not raw codes.</summary>
		public bool IsKdp { get; init; }

		/// <summary>The product's sweep from a cached tilt file, or null when the file has none.</summary>
		public RadarSweep? Read(byte[] file) => Read(RadarTilt.Parse(file));

		/// <summary>The product's sweep from a parsed tilt file, or null when the file has none.</summary>
		public RadarSweep? Read(RadarTilt tilt) => Cut == RadarCut.Surveillance
			? RadarSweepReader.ReadLowestCut(tilt, Moment)
			: RadarSweepReader.ReadDopplerCut(tilt, Moment);
	}

	/// <summary>
	/// How a product's raw codes become one-byte image codes, and the 256 colours those codes take. Code 0 is never drawn;
	/// code 1 is range folded (drawn in the range-folded colour only where the product shows it).
	/// </summary>
	/// <remarks>
	/// Two encodings, both giving exactly the colour V1's rampColor gives each gate:
	/// <list type="bullet">
	/// <item>A 254-level official table (CC, ZDR, ...): the image code IS the table's level for the gate's value
	/// (floor(value x scale + offset), radar-ramps.js's index arithmetic), so a 16-bit moment such as ZDR fits a byte and
	/// the palette is the table itself.</item>
	/// <item>A banded or smooth ramp (reflectivity, spectrum width) of an 8-bit moment: the image code is the raw code, and
	/// the palette is each code's value looked up in the ramp.</item>
	/// </list>
	/// </remarks>
	public sealed class RadarCodeTable
	{
		// radar-ramps.js LEVEL_EPS (see RadarRamps).
		private const double LevelEpsilon = 1e-6;

		private readonly RadarProduct _product;
		private readonly RadarRampIndex? _levels;
		private readonly double _scale;
		private readonly double _offset;

		private RadarCodeTable(RadarProduct product, RadarRampIndex? levels, double scale, double offset, (byte R, byte G, byte B, byte A)[] palette)
		{
			_product = product;
			_levels = levels;
			_scale = scale;
			_offset = offset;
			Palette = palette;
		}

		/// <summary>The colour of each image code.</summary>
		public (byte R, byte G, byte B, byte A)[] Palette { get; }

		/// <summary>The table for a product whose sweep is coded value = (code - <paramref name="offset"/>) / <paramref name="scale"/>.</summary>
		public static RadarCodeTable For(RadarProduct product, RadarRamp ramp, double scale, double offset, RadarColor rangeFolded)
		{
			ArgumentNullException.ThrowIfNull(product);
			ArgumentNullException.ThrowIfNull(ramp);
			var palette = ramp.Index is { } levels
				? LevelPalette(levels, product.MinValue)
				: RadarRamps.Palette(ramp, scale, offset, product.MinValue);
			palette[0] = default;
			palette[1] = product.DrawsRangeFolded ? (rangeFolded.R, rangeFolded.G, rangeFolded.B, (byte)255) : default;
			return new RadarCodeTable(product, ramp.Index, scale, offset, palette);
		}

		/// <summary>
		/// The image code for a VALUE (dealiased velocity, which can lie past the raw codes' range): 1 where range folded
		/// (V1 tests that first), 0 for none, else the 254-level table's level for it. Only for products with such a table.
		/// </summary>
		public byte EncodeValue(double value, bool rangeFolded)
		{
			if (rangeFolded)
				return 1;
			if (double.IsNaN(value) || value < _product.MinValue || _levels is not { } levels)
				return 0;
			return (byte)Math.Clamp((int)Math.Floor(value * levels.Scale + levels.Offset + LevelEpsilon), 2, levels.Colors.Count + 1);
		}

		/// <summary>The image code for a raw code.</summary>
		public byte Encode(ushort raw)
		{
			if (raw < 2)
				return (byte)raw;
			var value = (raw - _offset) / _scale;
			if (value < _product.MinValue)
				return 0;
			if (_levels is { } levels)
				return (byte)Math.Clamp((int)Math.Floor(value * levels.Scale + levels.Offset + LevelEpsilon), 2, levels.Colors.Count + 1);
			return (byte)Math.Min(raw, (ushort)255);
		}

		// The table's own levels: code L is colour L - 2 (levels 2 to 255), nothing under the lowest value drawn.
		private static (byte, byte, byte, byte)[] LevelPalette(RadarRampIndex levels, double minValue)
		{
			var palette = new (byte, byte, byte, byte)[256];
			for (var level = 2; level < 256 && level - 2 < levels.Colors.Count; level++)
			{
				if ((level - levels.Offset) / levels.Scale < minValue)
					continue;
				var c = levels.Colors[level - 2];
				palette[level] = (c.R, c.G, c.B, 255);
			}
			return palette;
		}
	}

	/// <summary>RADAR ENGINE V2: the products V2 draws so far (phase 2: the ones read straight from a moment).</summary>
	public static class RadarProducts
	{
		/// <summary>Reflectivity, 10 dBZ and up (radar.js MIN_DBZ), never range-folded purple (radar-ramps.js).</summary>
		public static RadarProduct Reflectivity { get; } = new("reflectivity", "REF", RadarCut.Surveillance, false, RadarRamps.MinReflectivity);

		/// <summary>Correlation coefficient: every reported gate, unmasked (radar-decode.js buildCorrelation).</summary>
		public static RadarProduct Correlation { get; } = new("cc", "RHO", RadarCut.Surveillance, false);

		/// <summary>Differential reflectivity: every reported gate, unmasked (buildZdr).</summary>
		public static RadarProduct DifferentialReflectivity { get; } = new("zdr", "ZDR", RadarCut.Surveillance, false);

		/// <summary>Spectrum width, from the Doppler cut, range-folded gates in the range-folded colour (buildSpectrumWidth).</summary>
		public static RadarProduct SpectrumWidth { get; } = new("sw", "SW", RadarCut.Doppler, true);

		/// <summary>Velocity, dealiased as V1 does it (RadarVelocity), range-folded gates in the range-folded colour (buildVelocity).</summary>
		public static RadarProduct Velocity { get; } = new("velocity", "VEL", RadarCut.Doppler, true) { IsDealiased = true };

		/// <summary>
		/// Storm-relative velocity: velocity minus the loop's storm motion (buildSrv), its own colour table ("srv"); never built
		/// before the motion is known (velocity stands in, radar.js srvMotionReady).
		/// </summary>
		public static RadarProduct StormRelativeVelocity { get; } = new("srv", "VEL", RadarCut.Doppler, true) { IsDealiased = true, IsStormRelative = true };

		/// <summary>Specific differential phase, derived from the surveillance cut's PhiDP as V1 does (buildKdp, RadarKdp).</summary>
		public static RadarProduct Kdp { get; } = new("kdp", "PHI", RadarCut.Surveillance, false) { IsKdp = true };

		public static IReadOnlyList<RadarProduct> All { get; } =
			[Reflectivity, Velocity, StormRelativeVelocity, Correlation, Kdp, DifferentialReflectivity, SpectrumWidth];

		/// <summary>The product with an id, or null for one V2 does not draw yet.</summary>
		public static RadarProduct? Find(string id) => All.FirstOrDefault(p => p.Id == id);
	}
}
