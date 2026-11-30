using System.Linq;
using System.Text.Json.Nodes;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The SPC outlook made ready for the native map (a port of outlook.js): kinds, colours, the "no risk areas"
	/// sentence, and the nested intensity groups clipped into rings.
	/// </summary>
	public class SpcOutlookMapTests
	{
		private static string Square(double west, double south, double size) =>
			$"[[[{west},{south}],[{west + size},{south}],[{west + size},{south + size}],[{west},{south + size}],[{west},{south}]]]";

		private static string Feature(string properties, string polygon) =>
			"""{"type":"Feature","properties":""" + properties + ""","geometry":{"type":"Polygon","coordinates":""" + polygon + "}}";

		private static string Collection(params string[] features) =>
			$$"""{"type":"FeatureCollection","features":[{{string.Join(",", features)}}]}""";

		private static JsonObject[] Features(string json) =>
			JsonNode.Parse(json)!["features"]!.AsArray().Select(f => f!.AsObject()).ToArray();

		[Fact]
		public void AreasKeepTheirColours_AndTheIntensityGroupsAreTagged()
		{
			var prepared = SpcOutlookMap.Prepare(Collection(
				Feature("""{"LABEL":"0.05","fill":"#8B4726","stroke":"#8B4726"}""", Square(-100, 30, 10)),
				Feature("""{"LABEL":"0.10"}""", Square(-99, 31, 8)),
				Feature("""{"LABEL":"CIG2"}""", Square(-98, 32, 4)),
				Feature("""{"LABEL":"SIGN"}""", Square(-98, 32, 6))));

			var kinds = Features(prepared.GeoJson).Select(f => (string)f["properties"]!["_k"]!).ToArray();
			Assert.Equal(new[] { "area", "area", "sig2", "sig1" }, kinds);
			Assert.Equal(new[] { "#888888", "#8B4726" }, prepared.Fills);      // the fallback for the area with none
			Assert.Equal(new[] { "#555555", "#8B4726" }, prepared.Strokes);
			Assert.Null(prepared.NoteText);
		}

		[Fact]
		public void ALowerGroupGetsTheNextHigherGroupPunchedInAsAHole()
		{
			var prepared = SpcOutlookMap.Prepare(Collection(
				Feature("""{"LABEL":"CIG1"}""", Square(-100, 30, 10)),
				Feature("""{"LABEL":"CIG2"}""", Square(-98, 32, 4)),
				Feature("""{"LABEL":"CIG3"}""", Square(-97, 33, 1))));

			var rings = Features(prepared.GeoJson).Select(f => f["geometry"]!["coordinates"]!.AsArray().Count).ToArray();
			Assert.Equal(new[] { 2, 2, 1 }, rings); // CIG1 minus CIG2, CIG2 minus CIG3, CIG3 whole
		}

		[Fact]
		public void ADayWithOnlyThePlaceholderSaysSpcsOwnWords()
		{
			var prepared = SpcOutlookMap.Prepare(Collection(
				Feature("""{"DN":0,"LABEL":"Predictability Too Low"}""", Square(-98, 38, 0.001))));

			Assert.Equal("Predictability Too Low", prepared.NoteText);
			Assert.Equal("note", (string)Features(prepared.GeoJson)[0]["properties"]!["_k"]!);
			Assert.Empty(prepared.Fills);
		}

		[Fact]
		public void OneRealAreaHidesTheSentence()
		{
			var prepared = SpcOutlookMap.Prepare(Collection(
				Feature("""{"dn":"0","label":"Probability Too Low"}""", Square(-98, 38, 0.001)),
				Feature("""{"dn":5,"LABEL":"ELEV","fill":"#FFC000","stroke":"#FFC000"}""", Square(-110, 35, 3))));

			Assert.Null(prepared.NoteText);
			Assert.Equal(new[] { "note", "area" }, Features(prepared.GeoJson).Select(f => (string)f["properties"]!["_k"]!));
		}
	}
}
