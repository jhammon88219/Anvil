using System;
using System.IO;

namespace NativeMaps.Core.Mvt
{
	/// <summary>
	/// One feature of a vector tile layer: a shape plus its properties. Both are kept encoded until asked for.
	/// </summary>
	public readonly struct MvtFeature
	{
		private const int IdField = 1;
		private const int TagsField = 2;
		private const int TypeField = 3;
		private const int GeometryField = 4;

		private readonly ReadOnlyMemory<byte> _tags;
		private readonly ReadOnlyMemory<byte> _geometry;

		private MvtFeature(MvtLayer layer, ulong id, bool hasId, MvtGeometryType geometryType, ReadOnlyMemory<byte> tags, ReadOnlyMemory<byte> geometry)
		{
			Layer = layer;
			Id = id;
			HasId = hasId;
			GeometryType = geometryType;
			_tags = tags;
			_geometry = geometry;
		}

		public MvtLayer Layer { get; }

		/// <summary>The feature's id, or 0 when <see cref="HasId"/> is false.</summary>
		public ulong Id { get; }

		public bool HasId { get; }

		public MvtGeometryType GeometryType { get; }

		/// <summary>The feature's properties, decoded as they are enumerated: <c>foreach (var (key, value) in feature.Properties)</c>.</summary>
		public MvtPropertyEnumerator Properties => new(Layer, _tags.Span);

		/// <summary>The value of property <paramref name="key"/>, if the feature has it.</summary>
		public bool TryGetProperty(string key, out MvtValue value)
		{
			foreach (var property in Properties)
			{
				if (property.Key == key)
				{
					value = property.Value;
					return true;
				}
			}
			value = default;
			return false;
		}

		/// <summary>Decodes the feature's shape into <paramref name="buffer"/>, replacing what it held. Reuse one buffer for many features.</summary>
		public void DecodeGeometry(MvtGeometryBuffer buffer)
		{
			ArgumentNullException.ThrowIfNull(buffer);
			MvtGeometryDecoder.Decode(_geometry.Span, GeometryType, buffer);
		}

		internal static MvtFeature Parse(MvtLayer layer, ReadOnlyMemory<byte> data)
		{
			ulong id = 0;
			var hasId = false;
			var geometryType = MvtGeometryType.Unknown;
			ReadOnlyMemory<byte> tags = default;
			ReadOnlyMemory<byte> geometry = default;

			var reader = new ProtobufReader(data.Span);
			while (reader.TryReadTag(out var field, out var wireType))
			{
				switch (field, wireType)
				{
					case (IdField, WireType.Varint):
						id = reader.ReadVarint();
						hasId = true;
						break;
					case (TagsField, WireType.LengthDelimited):
						var (tagsStart, tagsLength) = reader.ReadLengthDelimitedRange();
						tags = data.Slice(tagsStart, tagsLength);
						break;
					case (TypeField, WireType.Varint):
						var type = reader.ReadVarint();
						geometryType = type <= (ulong)MvtGeometryType.Polygon ? (MvtGeometryType)type : MvtGeometryType.Unknown;
						break;
					case (GeometryField, WireType.LengthDelimited):
						var (geometryStart, geometryLength) = reader.ReadLengthDelimitedRange();
						geometry = data.Slice(geometryStart, geometryLength);
						break;
					case (TagsField, WireType.Varint):
					case (GeometryField, WireType.Varint):
						// The spec declares both lists packed, and every known encoder packs them.
						throw new InvalidDataException("A vector tile feature stores its tags or geometry unpacked, which this decoder does not support.");
					default:
						reader.SkipField(wireType);
						break;
				}
			}
			return new MvtFeature(layer, id, hasId, geometryType, tags, geometry);
		}
	}
}
