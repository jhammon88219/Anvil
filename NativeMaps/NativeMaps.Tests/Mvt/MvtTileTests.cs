using NativeMaps.Core.Mvt;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Mvt
{
	public class MvtTileTests
	{
		[Fact]
		public void FindsLayersByName_WithTheirExtentAndVersion()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("water").Feature(MvtGeometryType.Polygon, GeometryCommands.Polygon(new[] { (0, 0), (10, 0), (10, 10) }));
			var roads = builder.Layer("roads");
			roads.Extent = 8192;
			roads.Version = 1;
			roads.Feature(MvtGeometryType.LineString, GeometryCommands.Line((0, 0), (5, 5)));

			var tile = MvtTile.Parse(builder.Build());

			Assert.Equal(new[] { "water", "roads" }, tile.Layers.Select(l => l.Name));
			Assert.Equal(4096u, tile.GetLayer("water")!.Extent);
			Assert.Equal(2u, tile.GetLayer("water")!.Version);
			Assert.Equal(8192u, tile.GetLayer("roads")!.Extent);
			Assert.Equal(1u, tile.GetLayer("roads")!.Version);
			Assert.Null(tile.GetLayer("buildings"));
		}

		[Fact]
		public void MissingExtentAndVersionUseTheSpecDefaults()
		{
			var builder = new MvtTileBuilder();
			var layer = builder.Layer("earth");
			layer.Extent = null;
			layer.Version = null;

			var parsed = MvtTile.Parse(builder.Build()).Layers[0];

			Assert.Equal(4096u, parsed.Extent);
			Assert.Equal(1u, parsed.Version);
			Assert.Empty(parsed.Features);
		}

		[Fact]
		public void AnEmptyTileHasNoLayers()
		{
			Assert.Empty(MvtTile.Parse(Array.Empty<byte>()).Layers);
		}

		[Fact]
		public void ReadsFeatureIdsTypesAndProperties()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("places")
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(100, 200), id: 42,
					("name", "Oklahoma City"), ("population", 681054), ("capital", true))
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(5, 5), id: null,
					("name", "Norman"), ("capital", false));

			var layer = MvtTile.Parse(builder.Build()).GetLayer("places")!;

			Assert.Equal(2, layer.Features.Count);
			var city = layer.Features[0];
			Assert.True(city.HasId);
			Assert.Equal(42UL, city.Id);
			Assert.Equal(MvtGeometryType.Point, city.GeometryType);
			Assert.Same(layer, city.Layer);

			var properties = new Dictionary<string, MvtValue>();
			foreach (var (key, value) in city.Properties)
				properties[key] = value;
			Assert.Equal(MvtValue.FromString("Oklahoma City"), properties["name"]);
			Assert.Equal(MvtValue.FromInt(681054), properties["population"]);
			Assert.Equal(MvtValue.FromBool(true), properties["capital"]);

			var town = layer.Features[1];
			Assert.False(town.HasId);
			Assert.Equal(0UL, town.Id);
			Assert.True(town.TryGetProperty("capital", out var capital));
			Assert.True(capital.TryGetBool(out var isCapital));
			Assert.False(isCapital);
			Assert.False(town.TryGetProperty("population", out _));

			// Both features share the layer's key and value lists: "name" and "capital" are stored once.
			Assert.Equal(new[] { "name", "population", "capital" }, layer.Keys);
		}

		[Fact]
		public void DecodesEveryValueKind()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("values").Feature(MvtGeometryType.Point, GeometryCommands.Point(0, 0), id: 1,
				("string", "text"),
				("float", 2.5f),
				("double", -1.25),
				("int", -7L),
				("uint", ulong.MaxValue),
				("sint", new SInt(-123456789)),
				("bool", true));

			var feature = MvtTile.Parse(builder.Build()).Layers[0].Features[0];
			MvtValue Get(string key) => feature.TryGetProperty(key, out var value) ? value : throw new KeyNotFoundException(key);

			Assert.True(Get("string").TryGetString(out var text));
			Assert.Equal("text", text);

			Assert.Equal(MvtValueType.Float, Get("float").Type);
			Assert.True(Get("float").TryGetDouble(out var f));
			Assert.Equal(2.5, f);

			Assert.Equal(MvtValueType.Double, Get("double").Type);
			Assert.True(Get("double").TryGetDouble(out var d));
			Assert.Equal(-1.25, d);

			Assert.Equal(MvtValueType.Int, Get("int").Type);
			Assert.True(Get("int").TryGetInt64(out var i));
			Assert.Equal(-7, i);

			Assert.Equal(MvtValueType.UInt, Get("uint").Type);
			Assert.False(Get("uint").TryGetInt64(out _));
			Assert.Equal(ulong.MaxValue.ToString(), Get("uint").ToString());

			Assert.Equal(MvtValueType.Int, Get("sint").Type);
			Assert.True(Get("sint").TryGetInt64(out var s));
			Assert.Equal(-123456789, s);

			Assert.True(Get("bool").TryGetBool(out var b));
			Assert.True(b);
			Assert.False(Get("bool").IsNumber);
			Assert.False(Get("bool").TryGetDouble(out _));
		}

		[Fact]
		public void DecodesFeatureGeometryThroughTheFeature()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("water").Feature(MvtGeometryType.Polygon, GeometryCommands.Polygon(
				new[] { (0, 0), (100, 0), (100, 100), (0, 100) },
				new[] { (20, 20), (20, 80), (80, 80), (80, 20) }));
			var buffer = new MvtGeometryBuffer();

			MvtTile.Parse(builder.Build()).Layers[0].Features[0].DecodeGeometry(buffer);

			Assert.Equal(2, buffer.PartCount);
			Assert.True(MvtGeometryBuffer.TwiceSignedArea(buffer.GetPart(0)) > 0);
			Assert.True(MvtGeometryBuffer.TwiceSignedArea(buffer.GetPart(1)) < 0);
		}

		[Fact]
		public void SkipsFieldsItDoesNotKnow()
		{
			var builder = new MvtTileBuilder();
			var layer = builder.Layer("roads");
			layer.Feature(MvtGeometryType.LineString, GeometryCommands.Line((1, 1), (2, 2)), id: 7, ("kind", "major_road"));
			layer.RawFeature(new ProtobufWriter()
				.VarintField(1, 8)
				.VarintField(3, 1)
				.PackedField(4, GeometryCommands.Point(3, 3))
				.StringField(99, "future feature field")
				.Fixed32Field(98, 1)
				.ToArray());
			layer.Extra.Fixed64Field(50, 123).StringField(51, "future layer field");
			builder.Extra.VarintField(9, 1).StringField(10, "future tile field");

			var tile = MvtTile.Parse(builder.Build());

			var parsed = Assert.Single(tile.Layers);
			Assert.Equal(2, parsed.Features.Count);
			Assert.Equal(8UL, parsed.Features[1].Id);
			Assert.Equal(MvtGeometryType.Point, parsed.Features[1].GeometryType);
		}

		[Fact]
		public void AnUnknownGeometryTypeNumberReadsAsUnknown()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("odd").RawFeature(new ProtobufWriter().VarintField(3, 12).ToArray());

			Assert.Equal(MvtGeometryType.Unknown, MvtTile.Parse(builder.Build()).Layers[0].Features[0].GeometryType);
		}

		[Fact]
		public void RejectsALayerWithoutAName()
		{
			var builder = new MvtTileBuilder();
			builder.Layer(null);

			Assert.Throws<InvalidDataException>(() => MvtTile.Parse(builder.Build()));
		}

		[Fact]
		public void LayersAreParsedOnlyWhenUsed()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("good").Feature(MvtGeometryType.Point, GeometryCommands.Point(1, 1));
			// A value message with none of its fields set is invalid, but only reading the layer can find that out.
			builder.Layer("broken").Extra.BytesField(4, []);

			var tile = MvtTile.Parse(builder.Build());

			Assert.Single(tile.GetLayer("good")!.Features);
			Assert.Throws<InvalidDataException>(() => tile.GetLayer("broken")!.Features);
		}

		[Fact]
		public void RejectsTagIndexesPastTheLayersLists()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("bad").Key("only-key").RawFeature(new ProtobufWriter()
				.PackedField(2, [0, 5])
				.VarintField(3, 1)
				.PackedField(4, GeometryCommands.Point(0, 0))
				.ToArray());
			var feature = MvtTile.Parse(builder.Build()).Layers[0].Features[0];

			Assert.Throws<InvalidDataException>(() => feature.TryGetProperty("only-key", out _));
		}

		[Fact]
		public void RejectsAnOddNumberOfTagIndexes()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("bad").Key("k").RawFeature(new ProtobufWriter().PackedField(2, [0]).ToArray());
			var feature = MvtTile.Parse(builder.Build()).Layers[0].Features[0];

			Assert.Throws<InvalidDataException>(() => feature.TryGetProperty("k", out _));
		}

		[Fact]
		public void RejectsUnpackedGeometry()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("bad").RawFeature(new ProtobufWriter().VarintField(3, 1).VarintField(4, 9).ToArray());
			var layer = MvtTile.Parse(builder.Build()).Layers[0];

			Assert.Throws<InvalidDataException>(() => layer.Features);
		}

		[Fact]
		public void RejectsAZeroExtent()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("flat").Extent = 0;
			var layer = MvtTile.Parse(builder.Build()).Layers[0];

			Assert.Throws<InvalidDataException>(() => layer.Extent);
		}
	}
}
