using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2 (docs/radar-engine-v2-plan.md): one moment of one cut, as Level II stores it: per radial its
	/// azimuth and its raw gate codes. A code is the radar's own number (0 = below threshold, 1 = range folded, else
	/// value = (code - <see cref="Offset"/>) / <see cref="Scale"/>), so nothing is converted until a product needs it.
	/// </summary>
	/// <remarks>
	/// Read from the cached tilt files V1's Level2RadarService writes (a 24-byte AR2V header, then the volume's
	/// metadata in 2432-byte segments, then the cut's radials, all decompressed). V1 is not touched: V2 reads its
	/// output, as the page does.
	/// </remarks>
	public sealed class RadarSweep
	{
		internal RadarSweep(string moment, int elevationNumber, double elevationAngle, int gates, double firstGateMeters,
			double gateSpacingMeters, double scale, double offset, float[] azimuths, ushort[] codes)
		{
			Moment = moment;
			ElevationNumber = elevationNumber;
			ElevationAngle = elevationAngle;
			Gates = gates;
			FirstGateMeters = firstGateMeters;
			GateSpacingMeters = gateSpacingMeters;
			Scale = scale;
			Offset = offset;
			Azimuths = azimuths;
			Codes = codes;
		}

		/// <summary>The Level II moment name: "REF", "VEL", "SW", "ZDR", "PHI", "RHO" or "CFP".</summary>
		public string Moment { get; }

		/// <summary>The cut's elevation number in the volume (1 = the first cut).</summary>
		public int ElevationNumber { get; }

		/// <summary>The median elevation angle of the radials, in degrees.</summary>
		public double ElevationAngle { get; }

		/// <summary>Gates per radial (the longest radial; shorter ones are padded with code 0).</summary>
		public int Gates { get; }

		/// <summary>The range to the first gate's near edge, in metres, as V1 draws it (Level II's first-gate range).</summary>
		public double FirstGateMeters { get; }

		public double GateSpacingMeters { get; }

		public double Scale { get; }

		public double Offset { get; }

		/// <summary>Each radial's azimuth in degrees clockwise from north, in the order the radar sent them.</summary>
		public IReadOnlyList<float> Azimuths { get; }

		/// <summary>The raw codes, radial by radial, <see cref="Gates"/> to a radial.</summary>
		public ushort[] Codes { get; }

		public int Radials => Azimuths.Count;

		/// <summary>A code's value in the moment's units (dBZ, m/s, ...), or NaN for 0 (below threshold) and 1 (range folded).</summary>
		public double ValueOf(ushort code) => code < 2 ? double.NaN : (code - Offset) / Scale;

		/// <summary>How far the sweep reaches: the first gate plus all its gates, in metres.</summary>
		public double ReachMeters => FirstGateMeters + Gates * GateSpacingMeters;
	}

	/// <summary>RADAR ENGINE V2: reads moments out of a cached Level II tilt file (see <see cref="RadarSweep"/>).</summary>
	public static class RadarSweepReader
	{
		private const int FileHeaderSize = 24;
		private const int CtmSize = 12;
		private const int MessageHeaderSize = 16;
		private const int SegmentSize = 2432;

		/// <summary>
		/// The moment <paramref name="moment"/> from the file's LOWEST elevation number, the surveillance cut, which is where
		/// V1 reads reflectivity, CC and ZDR (radar-decode.js buildReflectivity / buildCorrelation / buildZdr). Null when no
		/// radial of that cut carries it (a legacy single-pol file has no CC or ZDR). Handles super-resolution Message 31
		/// radials and legacy Message 1 ones (reflectivity "REF", velocity "VEL", spectrum width "SW").
		/// </summary>
		public static RadarSweep? ReadLowestCut(ReadOnlySpan<byte> file, string moment)
		{
			var radials = ReadRadials(file, moment, out var lowestCut, out _);
			return Assemble(moment, radials.Where(r => r.ElevationNumber == lowestCut).ToList());
		}

		/// <summary>
		/// The moment <paramref name="moment"/> from the DOPPLER cut, the lowest elevation number carrying velocity, which is
		/// where V1 reads velocity and spectrum width (radar-decode.js findVelocityElevation). In a split-cut volume that is
		/// the companion cut above the surveillance one; in clear air it is the one combined cut. Null with no Doppler cut.
		/// </summary>
		public static RadarSweep? ReadDopplerCut(ReadOnlySpan<byte> file, string moment)
		{
			var radials = ReadRadials(file, moment, out _, out var dopplerCut);
			return dopplerCut is { } cut ? Assemble(moment, radials.Where(r => r.ElevationNumber == cut).ToList()) : null;
		}

		// One radial's moment, as found in the file.
		private sealed record Radial(int ElevationNumber, float Elevation, float Azimuth, double FirstGate, double Spacing,
			double Scale, double Offset, ushort[] Codes);

		// Every radial carrying the moment, plus the lowest elevation number of ANY radial (the surveillance cut) and the
		// lowest carrying velocity (the Doppler cut).
		private static List<Radial> ReadRadials(ReadOnlySpan<byte> file, string moment, out int lowestCut, out int? dopplerCut)
		{
			var found = new List<Radial>();
			lowestCut = int.MaxValue;
			dopplerCut = null;
			var pos = FileHeaderSize;
			while (pos + CtmSize + MessageHeaderSize <= file.Length)
			{
				var header = file.Slice(pos + CtmSize, MessageHeaderSize);
				var halfwords = BinaryPrimitives.ReadUInt16BigEndian(header);
				var type = header[3];
				var body = pos + CtmSize + MessageHeaderSize;
				if (type == 31)
				{
					var end = pos + CtmSize + halfwords * 2;
					if (halfwords * 2 < MessageHeaderSize + 32 || end > file.Length)
						break;
					var message = file[body..end];
					NoteCut(message[22], HasBlock(message, "VEL"), ref lowestCut, ref dopplerCut);
					if (ReadMessage31(message, moment) is { } radial)
						found.Add(radial);
					pos = end;
				}
				else
				{
					if (type == 1 && pos + SegmentSize <= file.Length)
					{
						var message = file[body..(pos + SegmentSize)];
						NoteCut(BinaryPrimitives.ReadUInt16BigEndian(message[16..]), BinaryPrimitives.ReadUInt16BigEndian(message[38..]) > 0,
							ref lowestCut, ref dopplerCut);
						if (ReadMessage1(message, moment) is { } radial)
							found.Add(radial);
					}
					pos += SegmentSize;
				}
			}
			return found;
		}

		private static void NoteCut(int elevationNumber, bool hasVelocity, ref int lowestCut, ref int? dopplerCut)
		{
			lowestCut = Math.Min(lowestCut, elevationNumber);
			if (hasVelocity && (dopplerCut is not { } cut || elevationNumber < cut))
				dopplerCut = elevationNumber;
		}

		// Whether a Message 31 radial has a data block for the moment.
		private static bool HasBlock(ReadOnlySpan<byte> m, string moment)
		{
			var blocks = BinaryPrimitives.ReadUInt16BigEndian(m[30..]);
			for (var b = 0; b < blocks && 32 + b * 4 + 4 <= m.Length; b++)
			{
				var pointer = (int)BinaryPrimitives.ReadUInt32BigEndian(m[(32 + b * 4)..]);
				if (pointer > 0 && pointer + 4 <= m.Length && m[pointer] == (byte)'D' && NameIs(m.Slice(pointer + 1, 3), moment))
					return true;
			}
			return false;
		}

		// Message 31 (ICD 2620002, Table XVII): the radial header, then data blocks reached by pointers from its start.
		private static Radial? ReadMessage31(ReadOnlySpan<byte> m, string moment)
		{
			if (m.Length < 32)
				return null;
			var azimuth = BinaryPrimitives.ReadSingleBigEndian(m[12..]);
			var elevationNumber = m[22];
			var elevation = BinaryPrimitives.ReadSingleBigEndian(m[24..]);
			var blocks = BinaryPrimitives.ReadUInt16BigEndian(m[30..]);
			for (var b = 0; b < blocks && 32 + b * 4 + 4 <= m.Length; b++)
			{
				var pointer = (int)BinaryPrimitives.ReadUInt32BigEndian(m[(32 + b * 4)..]);
				if (pointer <= 0 || pointer + 28 > m.Length || m[pointer] != (byte)'D' || !NameIs(m.Slice(pointer + 1, 3), moment))
					continue;
				var block = m[pointer..];
				var gates = BinaryPrimitives.ReadUInt16BigEndian(block[8..]);
				var firstGate = BinaryPrimitives.ReadInt16BigEndian(block[10..]);
				var spacing = BinaryPrimitives.ReadInt16BigEndian(block[12..]);
				var wordSize = block[19];
				var scale = BinaryPrimitives.ReadSingleBigEndian(block[20..]);
				var offset = BinaryPrimitives.ReadSingleBigEndian(block[24..]);
				var bytesPerGate = wordSize == 16 ? 2 : 1;
				if (scale == 0 || spacing <= 0 || 28 + gates * bytesPerGate > block.Length)
					return null;
				var codes = new ushort[gates];
				var data = block[28..];
				for (var g = 0; g < gates; g++)
					codes[g] = bytesPerGate == 2 ? BinaryPrimitives.ReadUInt16BigEndian(data[(g * 2)..]) : data[g];
				return new Radial(elevationNumber, elevation, azimuth, firstGate, spacing, scale, offset, codes);
			}
			return null;
		}

		// Legacy Message 1 (pre-2008 volumes): fixed fields, the moments reached by pointers from the start of the data
		// header. Angles are coded (value * 180 / 32768). Reflectivity is coded as Message 31's (scale 2, offset 66).
		// Velocity and spectrum width: offset 129 (V = code / 2 - 64.5 at 0.5 m/s, code - 129 at 1 m/s), as the ICD and the
		// ORPG source say (rpgc_inbuf_c.c, hci_basedata_functions.c). DELIBERATELY NOT V1: its vendored decoder uses 127,
		// 1 or 2 m/s too high (the user's call, 2026-12-01; docs/radar-engine-v2-plan.md).
		private static Radial? ReadMessage1(ReadOnlySpan<byte> m, string moment)
		{
			if (m.Length < 100)
				return null;
			var azimuth = (float)(BinaryPrimitives.ReadUInt16BigEndian(m[8..]) * 180.0 / 32768);
			var elevation = (float)(BinaryPrimitives.ReadUInt16BigEndian(m[14..]) * 180.0 / 32768);
			var elevationNumber = BinaryPrimitives.ReadUInt16BigEndian(m[16..]);
			var surveillanceFirst = BinaryPrimitives.ReadInt16BigEndian(m[18..]);
			var dopplerFirst = BinaryPrimitives.ReadInt16BigEndian(m[20..]);
			var surveillanceSpacing = BinaryPrimitives.ReadInt16BigEndian(m[22..]);
			var dopplerSpacing = BinaryPrimitives.ReadInt16BigEndian(m[24..]);
			var surveillanceGates = BinaryPrimitives.ReadUInt16BigEndian(m[26..]);
			var dopplerGates = BinaryPrimitives.ReadUInt16BigEndian(m[28..]);
			var resolution = BinaryPrimitives.ReadUInt16BigEndian(m[42..]);
			var (pointer, gates, first, spacing, scale, offset) = moment switch
			{
				"REF" => (BinaryPrimitives.ReadUInt16BigEndian(m[36..]), surveillanceGates, surveillanceFirst, surveillanceSpacing, 2.0, 66.0),
				"VEL" => (BinaryPrimitives.ReadUInt16BigEndian(m[38..]), dopplerGates, dopplerFirst, dopplerSpacing, resolution == 4 ? 1.0 : 2.0, 129.0),
				"SW" => (BinaryPrimitives.ReadUInt16BigEndian(m[40..]), dopplerGates, dopplerFirst, dopplerSpacing, 2.0, 129.0),
				_ => ((ushort)0, (ushort)0, (short)0, (short)0, 0.0, 0.0),
			};
			if (pointer == 0 || gates == 0 || spacing <= 0 || pointer + gates > m.Length)
				return null;
			var codes = new ushort[gates];
			for (var g = 0; g < gates; g++)
				codes[g] = m[pointer + g];
			return new Radial(elevationNumber, elevation, azimuth, first, spacing, scale, offset, codes);
		}

		private static bool NameIs(ReadOnlySpan<byte> name, string moment)
		{
			for (var i = 0; i < 3; i++)
			{
				var want = i < moment.Length ? (byte)moment[i] : (byte)' ';
				if (name[i] != want)
					return false;
			}
			return true;
		}

		private static RadarSweep? Assemble(string moment, List<Radial> radials)
		{
			if (radials.Count == 0)
				return null;
			var gates = radials.Max(r => r.Codes.Length);
			var codes = new ushort[radials.Count * gates];
			for (var i = 0; i < radials.Count; i++)
				radials[i].Codes.CopyTo(codes, i * gates);
			var first = radials[0];
			var angles = radials.Select(r => r.Elevation).OrderBy(a => a).ToList();
			return new RadarSweep(moment, first.ElevationNumber, angles[angles.Count / 2], gates, first.FirstGate,
				first.Spacing, first.Scale, first.Offset, radials.Select(r => r.Azimuth).ToArray(), codes);
		}
	}
}
