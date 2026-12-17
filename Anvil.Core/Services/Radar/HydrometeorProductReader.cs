using System;
using System.Buffers.Binary;
using Anvil.Models;

namespace Anvil.Services
{
	/// <summary>
	/// Reads NEXRAD Level III product 177 (mnemonic HHC, "Hybrid Hydrometeor Classification"): what the radar's own computer
	/// thinks each return is, taken from the lowest usable beam. Only the area of each class is kept. No I/O.
	/// </summary>
	/// <remarks>
	/// The file, as found in all 154 sites' files of 17 December 2026: a text header ending in CR CR LF, an 18 byte message
	/// header, a 102 byte product description, then the bzip2-compressed symbology block holding one digital radial array
	/// (packet 16): 360 radials of 920 bins, 0.25 km each, one class code per byte. Numbers are big-endian.
	/// </remarks>
	internal static class HydrometeorProductReader
	{
		private const int ProductCode = 177;
		private const int RadialPacket = 16;
		private const int BodyStart = 120; // message header + product description
		private const double BinKm = 0.25;

		// 99 km: where a half-degree beam is about 1.5 km above the radar.
		private const int LowBins = 396;

		/// <summary>The classes' areas, or null when the bytes are not a usable product 177.</summary>
		public static HydrometeorAreas? Read(byte[] file)
		{
			try
			{
				var message = file.AsSpan(TextHeaderLength(file));
				if (message.Length <= BodyStart || I16(message, 0) != ProductCode) return null;

				// Halfword 51 says whether the rest is bzip2; halfwords 55-56 are the symbology block's place, counted in
				// halfwords from the message's start as if nothing were compressed.
				var body = message[BodyStart..];
				if (I16(message, 100) == 1)
				{
					var packed = body.ToArray();
					body = Bzip2Records.Decompress(packed, 0, packed.Length);
				}
				var block = body[(BinaryPrimitives.ReadInt32BigEndian(message[108..]) * 2 - BodyStart)..];

				// Block header (10 bytes) and layer header (6), then the packet: code, first bin, bins, centre x and y, scale, radials.
				if (I16(block, 16) != RadialPacket) return null;
				var radials = I16(block, 28);
				return Sum(block[30..], radials);
			}
			catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or System.IO.InvalidDataException or OverflowException)
			{
				return null; // cut short or damaged
			}
		}

		private static HydrometeorAreas Sum(ReadOnlySpan<byte> data, int radials)
		{
			double biological = 0, precipitation = 0, lowFrozen = 0, lowLiquid = 0, lowHail = 0;
			for (var r = 0; r < radials; r++)
			{
				// Each radial: its byte count, start angle and width (tenths of a degree), then its bins.
				int bins = I16(data, 0);
				var perBin = I16(data, 4) / 10.0 * Math.PI / 180 * BinKm * BinKm;
				var codes = data.Slice(6, bins);
				for (var i = 0; i < bins; i++)
				{
					int code = codes[i];
					if (code == 0) continue;
					var area = (i + 0.5) * perBin;
					switch (code)
					{
						case 10: // biological
							biological += area;
							break;
						case 30 or 40 or 50: // ice crystals, dry snow, wet snow
							precipitation += area;
							if (i < LowBins) lowFrozen += area;
							break;
						case 60 or 70 or 80 or 90: // light to moderate rain, heavy rain, big drops, graupel
							precipitation += area;
							if (i < LowBins) lowLiquid += area;
							break;
						case 100 or 110 or 120: // hail, large hail, giant hail
							precipitation += area;
							if (i >= LowBins) break;
							lowLiquid += area;
							lowHail += area;
							break;
						// 20 ground clutter, 140 unknown, 150 range folded: nothing to look at.
					}
				}
				data = data[(6 + bins)..];
			}
			return new HydrometeorAreas(biological, precipitation, lowFrozen, lowLiquid, lowHail);
		}

		// Up to and with the last CR CR LF of the first 80 bytes; 0 without one.
		private static int TextHeaderLength(byte[] file)
		{
			var end = file.AsSpan(0, Math.Min(80, file.Length)).LastIndexOf("\r\r\n"u8);
			return end < 0 ? 0 : end + 3;
		}

		private static short I16(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt16BigEndian(bytes[at..]);
	}
}
