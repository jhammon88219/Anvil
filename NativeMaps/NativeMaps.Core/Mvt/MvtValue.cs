using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace NativeMaps.Core.Mvt
{
	/// <summary>Which of the vector tile value kinds an <see cref="MvtValue"/> holds.</summary>
	public enum MvtValueType : byte
	{
		/// <summary>No value (the default <see cref="MvtValue"/>).</summary>
		None = 0,
		String,
		Float,
		Double,

		/// <summary>A signed integer. The tile's int and sint encodings both decode to this.</summary>
		Int,

		UInt,
		Bool,
	}

	/// <summary>
	/// A feature property value: a string, number or boolean. Stored without boxing; numbers keep the kind the tile used.
	/// </summary>
	public readonly struct MvtValue : IEquatable<MvtValue>
	{
		private readonly string? _string;

		// The number's bits: a double's bits for Float and Double, two's complement for Int, 0 or 1 for Bool.
		private readonly ulong _bits;

		private MvtValue(MvtValueType type, string? text, ulong bits)
		{
			Type = type;
			_string = text;
			_bits = bits;
		}

		public MvtValueType Type { get; }

		public bool IsNumber => Type is MvtValueType.Float or MvtValueType.Double or MvtValueType.Int or MvtValueType.UInt;

		public static MvtValue FromString(string value) => new(MvtValueType.String, value ?? throw new ArgumentNullException(nameof(value)), 0);

		public static MvtValue FromFloat(float value) => new(MvtValueType.Float, null, BitConverter.DoubleToUInt64Bits(value));

		public static MvtValue FromDouble(double value) => new(MvtValueType.Double, null, BitConverter.DoubleToUInt64Bits(value));

		public static MvtValue FromInt(long value) => new(MvtValueType.Int, null, unchecked((ulong)value));

		public static MvtValue FromUInt(ulong value) => new(MvtValueType.UInt, null, value);

		public static MvtValue FromBool(bool value) => new(MvtValueType.Bool, null, value ? 1UL : 0UL);

		public bool TryGetString([NotNullWhen(true)] out string? value)
		{
			value = _string;
			return Type == MvtValueType.String;
		}

		/// <summary>Any number, widened to a double.</summary>
		public bool TryGetDouble(out double value)
		{
			switch (Type)
			{
				case MvtValueType.Float:
				case MvtValueType.Double:
					value = BitConverter.UInt64BitsToDouble(_bits);
					return true;
				case MvtValueType.Int:
					value = unchecked((long)_bits);
					return true;
				case MvtValueType.UInt:
					value = _bits;
					return true;
				default:
					value = 0;
					return false;
			}
		}

		/// <summary>An Int, or a UInt small enough for a long.</summary>
		public bool TryGetInt64(out long value)
		{
			if (Type == MvtValueType.Int || (Type == MvtValueType.UInt && _bits <= long.MaxValue))
			{
				value = unchecked((long)_bits);
				return true;
			}
			value = 0;
			return false;
		}

		public bool TryGetBool(out bool value)
		{
			value = _bits != 0;
			return Type == MvtValueType.Bool;
		}

		public bool Equals(MvtValue other) => Type == other.Type && _bits == other._bits && string.Equals(_string, other._string, StringComparison.Ordinal);

		public override bool Equals(object? obj) => obj is MvtValue other && Equals(other);

		public override int GetHashCode() => HashCode.Combine(Type, _bits, _string);

		public static bool operator ==(MvtValue left, MvtValue right) => left.Equals(right);

		public static bool operator !=(MvtValue left, MvtValue right) => !left.Equals(right);

		public override string ToString() => Type switch
		{
			MvtValueType.String => _string!,
			MvtValueType.Float or MvtValueType.Double => BitConverter.UInt64BitsToDouble(_bits).ToString("R", CultureInfo.InvariantCulture),
			MvtValueType.Int => unchecked((long)_bits).ToString(CultureInfo.InvariantCulture),
			MvtValueType.UInt => _bits.ToString(CultureInfo.InvariantCulture),
			MvtValueType.Bool => _bits != 0 ? "true" : "false",
			_ => string.Empty,
		};
	}
}
