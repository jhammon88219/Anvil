using NativeMaps.Core.Mvt;

namespace NativeMaps.Tests.Fixtures
{
	/// <summary>Builds small vector tiles in code, field by field as the MVT 2.1 spec lays them out.</summary>
	internal sealed class MvtTileBuilder
	{
		private readonly List<MvtLayerBuilder> _layers = new();
		private readonly ProtobufWriter _extra = new();

		public MvtLayerBuilder Layer(string? name)
		{
			var layer = new MvtLayerBuilder(name);
			_layers.Add(layer);
			return layer;
		}

		/// <summary>Raw bytes appended after the layers (for unknown-field tests).</summary>
		public ProtobufWriter Extra => _extra;

		public byte[] Build()
		{
			var writer = new ProtobufWriter();
			foreach (var layer in _layers)
				writer.BytesField(3, layer.Build());
			writer.Raw(_extra.ToArray());
			return writer.ToArray();
		}
	}

	/// <summary>A sint64 property value (the int encodings are told apart by type in <see cref="MvtLayerBuilder"/>).</summary>
	internal readonly record struct SInt(long Value);

	internal sealed class MvtLayerBuilder
	{
		private readonly string? _name;
		private readonly List<string> _keys = new();
		private readonly List<object> _values = new();
		private readonly List<byte[]> _features = new();
		private readonly ProtobufWriter _extra = new();

		public MvtLayerBuilder(string? name) => _name = name;

		/// <summary>Null leaves the field out, so the decoder's default applies.</summary>
		public uint? Extent { get; set; } = 4096;

		public uint? Version { get; set; } = 2;

		/// <summary>Raw bytes appended inside the layer (for unknown-field tests).</summary>
		public ProtobufWriter Extra => _extra;

		public MvtLayerBuilder Feature(MvtGeometryType type, uint[] geometry, ulong? id = null, params (string Key, object Value)[] properties)
		{
			var tags = new List<uint>();
			foreach (var (key, value) in properties)
			{
				tags.Add(IndexOf(_keys, key));
				tags.Add(IndexOf(_values, value));
			}
			var writer = new ProtobufWriter();
			if (id is ulong featureId)
				writer.VarintField(1, featureId);
			if (tags.Count > 0)
				writer.PackedField(2, tags);
			writer.VarintField(3, (ulong)type);
			writer.PackedField(4, geometry);
			_features.Add(writer.ToArray());
			return this;
		}

		public MvtLayerBuilder RawFeature(byte[] encoded)
		{
			_features.Add(encoded);
			return this;
		}

		public MvtLayerBuilder Key(string key)
		{
			IndexOf(_keys, key);
			return this;
		}

		public byte[] Build()
		{
			var writer = new ProtobufWriter();
			if (Version is uint version)
				writer.VarintField(15, version);
			if (_name != null)
				writer.StringField(1, _name);
			foreach (var feature in _features)
				writer.BytesField(2, feature);
			foreach (var key in _keys)
				writer.StringField(3, key);
			foreach (var value in _values)
				writer.BytesField(4, EncodeValue(value));
			if (Extent is uint extent)
				writer.VarintField(5, extent);
			writer.Raw(_extra.ToArray());
			return writer.ToArray();
		}

		public static byte[] EncodeValue(object value) => value switch
		{
			string s => new ProtobufWriter().StringField(1, s).ToArray(),
			float f => new ProtobufWriter().Fixed32Field(2, BitConverter.SingleToUInt32Bits(f)).ToArray(),
			double d => new ProtobufWriter().Fixed64Field(3, BitConverter.DoubleToUInt64Bits(d)).ToArray(),
			int i => new ProtobufWriter().VarintField(4, unchecked((ulong)(long)i)).ToArray(),
			long l => new ProtobufWriter().VarintField(4, unchecked((ulong)l)).ToArray(),
			ulong u => new ProtobufWriter().VarintField(5, u).ToArray(),
			SInt s => new ProtobufWriter().SInt64Field(6, s.Value).ToArray(),
			bool b => new ProtobufWriter().VarintField(7, b ? 1UL : 0UL).ToArray(),
			_ => throw new ArgumentException($"No vector tile encoding for {value.GetType().Name}.", nameof(value)),
		};

		private static uint IndexOf<T>(List<T> list, T item) where T : notnull
		{
			var index = list.IndexOf(item);
			if (index < 0)
			{
				list.Add(item);
				index = list.Count - 1;
			}
			return (uint)index;
		}
	}

	/// <summary>Encodes shapes as geometry commands, the way a tile writer would.</summary>
	internal static class GeometryCommands
	{
		public static uint Command(uint id, uint count) => (count << 3) | id;

		public static uint ZigZag(int value) => (uint)((value << 1) ^ (value >> 31));

		public static uint[] Point(int x, int y) => [Command(1, 1), ZigZag(x), ZigZag(y)];

		public static uint[] Line(params (int X, int Y)[] points)
		{
			var commands = new List<uint>();
			int cursorX = 0, cursorY = 0;
			AddPath(commands, points, ref cursorX, ref cursorY, close: false);
			return commands.ToArray();
		}

		public static uint[] Polygon(params (int X, int Y)[][] rings)
		{
			var commands = new List<uint>();
			int cursorX = 0, cursorY = 0;
			foreach (var ring in rings)
				AddPath(commands, ring, ref cursorX, ref cursorY, close: true);
			return commands.ToArray();
		}

		private static void AddPath(List<uint> commands, (int X, int Y)[] points, ref int cursorX, ref int cursorY, bool close)
		{
			commands.Add(Command(1, 1));
			AddDelta(commands, points[0], ref cursorX, ref cursorY);
			commands.Add(Command(2, (uint)(points.Length - 1)));
			for (var i = 1; i < points.Length; i++)
				AddDelta(commands, points[i], ref cursorX, ref cursorY);
			if (close)
				commands.Add(Command(7, 1));
		}

		private static void AddDelta(List<uint> commands, (int X, int Y) point, ref int cursorX, ref int cursorY)
		{
			commands.Add(ZigZag(point.X - cursorX));
			commands.Add(ZigZag(point.Y - cursorY));
			cursorX = point.X;
			cursorY = point.Y;
		}
	}
}
