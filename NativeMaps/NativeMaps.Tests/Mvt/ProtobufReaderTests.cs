using NativeMaps.Core.Mvt;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Mvt
{
	public class ProtobufReaderTests
	{
		[Theory]
		[InlineData(new byte[] { 0x00 }, 0UL)]
		[InlineData(new byte[] { 0x7F }, 127UL)]
		[InlineData(new byte[] { 0xAC, 0x02 }, 300UL)]
		[InlineData(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 }, ulong.MaxValue)]
		public void ReadsVarints(byte[] data, ulong expected)
		{
			var reader = new ProtobufReader(data);

			Assert.Equal(expected, reader.ReadVarint());
			Assert.True(reader.IsAtEnd);
		}

		[Theory]
		[InlineData(new byte[] { 0x80 })]
		[InlineData(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01 })]
		public void RejectsBrokenVarints(byte[] data)
		{
			Assert.Throws<InvalidDataException>(() => new ProtobufReader(data).ReadVarint());
		}

		[Theory]
		[InlineData(0L)]
		[InlineData(-1L)]
		[InlineData(1L)]
		[InlineData(-2L)]
		[InlineData(long.MaxValue)]
		[InlineData(long.MinValue)]
		public void ReadsZigZagSInt64(long value)
		{
			var data = new ProtobufWriter().SInt64Field(1, value).ToArray();
			var reader = new ProtobufReader(data);

			Assert.True(reader.TryReadTag(out var field, out var wireType));
			Assert.Equal((1, WireType.Varint), (field, wireType));
			Assert.Equal(value, reader.ReadSInt64());
		}

		[Fact]
		public void ReadsEveryWireType_AndSkipsEachOne()
		{
			var data = new ProtobufWriter()
				.VarintField(1, 150)
				.Fixed32Field(2, BitConverter.SingleToUInt32Bits(1.5f))
				.Fixed64Field(3, BitConverter.DoubleToUInt64Bits(-2.25))
				.StringField(4, "héllo")
				.VarintField(5, 7)
				.ToArray();

			var reader = new ProtobufReader(data);
			Assert.True(reader.TryReadTag(out var f1, out _));
			Assert.Equal(1, f1);
			Assert.Equal(150UL, reader.ReadVarint());
			Assert.True(reader.TryReadTag(out _, out var w2));
			Assert.Equal(WireType.Fixed32, w2);
			Assert.Equal(1.5f, reader.ReadFloat());
			Assert.True(reader.TryReadTag(out _, out var w3));
			Assert.Equal(WireType.Fixed64, w3);
			Assert.Equal(-2.25, reader.ReadDouble());
			Assert.True(reader.TryReadTag(out _, out var w4));
			Assert.Equal(WireType.LengthDelimited, w4);
			Assert.Equal("héllo", reader.ReadString());
			Assert.True(reader.TryReadTag(out _, out _));
			Assert.Equal(7UL, reader.ReadVarint());
			Assert.False(reader.TryReadTag(out _, out _));

			var skipper = new ProtobufReader(data);
			var fields = new List<int>();
			while (skipper.TryReadTag(out var field, out var wireType))
			{
				fields.Add(field);
				skipper.SkipField(wireType);
			}
			Assert.Equal(new[] { 1, 2, 3, 4, 5 }, fields);
		}

		[Fact]
		public void RejectsALengthPastTheEnd()
		{
			byte[] data = [0x0A, 0x05, 0x41, 0x42];

			var reader = new ProtobufReader(data);
			reader.TryReadTag(out _, out _);
			try
			{
				reader.ReadLengthDelimited();
				Assert.Fail("Expected InvalidDataException.");
			}
			catch (InvalidDataException)
			{
			}
		}

		[Theory]
		[InlineData(new byte[] { 0x0B })] // field 1, start group
		[InlineData(new byte[] { 0x0E })] // field 1, wire type 6
		public void RejectsGroupsAndUnknownWireTypes(byte[] data)
		{
			Assert.Throws<InvalidDataException>(() =>
			{
				var reader = new ProtobufReader(data);
				reader.TryReadTag(out _, out var wireType);
				reader.SkipField(wireType);
			});
		}

		[Fact]
		public void RejectsFieldNumberZero()
		{
			Assert.Throws<InvalidDataException>(() => new ProtobufReader([0x00]).TryReadTag(out _, out _));
		}

		[Fact]
		public void RejectsAFixedFieldPastTheEnd()
		{
			Assert.Throws<InvalidDataException>(() =>
			{
				var reader = new ProtobufReader([0x0D, 0x01, 0x02]);
				reader.TryReadTag(out _, out _);
				reader.ReadFixed32();
			});
		}
	}
}
