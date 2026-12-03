using System;
using System.IO;

namespace Anvil.Services
{
	/// <summary>
	/// Decompresses ONE bzip2 stream held in memory: an NEXRAD Level II LDM record (each record is its own stream).
	/// Same output as SharpCompress's BZip2Stream for a single stream, including the block and stream CRC checks;
	/// anything malformed throws <see cref="InvalidDataException"/>.
	/// </summary>
	/// <remarks>
	/// WHY NOT BZip2Stream (startup freeze hunt, 2026-12-03): SharpCompress builds its decoder's tables fresh for every
	/// stream, about 5 MB per record, and the callers then copied the output out of a 1 MB MemoryStream. One 7.5 MB
	/// volume (73 records) allocated 589 MB to keep 61 MB, and set off 34 full garbage collections; a launch decodes
	/// about ten volumes, and those collections pause the UI thread too. This decoder keeps its tables PER THREAD and
	/// reuses them, so a record allocates only the array it returns.
	/// The format is bzip2's own (Julian Seward's reference decoder): Huffman-coded move-to-front symbols, an inverse
	/// Burrows-Wheeler transform, then the run-length step. Randomised blocks (written only by bzip2 before 0.9.5)
	/// are refused.
	/// </remarks>
	internal static class Bzip2Records
	{
		[ThreadStatic] private static Decoder? t_decoder;

		/// <summary>The decompressed bytes of the bzip2 stream at <paramref name="offset"/>, <paramref name="count"/> bytes long.</summary>
		public static byte[] Decompress(byte[] source, int offset, int count) =>
			(t_decoder ??= new Decoder()).Run(source, offset, count);

		private sealed class Decoder
		{
			private const int MaxGroups = 6;
			private const int MaxAlpha = 258;
			private const int MaxCodeLen = 23;
			private const int GroupSize = 50;

			// Reused from record to record: the block (up to 900k entries), the output, and the small tables.
			private int[] _tt = Array.Empty<int>();
			private byte[] _out = new byte[1 << 20];
			private int _outLen;
			private byte[] _selectors = new byte[18002];
			private readonly int[] _unzftab = new int[256];
			private readonly int[] _cftab = new int[257];
			private readonly byte[] _seqToUnseq = new byte[256];
			private readonly byte[] _mtf = new byte[256];
			private readonly byte[] _selectorMtf = new byte[MaxGroups];
			private readonly byte[] _len = new byte[MaxGroups * MaxAlpha];
			private readonly int[] _limit = new int[MaxGroups * MaxCodeLen];
			private readonly int[] _base = new int[MaxGroups * MaxCodeLen];
			private readonly int[] _perm = new int[MaxGroups * MaxAlpha];
			private readonly int[] _minLen = new int[MaxGroups];

			// The bit reader: most significant bit first.
			private byte[] _src = Array.Empty<byte>();
			private int _pos, _end;
			private ulong _bits;
			private int _bitCount;

			public byte[] Run(byte[] source, int offset, int count)
			{
				_src = source;
				_pos = offset;
				_end = offset + count;
				_bits = 0;
				_bitCount = 0;
				_outLen = 0;
				try
				{
					if (Bits(8) != 'B' || Bits(8) != 'Z' || Bits(8) != 'h') throw Bad("not a bzip2 stream");
					var level = (int)Bits(8) - '0';
					if (level is < 1 or > 9) throw Bad("bad block size");
					var maxBlock = level * 100000;
					if (_tt.Length < maxBlock) _tt = new int[maxBlock];

					uint combined = 0;
					while (true)
					{
						var magic = ((ulong)Bits(24) << 24) | Bits(24);
						if (magic == 0x177245385090UL)
						{
							if (Bits32() != combined) throw Bad("stream CRC mismatch");
							break;
						}
						if (magic != 0x314159265359UL) throw Bad("bad block magic");
						var stored = Bits32();
						var crc = DecodeBlock(maxBlock);
						if (crc != stored) throw Bad("block CRC mismatch");
						combined = ((combined << 1) | (combined >> 31)) ^ crc;
					}
					return _out.AsSpan(0, _outLen).ToArray();
				}
				finally
				{
					_src = Array.Empty<byte>(); // don't keep the caller's volume alive
				}
			}

			private static InvalidDataException Bad(string why) => new("bzip2: " + why);

			private uint Bits(int n)
			{
				while (_bitCount < n)
				{
					if (_pos >= _end) throw Bad("ran out of data");
					_bits = (_bits << 8) | _src[_pos++];
					_bitCount += 8;
				}
				_bitCount -= n;
				return (uint)(_bits >> _bitCount) & ((1u << n) - 1);
			}

			private uint Bits32() => (Bits(16) << 16) | Bits(16);

			/// <summary>One block, appended to the output; returns its CRC.</summary>
			private uint DecodeBlock(int maxBlock)
			{
				if (Bits(1) != 0) throw Bad("randomised blocks are not supported");
				var origPtr = (int)Bits(24);

				// Which byte values the block uses.
				var nInUse = 0;
				var inUse16 = Bits(16);
				for (var i = 0; i < 16; i++)
				{
					if ((inUse16 & (0x8000u >> i)) == 0) continue;
					var bits = Bits(16);
					for (var j = 0; j < 16; j++)
					{
						if ((bits & (0x8000u >> j)) != 0) _seqToUnseq[nInUse++] = (byte)(i * 16 + j);
					}
				}
				if (nInUse == 0) throw Bad("empty symbol map");
				var alphaSize = nInUse + 2;

				// The Huffman table chosen for each run of 50 symbols, move-to-front coded.
				var nGroups = (int)Bits(3);
				if (nGroups is < 2 or > MaxGroups) throw Bad("bad table count");
				var nSelectors = (int)Bits(15);
				if (nSelectors < 1) throw Bad("no selectors");
				if (_selectors.Length < nSelectors) _selectors = new byte[nSelectors];
				for (var g = 0; g < nGroups; g++) _selectorMtf[g] = (byte)g;
				for (var i = 0; i < nSelectors; i++)
				{
					var j = 0;
					while (Bits(1) == 1)
					{
						if (++j >= nGroups) throw Bad("bad selector");
					}
					var v = _selectorMtf[j];
					for (; j > 0; j--) _selectorMtf[j] = _selectorMtf[j - 1];
					_selectorMtf[0] = v;
					_selectors[i] = v;
				}

				// Each table's code lengths, delta coded, then its decode tables.
				for (var t = 0; t < nGroups; t++)
				{
					var curr = (int)Bits(5);
					for (var i = 0; i < alphaSize; i++)
					{
						while (true)
						{
							if (curr is < 1 or > 20) throw Bad("bad code length");
							if (Bits(1) == 0) break;
							curr += Bits(1) == 0 ? 1 : -1;
						}
						_len[t * MaxAlpha + i] = (byte)curr;
					}
					BuildTable(t, alphaSize);
				}

				// The symbols: runs of the front byte (RUNA / RUNB), or a move-to-front index; EOB ends the block.
				Array.Clear(_unzftab);
				for (var i = 0; i < 256; i++) _mtf[i] = (byte)i;
				var tt = _tt;
				var eob = nInUse + 1;
				var nblock = 0;
				var groupNo = -1;
				var groupPos = 0;
				var table = 0;
				var minLen = 0;

				int NextSymbol()
				{
					if (groupPos == 0)
					{
						if (++groupNo >= nSelectors) throw Bad("ran past the selectors");
						groupPos = GroupSize;
						table = _selectors[groupNo];
						if (table >= nGroups) throw Bad("bad selector");
						minLen = _minLen[table];
					}
					groupPos--;
					var zn = minLen;
					var zvec = (int)Bits(zn);
					while (zvec > _limit[table * MaxCodeLen + zn])
					{
						if (++zn > 20) throw Bad("bad Huffman code");
						zvec = (zvec << 1) | (int)Bits(1);
					}
					var index = zvec - _base[table * MaxCodeLen + zn];
					if (index is < 0 or >= MaxAlpha) throw Bad("bad Huffman code");
					return _perm[table * MaxAlpha + index];
				}

				var sym = NextSymbol();
				while (sym != eob)
				{
					if (sym <= 1)
					{
						var run = 0;
						var weight = 1;
						do
						{
							run += sym == 0 ? weight : 2 * weight;
							weight <<= 1;
							if (weight > 2 * 1024 * 1024) throw Bad("run too long");
							sym = NextSymbol();
						} while (sym <= 1);
						var uc = _seqToUnseq[_mtf[0]];
						if (nblock + run > maxBlock) throw Bad("block too long");
						_unzftab[uc] += run;
						tt.AsSpan(nblock, run).Fill(uc);
						nblock += run;
					}
					else
					{
						if (nblock >= maxBlock) throw Bad("block too long");
						var nn = sym - 1;
						var index = _mtf[nn];
						Array.Copy(_mtf, 0, _mtf, 1, nn);
						_mtf[0] = index;
						var uc = _seqToUnseq[index];
						_unzftab[uc]++;
						tt[nblock++] = uc;
						sym = NextSymbol();
					}
				}
				if (nblock == 0) return 0; // the CRC of no bytes
				if (origPtr < 0 || origPtr >= nblock) throw Bad("bad origin pointer");

				// Inverse Burrows-Wheeler: each entry keeps its byte in the low 8 bits and the next index above them.
				_cftab[0] = 0;
				for (var i = 1; i <= 256; i++) _cftab[i] = _cftab[i - 1] + _unzftab[i - 1];
				for (var i = 0; i < nblock; i++)
				{
					var uc = tt[i] & 0xff;
					tt[_cftab[uc]] |= i << 8;
					_cftab[uc]++;
				}

				// Walk it, undoing bzip2's first run-length step (four equal bytes, then a count of more), with the CRC.
				var crc = 0xFFFFFFFFu;
				var crcTable = CrcTable;
				var tPos = (int)((uint)tt[origPtr] >> 8);
				var last = -1;
				var same = 0;
				for (var k = 0; k < nblock; k++)
				{
					var entry = tt[tPos];
					var ch = (byte)entry;
					tPos = (int)((uint)entry >> 8);
					if (same == 4)
					{
						EnsureRoom(ch);
						for (var r = 0; r < ch; r++)
						{
							_out[_outLen++] = (byte)last;
							crc = (crc << 8) ^ crcTable[(crc >> 24) ^ (byte)last];
						}
						same = 0;
						continue;
					}
					if (ch == last) same++;
					else { same = 1; last = ch; }
					EnsureRoom(1);
					_out[_outLen++] = ch;
					crc = (crc << 8) ^ crcTable[(crc >> 24) ^ ch];
				}
				return ~crc;
			}

			private void EnsureRoom(int more)
			{
				if (_outLen + more <= _out.Length) return;
				Array.Resize(ref _out, Math.Max(_out.Length * 2, _outLen + more));
			}

			/// <summary>bzip2's canonical Huffman decode tables for table <paramref name="t"/> (hbCreateDecodeTables).</summary>
			private void BuildTable(int t, int alphaSize)
			{
				var lenAt = t * MaxAlpha;
				var tabAt = t * MaxCodeLen;
				int minLen = 32, maxLen = 0;
				for (var i = 0; i < alphaSize; i++)
				{
					int l = _len[lenAt + i];
					if (l > maxLen) maxLen = l;
					if (l < minLen) minLen = l;
				}
				_minLen[t] = minLen;

				var pp = 0;
				for (var l = minLen; l <= maxLen; l++)
				{
					for (var j = 0; j < alphaSize; j++)
					{
						if (_len[lenAt + j] == l) _perm[lenAt + pp++] = j;
					}
				}

				Array.Clear(_base, tabAt, MaxCodeLen);
				Array.Clear(_limit, tabAt, MaxCodeLen);
				for (var i = 0; i < alphaSize; i++)
				{
					var l = _len[lenAt + i] + 1;
					if (l < MaxCodeLen) _base[tabAt + l]++;
				}
				for (var i = 1; i < MaxCodeLen; i++) _base[tabAt + i] += _base[tabAt + i - 1];

				var vec = 0;
				for (var l = minLen; l <= maxLen; l++)
				{
					vec += _base[tabAt + l + 1] - _base[tabAt + l];
					_limit[tabAt + l] = vec - 1;
					vec <<= 1;
				}
				for (var l = minLen + 1; l <= maxLen; l++)
				{
					_base[tabAt + l] = ((_limit[tabAt + l - 1] + 1) << 1) - _base[tabAt + l];
				}
			}
		}

		/// <summary>bzip2's CRC-32: polynomial 0x04C11DB7, most significant bit first.</summary>
		private static readonly uint[] CrcTable = BuildCrcTable();

		private static uint[] BuildCrcTable()
		{
			var table = new uint[256];
			for (uint i = 0; i < 256; i++)
			{
				var c = i << 24;
				for (var k = 0; k < 8; k++) c = (c & 0x80000000u) != 0 ? (c << 1) ^ 0x04C11DB7u : c << 1;
				table[i] = c;
			}
			return table;
		}
	}
}
