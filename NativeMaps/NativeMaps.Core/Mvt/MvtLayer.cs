using System;
using System.Collections.Generic;
using System.IO;

namespace NativeMaps.Core.Mvt
{
	/// <summary>
	/// One named layer of a vector tile (in the Protomaps basemap: earth, water, roads, places, and so on).
	/// </summary>
	/// <remarks>
	/// Features do not store their property names and values directly. The layer holds one list of distinct keys and
	/// one of distinct values, and each feature stores pairs of indexes into them, so "kind = highway" is written once
	/// per layer instead of once per road.
	/// </remarks>
	public sealed class MvtLayer
	{
		private const int NameField = 1;
		private const int FeatureField = 2;
		private const int KeyField = 3;
		private const int ValueField = 4;
		private const int ExtentField = 5;
		private const int VersionField = 15;

		private readonly ReadOnlyMemory<byte> _data;
		private Body? _body;

		internal MvtLayer(string name, ReadOnlyMemory<byte> data)
		{
			Name = name;
			_data = data;
		}

		public string Name { get; }

		/// <summary>The vector tile spec version the layer was written for (1 or 2).</summary>
		public uint Version => GetBody().Version;

		/// <summary>
		/// The size of the tile's square in geometry units (usually 4096). Coordinates run from 0 to Extent across the
		/// tile, and may go a little beyond it so shapes overlap neighbouring tiles.
		/// </summary>
		public uint Extent => GetBody().Extent;

		public IReadOnlyList<string> Keys => GetBody().Keys;

		public IReadOnlyList<MvtValue> Values => GetBody().Values;

		public IReadOnlyList<MvtFeature> Features => GetBody().Features;

		internal string GetKey(ulong index)
		{
			var keys = GetBody().Keys;
			return index < (ulong)keys.Length
				? keys[index]
				: throw new InvalidDataException($"A feature in layer \"{Name}\" uses key {index}, but the layer has {keys.Length} keys.");
		}

		internal MvtValue GetValue(ulong index)
		{
			var values = GetBody().Values;
			return index < (ulong)values.Length
				? values[index]
				: throw new InvalidDataException($"A feature in layer \"{Name}\" uses value {index}, but the layer has {values.Length} values.");
		}

		// Two threads reading a fresh layer may both parse it; the results are identical and either one may win.
		private Body GetBody() => _body ??= ParseBody();

		private Body ParseBody()
		{
			uint version = 1;
			uint extent = 4096;
			var keys = new List<string>();
			var values = new List<MvtValue>();
			var features = new List<MvtFeature>();

			var reader = new ProtobufReader(_data.Span);
			while (reader.TryReadTag(out var field, out var wireType))
			{
				switch (field, wireType)
				{
					case (FeatureField, WireType.LengthDelimited):
						var (start, length) = reader.ReadLengthDelimitedRange();
						features.Add(MvtFeature.Parse(this, _data.Slice(start, length)));
						break;
					case (KeyField, WireType.LengthDelimited):
						keys.Add(reader.ReadString());
						break;
					case (ValueField, WireType.LengthDelimited):
						values.Add(ParseValue(reader.ReadLengthDelimited()));
						break;
					case (ExtentField, WireType.Varint):
						extent = reader.ReadUInt32();
						break;
					case (VersionField, WireType.Varint):
						version = reader.ReadUInt32();
						break;
					case (NameField, _):
					default:
						// The name was read when the tile was parsed.
						reader.SkipField(wireType);
						break;
				}
			}
			if (extent == 0)
				throw new InvalidDataException($"Layer \"{Name}\" has an extent of 0.");
			return new Body(version, extent, keys.ToArray(), values.ToArray(), features.ToArray());
		}

		private static MvtValue ParseValue(ReadOnlySpan<byte> data)
		{
			// A value message sets exactly one of seven fields; if a writer set several, the last one wins.
			var value = default(MvtValue);
			var reader = new ProtobufReader(data);
			while (reader.TryReadTag(out var field, out var wireType))
			{
				switch (field, wireType)
				{
					case (1, WireType.LengthDelimited):
						value = MvtValue.FromString(reader.ReadString());
						break;
					case (2, WireType.Fixed32):
						value = MvtValue.FromFloat(reader.ReadFloat());
						break;
					case (3, WireType.Fixed64):
						value = MvtValue.FromDouble(reader.ReadDouble());
						break;
					case (4, WireType.Varint):
						value = MvtValue.FromInt(reader.ReadInt64());
						break;
					case (5, WireType.Varint):
						value = MvtValue.FromUInt(reader.ReadVarint());
						break;
					case (6, WireType.Varint):
						value = MvtValue.FromInt(reader.ReadSInt64());
						break;
					case (7, WireType.Varint):
						value = MvtValue.FromBool(reader.ReadBool());
						break;
					default:
						reader.SkipField(wireType);
						break;
				}
			}
			if (value.Type == MvtValueType.None)
				throw new InvalidDataException("A vector tile value has none of its seven value fields set.");
			return value;
		}

		private sealed record Body(uint Version, uint Extent, string[] Keys, MvtValue[] Values, MvtFeature[] Features);
	}
}
