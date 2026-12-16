using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2 (docs/radar-engine-v2-plan.md): one moment of one cut, as Level II stores it: per radial its
	/// azimuth, elevation, Nyquist and unambiguous range, and its raw gate codes. A code is the radar's own number (0 =
	/// below threshold, 1 = range folded, else value = (code - <see cref="Offset"/>) / <see cref="Scale"/>), so nothing is
	/// converted until a product needs it.
	/// </summary>
	/// <remarks>
	/// The radials are ALL the cut's radials in the order the radar sent them, as V1's decoder groups them (by elevation
	/// number, file order); one without the moment is a row with no data (<see cref="HasData"/> false, codes 0), as V1
	/// keeps a null there. Read from the cached tilt files V1's Level2RadarService writes (a 24-byte AR2V header, the
	/// volume's metadata in 2432-byte segments, then the cuts' radials, all decompressed). V1 is not touched.
	/// </remarks>
	public sealed class RadarSweep
	{
		internal RadarSweep(string moment, int elevationNumber, int gates, double firstGateMeters, double gateSpacingMeters,
			double scale, double offset, float[] azimuths, float[] elevations, bool[] hasData, double[] nyquist,
			double[] unambiguousRangeKm, ushort[] codes)
		{
			Moment = moment;
			ElevationNumber = elevationNumber;
			Gates = gates;
			FirstGateMeters = firstGateMeters;
			GateSpacingMeters = gateSpacingMeters;
			Scale = scale;
			Offset = offset;
			Azimuths = azimuths;
			Elevations = elevations;
			HasData = hasData;
			Nyquist = nyquist;
			UnambiguousRangeKm = unambiguousRangeKm;
			Codes = codes;
			var sorted = elevations.OrderBy(a => a).ToArray();
			ElevationAngle = sorted.Length == 0 ? double.NaN : sorted[sorted.Length / 2];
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

		/// <summary>The first gate's range in km, as V1's decoder holds it (metres / 1000).</summary>
		public double FirstGateKm => FirstGateMeters / 1e3;

		/// <summary>The gate spacing in km, as V1's decoder holds it.</summary>
		public double GateSpacingKm => GateSpacingMeters / 1e3;

		public double Scale { get; }

		public double Offset { get; }

		/// <summary>Each radial's azimuth in degrees clockwise from north, in the order the radar sent them.</summary>
		public IReadOnlyList<float> Azimuths { get; }

		/// <summary>Each radial's elevation angle, in degrees.</summary>
		public IReadOnlyList<float> Elevations { get; }

		/// <summary>Whether each radial carries the moment.</summary>
		public IReadOnlyList<bool> HasData { get; }

		/// <summary>Each radial's Nyquist velocity in m/s (NaN where it carries none).</summary>
		public IReadOnlyList<double> Nyquist { get; }

		/// <summary>Each radial's unambiguous range in km (NaN where it carries none).</summary>
		public IReadOnlyList<double> UnambiguousRangeKm { get; }

		/// <summary>The raw codes, radial by radial, <see cref="Gates"/> to a radial.</summary>
		public ushort[] Codes { get; }

		public int Radials => Azimuths.Count;

		/// <summary>A code's value in the moment's units (dBZ, m/s, ...), or NaN for 0 (below threshold) and 1 (range folded).</summary>
		public double ValueOf(ushort code) => code < 2 ? double.NaN : (code - Offset) / Scale;

		/// <summary>How far the sweep reaches: the first gate plus all its gates, in metres.</summary>
		public double ReachMeters => FirstGateMeters + Gates * GateSpacingMeters;
	}

	/// <summary>
	/// RADAR ENGINE V2: a cached tilt file parsed once: every radial's header and where its data blocks are, so any cut and
	/// moment can be taken from it without walking the file again.
	/// </summary>
	public sealed class RadarTilt
	{
		private const int FileHeaderSize = 24;
		private const int CtmSize = 12;
		private const int MessageHeaderSize = 16;
		private const int SegmentSize = 2432;

		private readonly byte[] _file;
		private readonly List<Radial> _radials;

		// One radial: its header fields and where its message body is in the file.
		private sealed record Radial(int Type, int Body, int Length, int ElevationNumber, float Elevation, float Azimuth,
			double Nyquist, double UnambiguousKm, bool HasVelocity);

		private RadarTilt(byte[] file, List<Radial> radials)
		{
			_file = file;
			_radials = radials;
			ElevationNumbers = radials.Select(r => r.ElevationNumber).Distinct().OrderBy(n => n).ToList();
			DopplerCut = radials.Where(r => r.HasVelocity).Select(r => (int?)r.ElevationNumber).Min();
		}

		/// <summary>The elevation numbers the file holds radials for, lowest first (V1's listElevations).</summary>
		public IReadOnlyList<int> ElevationNumbers { get; }

		/// <summary>The lowest elevation number: where reflectivity, CC and ZDR are read (V1's buildReflectivity).</summary>
		public int? SurveillanceCut => ElevationNumbers.Count > 0 ? ElevationNumbers[0] : null;

		/// <summary>The lowest elevation number carrying velocity: where velocity and width are read (findVelocityElevation).</summary>
		public int? DopplerCut { get; }

		public static RadarTilt Parse(byte[] file)
		{
			ArgumentNullException.ThrowIfNull(file);
			var radials = new List<Radial>();
			var pos = FileHeaderSize;
			while (pos + CtmSize + MessageHeaderSize <= file.Length)
			{
				var header = file.AsSpan(pos + CtmSize, MessageHeaderSize);
				var halfwords = BinaryPrimitives.ReadUInt16BigEndian(header);
				var type = header[3];
				var body = pos + CtmSize + MessageHeaderSize;
				if (type == 31)
				{
					var end = pos + CtmSize + halfwords * 2;
					if (halfwords * 2 < MessageHeaderSize + 32 || end > file.Length)
						break;
					radials.Add(Message31(file, body, end - body));
					pos = end;
				}
				else
				{
					if (type == 1 && pos + SegmentSize <= file.Length)
						radials.Add(Message1(file, body, pos + SegmentSize - body));
					pos += SegmentSize;
				}
			}
			return new RadarTilt(file, radials);
		}

		/// <summary>
		/// The moment <paramref name="moment"/> on cut <paramref name="elevationNumber"/>: every radial of the cut, those
		/// without the moment as rows with no data. Null when no radial of the cut carries it.
		/// </summary>
		public RadarSweep? Sweep(int elevationNumber, string moment)
		{
			var cut = _radials.Where(r => r.ElevationNumber == elevationNumber).ToList();
			var blocks = cut.Select(r => MomentOf(r, moment)).ToList();
			var first = blocks.FirstOrDefault(b => b is not null);
			if (first is null)
				return null;
			var gates = blocks.Max(b => b?.Codes.Length ?? 0);
			var codes = new ushort[cut.Count * gates];
			for (var i = 0; i < cut.Count; i++)
				blocks[i]?.Codes.CopyTo(codes, i * gates);
			return new RadarSweep(moment, elevationNumber, gates, first.FirstGate, first.Spacing, first.Scale, first.Offset,
				cut.Select(r => r.Azimuth).ToArray(), cut.Select(r => r.Elevation).ToArray(),
				blocks.Select(b => b is not null).ToArray(), cut.Select(r => r.Nyquist).ToArray(),
				cut.Select(r => r.UnambiguousKm).ToArray(), codes);
		}

		/// <summary>
		/// How far <paramref name="moment"/> reaches along the beam on cut <paramref name="elevationNumber"/>, in metres: the furthest
		/// radial's first gate plus its gates (radar-decode.js sweepReachMeters). 0 when no radial of the cut carries it.
		/// </summary>
		public double ReachMeters(int elevationNumber, string moment)
		{
			var best = 0.0;
			foreach (var radial in _radials)
			{
				if (radial.ElevationNumber == elevationNumber && MomentOf(radial, moment) is { } m)
					best = Math.Max(best, m.FirstGate + m.Codes.Length * m.Spacing);
			}
			return best;
		}

		/// <summary>
		/// Where the range rings go for this file (radar-decode.js reach): reflectivity's reach on the surveillance cut and
		/// velocity's on the Doppler cut, in metres along the GROUND (so a ring meets the edge of the painted gates); 0 for none.
		/// </summary>
		public (double Reflectivity, double Velocity) Reach() =>
			(SurveillanceCut is { } s ? GroundReach(s, "REF") : 0, DopplerCut is { } d ? GroundReach(d, "VEL") : 0);

		// The elevation is the one the cut's sweep is drawn at (RadarSweep.ElevationAngle: the middle of its radials').
		private double GroundReach(int elevationNumber, string moment)
		{
			var elevations = _radials.Where(r => r.ElevationNumber == elevationNumber).Select(r => r.Elevation).Order().ToList();
			return RadarBeam.GroundMeters(ReachMeters(elevationNumber, moment),
				RadarBeam.DrawnElevation(elevations.Count == 0 ? double.NaN : elevations[elevations.Count / 2]));
		}

		// A radial's moment: its geometry, coding and codes, or null when it does not carry it.
		private sealed record Moment(double FirstGate, double Spacing, double Scale, double Offset, ushort[] Codes);

		private Moment? MomentOf(Radial radial, string moment) => radial.Type == 31
			? Message31Moment(_file.AsSpan(radial.Body, radial.Length), moment)
			: Message1Moment(_file.AsSpan(radial.Body, radial.Length), moment);

		// Message 31 (ICD 2620002, Table XVII): the radial header, then blocks reached by pointers from its start. The RAD
		// block carries the unambiguous range (0.1 km) and the Nyquist velocity (0.01 m/s), as V1's decoder reads them.
		private static Radial Message31(byte[] file, int body, int length)
		{
			var m = file.AsSpan(body, length);
			var azimuth = BinaryPrimitives.ReadSingleBigEndian(m[12..]);
			var elevationNumber = m[22];
			var elevation = BinaryPrimitives.ReadSingleBigEndian(m[24..]);
			double nyquist = double.NaN, unambiguous = double.NaN;
			var hasVelocity = false;
			var blocks = BinaryPrimitives.ReadUInt16BigEndian(m[30..]);
			for (var b = 0; b < blocks && 32 + b * 4 + 4 <= m.Length; b++)
			{
				var pointer = (int)BinaryPrimitives.ReadUInt32BigEndian(m[(32 + b * 4)..]);
				if (pointer <= 0 || pointer + 4 > m.Length)
					continue;
				var name = m.Slice(pointer + 1, 3);
				if (m[pointer] == (byte)'R' && NameIs(name, "RAD") && pointer + 18 <= m.Length)
				{
					unambiguous = BinaryPrimitives.ReadUInt16BigEndian(m[(pointer + 6)..]) / 10.0;
					nyquist = NyquistMs(BinaryPrimitives.ReadUInt16BigEndian(m[(pointer + 16)..]));
				}
				else if (m[pointer] == (byte)'D' && NameIs(name, "VEL"))
				{
					hasVelocity = true;
				}
			}
			return new Radial(31, body, length, elevationNumber, elevation, azimuth, nyquist, unambiguous, hasVelocity);
		}

		// V1's nyquistForRadial: a value above 1, in cm/s when above 100 (Message 31's RAD block).
		private static double NyquistMs(double value) => !(value > 1) ? double.NaN : value > 100 ? value / 100 : value;

		private static Moment? Message31Moment(ReadOnlySpan<byte> m, string moment)
		{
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
				return new Moment(firstGate, spacing, scale, offset, codes);
			}
			return null;
		}

		// Legacy Message 1 (pre-2008 volumes): fixed fields, the moments reached by pointers from the start of the data
		// header. Angles are coded (value * 180 / 32768); the unambiguous range is in 0.1 km and the Nyquist in 0.01 m/s.
		private static Radial Message1(byte[] file, int body, int length)
		{
			var m = file.AsSpan(body, length);
			var azimuth = (float)(BinaryPrimitives.ReadUInt16BigEndian(m[8..]) * 180.0 / 32768);
			var elevation = (float)(BinaryPrimitives.ReadUInt16BigEndian(m[14..]) * 180.0 / 32768);
			var elevationNumber = BinaryPrimitives.ReadUInt16BigEndian(m[16..]);
			var unambiguous = BinaryPrimitives.ReadUInt16BigEndian(m[6..]) / 10.0;
			var nyquist = NyquistMs(BinaryPrimitives.ReadUInt16BigEndian(m[60..]) / 100.0);
			var hasVelocity = BinaryPrimitives.ReadUInt16BigEndian(m[38..]) > 0;
			return new Radial(1, body, length, elevationNumber, elevation, azimuth, nyquist, unambiguous, hasVelocity);
		}

		// Reflectivity is coded as Message 31's (scale 2, offset 66). Velocity and spectrum width: offset 129 (V = code / 2
		// - 64.5 at 0.5 m/s, code - 129 at 1 m/s), as the ICD says. DELIBERATELY NOT V1: its vendored decoder uses 127,
		// 1 or 2 m/s too high (the user's call, 2026-12-01; docs/radar-engine-v2-plan.md).
		private static Moment? Message1Moment(ReadOnlySpan<byte> m, string moment)
		{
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
			return new Moment(first, spacing, scale, offset, codes);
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
	}

	/// <summary>RADAR ENGINE V2: reads one moment out of a cached Level II tilt file (see <see cref="RadarTilt"/>).</summary>
	public static class RadarSweepReader
	{
		/// <summary>
		/// The moment from the file's LOWEST elevation number, the surveillance cut, which is where V1 reads reflectivity, CC
		/// and ZDR (radar-decode.js buildReflectivity / buildCorrelation / buildZdr). Null when no radial of that cut carries
		/// it (a legacy single-pol file has no CC or ZDR).
		/// </summary>
		public static RadarSweep? ReadLowestCut(byte[] file, string moment) => ReadLowestCut(RadarTilt.Parse(file), moment);

		public static RadarSweep? ReadLowestCut(RadarTilt tilt, string moment) =>
			tilt.SurveillanceCut is { } cut ? tilt.Sweep(cut, moment) : null;

		/// <summary>
		/// The moment from the DOPPLER cut, the lowest elevation number carrying velocity, which is where V1 reads velocity
		/// and spectrum width (findVelocityElevation). In a split-cut volume that is the companion cut above the surveillance
		/// one; in clear air it is the one combined cut. Null with no Doppler cut.
		/// </summary>
		public static RadarSweep? ReadDopplerCut(byte[] file, string moment) => ReadDopplerCut(RadarTilt.Parse(file), moment);

		public static RadarSweep? ReadDopplerCut(RadarTilt tilt, string moment) =>
			tilt.DopplerCut is { } cut ? tilt.Sweep(cut, moment) : null;
	}
}
