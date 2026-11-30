using System.Buffers.Binary;
using System.Text;

namespace NativeMaps.Tests.Fixtures
{
	/// <summary>
	/// A minimal protobuf and varint encoder for building test data. Written straight from the wire-format rules and
	/// kept apart from the decoders it feeds, so a misreading in one is less likely to be copied into the other.
	/// </summary>
	internal sealed class ProtobufWriter
	{
		private readonly List<byte> _bytes = new();

		public int Length => _bytes.Count;

		public byte[] ToArray() => _bytes.ToArray();

		public ProtobufWriter Varint(ulong value)
		{
			while (value >= 0x80)
			{
				_bytes.Add((byte)(value | 0x80));
				value >>= 7;
			}
			_bytes.Add((byte)value);
			return this;
		}

		public ProtobufWriter Tag(int field, int wireType) => Varint((ulong)((field << 3) | wireType));

		public ProtobufWriter VarintField(int field, ulong value) => Tag(field, 0).Varint(value);

		public ProtobufWriter SInt64Field(int field, long value) => VarintField(field, (ulong)((value << 1) ^ (value >> 63)));

		public ProtobufWriter Fixed32Field(int field, uint value)
		{
			Tag(field, 5);
			var bytes = new byte[4];
			BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
			_bytes.AddRange(bytes);
			return this;
		}

		public ProtobufWriter Fixed64Field(int field, ulong value)
		{
			Tag(field, 1);
			var bytes = new byte[8];
			BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
			_bytes.AddRange(bytes);
			return this;
		}

		public ProtobufWriter BytesField(int field, byte[] value)
		{
			Tag(field, 2);
			Varint((ulong)value.Length);
			_bytes.AddRange(value);
			return this;
		}

		public ProtobufWriter StringField(int field, string value) => BytesField(field, Encoding.UTF8.GetBytes(value));

		public ProtobufWriter PackedField(int field, IEnumerable<uint> values)
		{
			var inner = new ProtobufWriter();
			foreach (var value in values)
				inner.Varint(value);
			return BytesField(field, inner.ToArray());
		}

		public ProtobufWriter Raw(params byte[] bytes)
		{
			_bytes.AddRange(bytes);
			return this;
		}
	}
}
