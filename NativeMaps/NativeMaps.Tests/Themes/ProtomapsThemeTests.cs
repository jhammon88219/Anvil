using NativeMaps.Core.Meshes;
using NativeMaps.Core.Mvt;
using NativeMaps.Core.Styles;
using NativeMaps.Core.Styles.StyleLayers;
using NativeMaps.Core.Themes.Protomaps;
using NativeMaps.Core.Tiles;
using NativeMaps.Tests.Fixtures;

namespace NativeMaps.Tests.Themes
{
	public class ProtomapsThemeTests
	{
		public static TheoryData<string> ThemeNames => new() { "Light", "Dark", "DataVizLight", "DataVizBlack", "Grayscale" };

		private static MapStyle Theme(string name) => name switch
		{
			"Light" => ProtomapsTheme.Light,
			"Dark" => ProtomapsTheme.Dark,
			"DataVizLight" => ProtomapsTheme.DataVizLight,
			"DataVizBlack" => ProtomapsTheme.DataVizBlack,
			"Grayscale" => ProtomapsTheme.Grayscale,
			_ => throw new ArgumentException(name),
		};

		private static List<string> Ids(MapStyle style) => style.Layers.Select(l => l.Id).ToList();

		[Theory]
		[MemberData(nameof(ThemeNames))]
		public void EveryThemeReadsFromTheProtomapsSource(string name)
		{
			Assert.All(Theme(name).Layers.OfType<SourceStyleLayer>(), l => Assert.Equal(ProtomapsTheme.SourceName, l.Source));
		}

		[Fact]
		public void WaterIsSolidByDefault()
		{
			var style = ProtomapsTheme.DataVizBlack;
			Assert.Equal(1, style.Layers.OfType<BackgroundStyleLayer>().Single().Color.A);
			Assert.False(style.Layers.OfType<FillStyleLayer>().Single(l => l.Id == "water").Knockout);
		}

		[Fact]
		public void SeeThroughWaterTintsTheOceanAndKnocksOutLakes()
		{
			var style = ProtomapsTheme.Create(ProtomapsPalette.DataVizBlack, waterOpacity: 0.4f);

			var ocean = style.Layers.OfType<BackgroundStyleLayer>().Single().Color;
			Assert.Equal(0.4f, ocean.A, 3);
			Assert.Equal(ProtomapsPalette.DataVizBlack.Water.R, ocean.R);
			var lakes = style.Layers.OfType<FillStyleLayer>().Single(l => l.Id == "water");
			Assert.True(lakes.Knockout);
			Assert.Equal(0.4f, lakes.Color.A, 3);
			Assert.Equal(0.4f, style.Layers.OfType<LineStyleLayer>().Single(l => l.Id == "water_river").Color.A, 3);
			// Only the water: no other fill knocks out.
			Assert.All(style.Layers.OfType<FillStyleLayer>().Where(l => l.Id != "water"), l => Assert.False(l.Knockout));
		}

		[Fact]
		public void AThemeCanReadFromASourceUnderAnotherName()
		{
			var style = ProtomapsTheme.Create(ProtomapsPalette.Dark, "osm");

			Assert.All(style.Layers.OfType<SourceStyleLayer>(), l => Assert.Equal("osm", l.Source));
		}

		[Theory]
		[MemberData(nameof(ThemeNames))]
		public void LayersDrawBottomToTopInMapOrder(string name)
		{
			var style = Theme(name);
			var ids = Ids(style);

			Assert.IsType<BackgroundStyleLayer>(style.Layers[0]);
			string[] order = ["earth", "landuse_park_park", "water", "roads_tunnels_major", "buildings", "roads_minor", "roads_highway", "boundaries_country", "roads_bridges_major", "roads_labels_minor", "places_region"];
			for (var i = 1; i < order.Length; i++)
				Assert.True(ids.IndexOf(order[i - 1]) < ids.IndexOf(order[i]), $"{order[i - 1]} should draw before {order[i]}");

			// Every label layer comes after every drawn layer.
			var firstLabel = style.Layers.ToList().FindIndex(l => l is SymbolStyleLayer);
			Assert.All(style.Layers.Skip(firstLabel), l => Assert.IsType<SymbolStyleLayer>(l));
		}

		[Fact]
		public void TheEverydayThemesShareTheirLayers_OnlyColoursDiffer()
		{
			Assert.Equal(Ids(ProtomapsTheme.Light), Ids(ProtomapsTheme.Dark));
			Assert.NotEqual(((BackgroundStyleLayer)ProtomapsTheme.Light.Layers[0]).Color, ((BackgroundStyleLayer)ProtomapsTheme.Dark.Layers[0]).Color);
		}

		[Fact]
		public void DataVizThemesLeaveOutLandcover()
		{
			Assert.Contains(Ids(ProtomapsTheme.Light), id => id.StartsWith("landcover_"));
			Assert.DoesNotContain(Ids(ProtomapsTheme.DataVizLight), id => id.StartsWith("landcover_"));
			Assert.DoesNotContain(Ids(ProtomapsTheme.Grayscale), id => id.StartsWith("landcover_"));
		}

		[Fact]
		public void DataVizBlackPicksOutInterstatesAndCounties()
		{
			var ids = Ids(ProtomapsTheme.DataVizBlack);

			Assert.Contains("roads_highway_interstate", ids);
			Assert.Contains("boundaries_county", ids);
			Assert.DoesNotContain("roads_highway_interstate", Ids(ProtomapsTheme.Light));
			Assert.DoesNotContain("boundaries_county", Ids(ProtomapsTheme.Light));
		}

		[Fact]
		public void APaletteChangeReachesTheTheme()
		{
			var water = ColorRgba.FromHex("#123456");

			var style = ProtomapsTheme.Create(ProtomapsPalette.Light with { Water = water });

			Assert.Equal(water, ((BackgroundStyleLayer)style.Layers[0]).Color);
			Assert.Equal(water, style.Layers.OfType<FillStyleLayer>().Single(l => l.Id == "water").Color);
		}

		[Fact]
		public void RoadCasingsLeaveAGapAsWideAsTheirRoad()
		{
			var layers = ProtomapsTheme.Light.Layers.OfType<LineStyleLayer>().ToDictionary(l => l.Id);

			var casing = layers["roads_major_casing_late"];
			var road = layers["roads_major"];

			// At zoom 15 a major road is 3 px, and its casing adds a 1 px edge each side.
			Assert.Equal(3, road.OuterWidthAt(15), 6);
			Assert.Equal(5, casing.OuterWidthAt(15), 6);
		}

		[Theory]
		[InlineData(5, 11, "places_locality_rank_below_8", 8, 12)]
		[InlineData(10, 9, "places_locality_rank_9_to_10", 8, 22)]
		[InlineData(15, 3, "places_locality_rank_13_up_major", 13, 22)]
		public void TownsAreSizedByPopulation(int populationRank, int minZoom, string expectedLayer, double sizeAtZoom2, double sizeAtZoom15)
		{
			var builder = new MvtTileBuilder();
			builder.Layer("places").Feature(MvtGeometryType.Point, GeometryCommands.Point(100, 100), 1,
				("name", "Springfield"), ("kind", "locality"), ("population_rank", populationRank), ("min_zoom", minZoom));
			var style = ProtomapsTheme.Light;

			var mesh = new TileMeshBuilder(style, ProtomapsTheme.SourceName).Build(new TileCoord(8, 60, 90), MvtTile.Parse(builder.Build()));

			var label = Assert.Single(mesh.Labels);
			var layer = (SymbolStyleLayer)style.Layers[label.StyleLayerIndex];
			Assert.Equal(expectedLayer, layer.Id);
			Assert.Equal(sizeAtZoom2, layer.TextSize.Evaluate(2), 6);
			Assert.Equal(sizeAtZoom15, layer.TextSize.Evaluate(15), 6);
		}

		[Fact]
		public void EveryTownRankHasExactlyOneLayer()
		{
			var towns = ProtomapsTheme.Light.Layers.OfType<SymbolStyleLayer>().Where(l => l.Id.StartsWith("places_locality")).ToList();

			for (var rank = 0; rank <= 20; rank++)
			{
				foreach (var minZoom in new[] { 2, 9 })
				{
					var builder = new MvtTileBuilder();
					builder.Layer("places").Feature(MvtGeometryType.Point, GeometryCommands.Point(1, 1), 1,
						("name", "x"), ("kind", "locality"), ("population_rank", rank), ("min_zoom", minZoom));
					var feature = MvtTile.Parse(builder.Build()).GetLayer("places")!.Features.First();

					Assert.Single(towns, l => l.Filter!.Matches(feature));
				}
			}
		}

		[Fact]
		public void PlacesRankBySortKeyWhenTheTileHasOne_ElseByMinZoom()
		{
			var builder = new MvtTileBuilder();
			builder.Layer("places")
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(10, 10), 1, ("name", "A"), ("kind", "region"), ("sort_key", 2), ("min_zoom", 7))
				.Feature(MvtGeometryType.Point, GeometryCommands.Point(20, 20), 2, ("name", "B"), ("kind", "neighbourhood"), ("min_zoom", 12));

			var mesh = new TileMeshBuilder(ProtomapsTheme.Light, ProtomapsTheme.SourceName).Build(new TileCoord(8, 60, 90), MvtTile.Parse(builder.Build()));

			Assert.Equal(2, mesh.Labels.Single(l => l.Text == "A").SortKey);
			Assert.Equal(12, mesh.Labels.Single(l => l.Text == "B").SortKey);
		}
	}
}
