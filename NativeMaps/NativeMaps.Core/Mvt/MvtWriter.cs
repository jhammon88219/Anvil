using System;
using System.Collections.Generic;
using System.Text;

namespace NativeMaps.Core.Mvt
{
	/// <summary>
	/// Writes one Mapbox Vector Tile layer (spec 2.1) from shapes already in tile coordinates. Used by sources that make
	/// tiles themselves (such as GeoJSON), so their data goes through exactly the same decode-and-build path as tiles from
	/// a file or a server.
	/// </summary>
	/// <remarks>
	/// Geometry is written the way the spec asks: commands with zigzag-encoded deltas from a cursor that runs on from one
	/// part to the next. Polygon rings must already have the right winding (outer rings positive area, holes negative, by
	/// <see cref="MvtGeometryBuffer.TwiceSignedArea"/>); this class writes them as given.
	/// </remarks>
	internal sealed class MvtWriter
	{
		private const uint MoveTo = 1;
		private const uint LineTo = 2;
		private const uint ClosePath = 7;

		private readonly string _layerName;
		private readonly int _extent;
		private readonly List<string> _keys = new();
		private readonly Dictionary<string, int> _keyIndex = new();
		private readonly List<object> _values = new();
		private readonly Dictionary<object, int> _valueIndex = new();
		private readonly ProtoBuffer _features = new();
		private readonly List<uint> _tags = new();
		private readonly List<uint> _geometry = new();
		private int _cursorX;
		private int _cursorY;

		public MvtWriter(string layerName, int extent)
		{
			_layerName = layerName;
			_extent = extent;
		}

		public int FeatureCount { get; private set; }

		/// <summary>
		/// Adds one feature. <paramref name="parts"/> are points (one part holding every point), lines, or polygon rings
		/// (closed implicitly, without repeating the first point). Property values are strings, doubles, longs or bools.
		/// </summary>
		public void AddFeature(MvtGeometryType type, IReadOnlyList<IReadOnlyList<(int X, int Y)>> parts,
			IReadOnlyList<KeyValuePair<string, object>> properties)
		{
			_geometry.Clear();
			_cursorX = 0;
			_cursorY = 0;
			switch (type)
			{
				case MvtGeometryType.Point:
					foreach (var part in parts)
					{
						if (part.Count == 0)
							continue;
						_geometry.Add(Command(MoveTo, part.Count));
						foreach (var point in part)
							AddPoint(point);
					}
					break;
				case MvtGeometryType.LineString:
				case MvtGeometryType.Polygon:
					foreach (var part in parts)
					{
						_geometry.Add(Command(MoveTo, 1));
						AddPoint(part[0]);
						_geometry.Add(Command(LineTo, part.Count - 1));
						for (var i = 1; i < part.Count; i++)
							AddPoint(part[i]);
						if (type == MvtGeometryType.Polygon)
							_geometry.Add(Command(ClosePath, 1));
					}
					break;
				default:
					throw new ArgumentOutOfRangeException(nameof(type));
			}
			if (_geometry.Count == 0)
				return;

			_tags.Clear();
			foreach (var (key, value) in properties)
			{
				_tags.Add((uint)KeyIndex(key));
				_tags.Add((uint)ValueIndex(value));
			}

			var feature = new ProtoBuffer();
			if (_tags.Count > 0)
				feature.PackedField(2, _tags);
			feature.VarintField(3, (ulong)type);
			feature.PackedField(4, _geometry);
			_features.BytesField(2, feature.ToArray());
			FeatureCount++;
		}

		/// <summary>The whole tile (one layer), or null if no feature was added.</summary>
		public byte[]? ToTile()
		{
			if (FeatureCount == 0)
				return null;
			var layer = new ProtoBuffer();
			layer.VarintField(15, 2); // version
			layer.BytesField(1, Encoding.UTF8.GetBytes(_layerName));
			layer.Raw(_features.ToArray());
			foreach (var key in _keys)
				layer.BytesField(3, Encoding.UTF8.GetBytes(key));
			foreach (var value in _values)
				layer.BytesField(4, EncodeValue(value));
			layer.VarintField(5, (ulong)_extent);

			var tile = new ProtoBuffer();
			tile.BytesField(3, layer.ToArray());
			return tile.ToArray();
		}

		private void AddPoint((int X, int Y) point)
		{
			_geometry.Add(ZigZag(point.X - _cursorX));
			_geometry.Add(ZigZag(point.Y - _cursorY));
			_cursorX = point.X;
			_cursorY = point.Y;
		}

		private int KeyIndex(string key)
		{
			if (!_keyIndex.TryGetValue(key, out var index))
			{
				index = _keys.Count;
				_keys.Add(key);
				_keyIndex[key] = index;
			}
			return index;
		}

		// Values are shared across the layer's features, as the spec intends. A boxed double 1 and long 1 stay distinct
		// keys here, which is harmless (just a duplicate value entry).
		private int ValueIndex(object value)
		{
			if (!_valueIndex.TryGetValue(value, out var index))
			{
				index = _values.Count;
				_values.Add(value);
				_valueIndex[value] = index;
			}
			return index;
		}

		private static byte[] EncodeValue(object value)
		{
			var buffer = new ProtoBuffer();
			switch (value)
			{
				case string text:
					buffer.BytesField(1, Encoding.UTF8.GetBytes(text));
					break;
				case double number:
					buffer.Fixed64Field(3, BitConverter.DoubleToUInt64Bits(number));
					break;
				case long whole:
					buffer.VarintField(4, unchecked((ulong)whole));
					break;
				case bool flag:
					buffer.VarintField(7, flag ? 1UL : 0UL);
					break;
				default:
					throw new ArgumentException($"A tile property cannot hold a {value.GetType().Name}.", nameof(value));
			}
			return buffer.ToArray();
		}

		private static uint Command(uint id, int count) => (uint)(count << 3) | id;

		private static uint ZigZag(int value) => (uint)((value << 1) ^ (value >> 31));

		// The few protobuf writes a vector tile needs.
		private sealed class ProtoBuffer
		{
			private readonly List<byte> _bytes = new();

			public void VarintField(int field, ulong value)
			{
				Varint((ulong)(field << 3));
				Varint(value);
			}

			public void Fixed64Field(int field, ulong value)
			{
				Varint((ulong)(field << 3) | 1);
				for (var i = 0; i < 8; i++)
					_bytes.Add((byte)(value >> (8 * i)));
			}

			public void BytesField(int field, byte[] data)
			{
				Varint((ulong)(field << 3) | 2);
				Varint((ulong)data.Length);
				_bytes.AddRange(data);
			}

			public void PackedField(int field, List<uint> values)
			{
				var packed = new ProtoBuffer();
				foreach (var value in values)
					packed.Varint(value);
				BytesField(field, packed.ToArray());
			}

			public void Raw(byte[] data) => _bytes.AddRange(data);

			public byte[] ToArray() => _bytes.ToArray();

			private void Varint(ulong value)
			{
				while (value >= 0x80)
				{
					_bytes.Add((byte)(value | 0x80));
					value >>= 7;
				}
				_bytes.Add((byte)value);
			}
		}
	}
}
