using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace NativeMaps.Core.Mvt
{
	/// <summary>The protobuf wire types: how a field's value is laid out after its tag.</summary>
	internal enum WireType
	{
		Varint = 0,
		Fixed64 = 1,
		LengthDelimited = 2,
		StartGroup = 3,
		EndGroup = 4,
		Fixed32 = 5,
	}

	/// <summary>
	/// A small forward-only protobuf reader over a span of bytes. It allocates nothing except the strings it is asked
	/// to read.
	/// </summary>
	/// <remarks>
	/// A protobuf message is a list of fields. Each starts with a varint tag, (field number &lt;&lt; 3) | wire type, and
	/// the wire type says what follows: a varint, 4 or 8 raw bytes, or a varint length and that many bytes (strings,
	/// nested messages and packed lists). Unknown fields can always be skipped because the wire type says how long
	/// they are. This is a <c>ref struct</c> so it can hold a span; it lives on the stack and cannot be stored.
	/// </remarks>
	internal ref struct ProtobufReader
	{
		private readonly ReadOnlySpan<byte> _data;
		private int _position;

		public ProtobufReader(ReadOnlySpan<byte> data)
		{
			_data = data;
			_position = 0;
		}

		public readonly int Position => _position;

		public readonly bool IsAtEnd => _position >= _data.Length;

		/// <summary>Reads the next field's tag, or returns false at the end of the message.</summary>
		public bool TryReadTag(out int fieldNumber, out WireType wireType)
		{
			if (IsAtEnd)
			{
				fieldNumber = 0;
				wireType = default;
				return false;
			}
			var tag = ReadVarint();
			var field = tag >> 3;
			if (field == 0 || field > int.MaxValue)
				throw new InvalidDataException($"Invalid protobuf field number {field}.");
			fieldNumber = (int)field;
			wireType = (WireType)(tag & 7);
			return true;
		}

		public ulong ReadVarint()
		{
			ulong value = 0;
			for (var shift = 0; shift < 64; shift += 7)
			{
				if (_position >= _data.Length)
					throw new InvalidDataException("A protobuf number runs past the end of its message.");
				var b = _data[_position++];
				value |= (ulong)(b & 0x7F) << shift;
				if (b < 0x80)
					return value;
			}
			throw new InvalidDataException("A protobuf number is longer than 10 bytes.");
		}

		/// <summary>A uint32 field. Like every protobuf reader, keeps the low 32 bits of a longer value.</summary>
		public uint ReadUInt32() => (uint)ReadVarint();

		/// <summary>An int64 field: two's complement, so negative numbers take all 10 bytes.</summary>
		public long ReadInt64() => (long)ReadVarint();

		/// <summary>
		/// A sint64 field, stored "zigzag" so small negative numbers stay short: 0, -1, 1, -2, 2 are stored as 0, 1, 2, 3, 4.
		/// </summary>
		public long ReadSInt64()
		{
			var value = ReadVarint();
			return (long)(value >> 1) ^ -(long)(value & 1);
		}

		public bool ReadBool() => ReadVarint() != 0;

		public uint ReadFixed32()
		{
			var value = BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
			return value;
		}

		public ulong ReadFixed64()
		{
			var value = BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
			return value;
		}

		public float ReadFloat() => BitConverter.UInt32BitsToSingle(ReadFixed32());

		public double ReadDouble() => BitConverter.UInt64BitsToDouble(ReadFixed64());

		/// <summary>A length-delimited field's bytes.</summary>
		public ReadOnlySpan<byte> ReadLengthDelimited()
		{
			var (start, length) = ReadLengthDelimitedRange();
			return _data.Slice(start, length);
		}

		/// <summary>Where a length-delimited field's bytes sit in the span this reader was given.</summary>
		public (int Start, int Length) ReadLengthDelimitedRange()
		{
			var length = ReadVarint();
			if (length > (ulong)(_data.Length - _position))
				throw new InvalidDataException($"A protobuf field claims {length} bytes, but only {_data.Length - _position} remain.");
			var start = _position;
			_position += (int)length;
			return (start, (int)length);
		}

		public string ReadString() => Encoding.UTF8.GetString(ReadLengthDelimited());

		/// <summary>Skips a field whose number this reader does not care about.</summary>
		public void SkipField(WireType wireType)
		{
			switch (wireType)
			{
				case WireType.Varint:
					ReadVarint();
					break;
				case WireType.Fixed64:
					Take(8);
					break;
				case WireType.LengthDelimited:
					ReadLengthDelimitedRange();
					break;
				case WireType.Fixed32:
					Take(4);
					break;
				default:
					throw new InvalidDataException($"Protobuf wire type {(int)wireType} (a group, or unknown) is not supported.");
			}
		}

		private ReadOnlySpan<byte> Take(int count)
		{
			if (_data.Length - _position < count)
				throw new InvalidDataException("A protobuf field runs past the end of its message.");
			var slice = _data.Slice(_position, count);
			_position += count;
			return slice;
		}
	}
}
