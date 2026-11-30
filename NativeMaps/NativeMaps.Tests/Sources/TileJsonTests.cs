using NativeMaps.Core.Sources;

namespace NativeMaps.Tests.Sources
{
	public class TileJsonTests
	{
		[Fact]
		public void ReadsTheTilesZoomsAndAttribution()
		{
			var tileJson = TileJson.Parse("""
				{"tilejson":"3.0.0","tiles":["https://a.test/{z}/{x}/{y}.mvt","https://b.test/{z}/{x}/{y}.mvt"],
				 "minzoom":2,"maxzoom":15,"attribution":"Protomaps"}
				""");

			Assert.Equal(["https://a.test/{z}/{x}/{y}.mvt", "https://b.test/{z}/{x}/{y}.mvt"], tileJson.Tiles);
			Assert.Equal(2, tileJson.MinZoom);
			Assert.Equal(15, tileJson.MaxZoom);
			Assert.Equal("Protomaps", tileJson.Attribution);
		}

		[Fact]
		public void UsesTheSpecsZoomsWhenLeftOut()
		{
			var tileJson = TileJson.Parse("""{"tiles":["https://a.test/{z}/{x}/{y}.mvt"]}""");
			Assert.Equal(0, tileJson.MinZoom);
			Assert.Equal(30, tileJson.MaxZoom);
			Assert.Null(tileJson.Attribution);
		}

		[Theory]
		[InlineData("tiles/{z}/{x}/{y}.mvt", "https://api.test/v4/tiles/{z}/{x}/{y}.mvt")]
		[InlineData("/other/{z}/{x}/{y}.mvt", "https://api.test/other/{z}/{x}/{y}.mvt")]
		[InlineData("https://cdn.test/{z}/{x}/{y}.mvt", "https://cdn.test/{z}/{x}/{y}.mvt")]
		public void MakesRelativeAddressesAbsoluteAndKeepsTheBraces(string address, string expected)
		{
			var tileJson = TileJson.Parse($$"""{"tiles":["{{address}}"]}""", new Uri("https://api.test/v4/tiles.json?key=k"));
			Assert.Equal(expected, tileJson.Tiles[0]);
		}

		[Theory]
		[InlineData("not json")]
		[InlineData("[]")]
		[InlineData("""{"tiles":[]}""")]
		[InlineData("""{"name":"no tiles"}""")]
		public void RejectsADocumentWithNoTiles(string json) =>
			Assert.Throws<InvalidDataException>(() => TileJson.Parse(json));
	}
}
