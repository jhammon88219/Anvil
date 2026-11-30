using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The native map's popup cards for damage surveys and tropical zones: the same wording as damage-surveys.js and
	/// tropical.js popupContent, in the card's rows (labelled rows for surveys, chip rows for further tropical products).
	/// </summary>
	public class MapPopupTests
	{
		private static Dictionary<string, object> Survey(string layer, params (string Key, object Value)[] more)
		{
			var p = new Dictionary<string, object> { ["layer"] = layer, ["ef"] = "EF4", ["name"] = "Elgin", ["wfo"] = "TSA", ["src"] = "dat" };
			foreach (var (key, value) in more) p[key] = value;
			return p;
		}

		[Fact]
		public void SurveyTrack_HasItsRatingWindAndLabelledRows()
		{
			var popup = DamageSurveyPopup.For(Survey("track", ("wind", 180L), ("len", 40.8), ("wid", 1700L), ("fat", 2L), ("inj", 33L),
				("com", "The tornado developed southwest of Elgin.")), DistanceUnits.Miles);

			Assert.Equal("EF4 tornado · 180 mph", popup.Title.Replace(" ", " "));
			Assert.Equal("#E60000", popup.ChipColor);
			Assert.False(popup.ChipIsRound);
			Assert.Equal(new[] { "Where", "Path", "Toll" }, popup.Facts.Select(f => f.Label));
			Assert.Equal("Elgin · TSA", popup.Facts[0].Text);
			Assert.Equal("41 mi · 1,700 yd wide", popup.Facts[1].Text);   // whole numbers from 10 up, as units.js
			Assert.Equal("2 deaths · 33 injured", popup.Facts[2].Text);
			Assert.Equal("The tornado developed southwest of Elgin.", popup.Body);
			Assert.Equal("NWS Damage Assessment Toolkit", popup.Source);
		}

		[Fact]
		public void SurveyArea_SaysWhoseTornadoItIsPartOf_AndAnOldRatingReadsAsPublished()
		{
			var popup = DamageSurveyPopup.For(Survey("area", ("lbl", "F3"), ("ef", "EF3"), ("tef", "EF4"), ("wind", 180L), ("src", "se")), DistanceUnits.Kilometers);

			Assert.Equal("F3 damage area", popup.Title);
			Assert.Equal("#E69800", popup.ChipColor);
			Assert.Equal("Tornado", popup.Facts[0].Label);
			Assert.StartsWith("EF4 tornado · ", popup.Facts[0].Text);
			Assert.EndsWith(" peak", popup.Facts[0].Text);
			Assert.StartsWith("NCEI Storm Events", popup.Source);
		}

		[Fact]
		public void SurveyPoint_ListsTheDamage_AndAnUnknownRatingIsUnrated()
		{
			var popup = DamageSurveyPopup.For(Survey("point", ("ef", "N/A"), ("dmg", "Roof removed"), ("dod", "DOD 6")), DistanceUnits.Miles);

			Assert.Equal("Unrated damage", popup.Title);
			Assert.Equal(DamageSurveyPopup.Unknown.Color, popup.ChipColor);
			Assert.Equal(new[] { "Damage", "Degree", "Where" }, popup.Facts.Select(f => f.Label));
		}

		private static Dictionary<string, object> Zone(string pid, long prio, string fill, string name, string storm = "", string wfo = "") =>
			new() { ["pid"] = pid, ["prio"] = prio, ["fill"] = fill, ["name"] = name, ["storm"] = storm, ["wfo"] = wfo };

		[Fact]
		public void Tropical_PutsTheMostImportantProductFirst_AndTheRestAsChipRows()
		{
			var popup = TropicalPopup.For(new[]
			{
				Zone("HU.A", 54, "#FF00FF", "Hurricane Watch", "Tropical Storm Isaias", "KMOB"),
				Zone("SS.A", 53, "#DB7FF7", "Storm Surge Watch", "Tropical Storm Isaias", "KMOB"),
				Zone("HU.A", 54, "#FF00FF", "Hurricane Watch"),   // a second zone of the same product counts once
			})!;

			Assert.Equal("Storm Surge Watch", popup.Title);
			Assert.Equal("#DB7FF7", popup.ChipColor);
			Assert.Equal("Tropical Storm Isaias", popup.Facts[0].Text);
			Assert.True(popup.Facts[0].IsPlain);
			Assert.Equal("Hurricane Watch", popup.Facts[1].Text);
			Assert.Equal("#FF00FF", popup.Facts[1].ChipColor);
			Assert.True(popup.Facts[1].IsLed);
			Assert.Equal(2, popup.Facts.Count);
			Assert.Equal("NWS Mobile", popup.Source);
		}

		[Fact]
		public void Tropical_NoZonesIsNoCard_AndNoOfficeIsTheHurricaneCenter()
		{
			Assert.Null(TropicalPopup.For([]));
			Assert.Equal("National Hurricane Center", TropicalPopup.For(new[] { Zone("TR.W", 31, "#B22222", "Tropical Storm Warning") })!.Source);
		}
	}
}
