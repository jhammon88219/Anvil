using System.Collections.Generic;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The card for a click on a warning polygon (AlertPopup): the header's three lines on its hazard band, its text, and no
	/// card for a polygon with no text, so the click falls through.
	/// </summary>
	public class AlertPopupTests
	{
		private static Dictionary<string, object> Warning(string phenom, string product, string id, string description = "Text.",
			string instruction = "", string key = "OUN.TO.W.24", string threat = "", string area = "Cleveland, OK")
		{
			return new Dictionary<string, object>
			{
				["phenom"] = phenom, ["prod_type"] = product, ["cap_id"] = id, ["description"] = description,
				["instruction"] = instruction, ["vtec_key"] = key, ["threat"] = threat, ["area"] = area,
				["sent"] = "2024-05-06T23:20:00+00:00", ["expiration"] = "2024-05-07T00:00:00+00:00",
			};
		}

		[Fact]
		public void TheTitle_IsWhatAndWhere_OnItsHazardBand_AndCanGoToThePane()
		{
			var popup = AlertPopup.For(Warning("TO", "Tornado Warning", "a"))!;

			Assert.Equal("TOR - Cleveland, OK", popup.Title);
			Assert.Equal("#610000", popup.BandFill);
			Assert.Equal("#FF0000", popup.BandInk);
			Assert.True(popup.HasBand);
			Assert.True(popup.CanDock);
			Assert.False(popup.HasFacts);
		}

		[Fact]
		public void FlashFlood_WearsTheTilesLightInk_BecauseItsOfficialDarkRedCantBeRead()
		{
			var popup = AlertPopup.For(Warning("FF", "Flash Flood Warning", "a"))!;

			Assert.Equal("#8B0000", popup.BandFill);
			Assert.Equal("#FF8A8A", popup.BandInk);
		}

		[Fact]
		public void CapsHardWrappedText_JoinsItsLines_AndKeepsTheParagraphs()
		{
			var body = AlertPopup.Body("HAZARD...Tornado and\nquarter size hail.\n\nSOURCE...Radar\nindicated.", "TAKE COVER\nNOW.");

			Assert.Equal("HAZARD...Tornado and quarter size hail.\n\nSOURCE...Radar indicated.\n\nTAKE COVER NOW.", body);
		}

		[Fact]
		public void TheBandsLines_AreTheTimes_WithTheIdAtTheEndOfTheLast()
		{
			var lines = AlertPopup.For(Warning("TO", "Tornado Warning", "a"))!.BandLines;

			Assert.Equal(2, lines.Count);
			Assert.StartsWith("Issued ", lines[0].Text);
			Assert.Equal("", lines[0].EndText);
			Assert.StartsWith("Until ", lines[1].Text);
			Assert.Equal("OUN.TO.W.24", lines[1].EndText);
		}

		[Theory]
		[InlineData("Benson, ND; Eddy, ND; Nelson, ND", "SVR - Benson, ND +2 more")]
		[InlineData("Benson, ND", "SVR - Benson, ND")]
		[InlineData("", "SVR")]
		public void SeveralCounties_AreTheFirst_AndACount(string area, string title)
		{
			Assert.Equal(title, AlertPopup.For(Warning("SV", "Severe Thunderstorm Warning", "a", area: area))!.Title);
		}

		[Fact]
		public void AWarningWithNoText_HasNoCard_SoTheClickFallsThrough()
		{
			Assert.Null(AlertPopup.For(Warning("TO", "Tornado Warning", "a", description: "")));
		}

		[Theory]
		[InlineData("considerable", "Considerable")]
		[InlineData("catastrophic", "Catastrophic")]
		[InlineData("base", "")]
		public void ARaisedThreat_EndsTheIssuedLine(string threat, string shown)
		{
			Assert.Equal(shown, AlertPopup.For(Warning("TO", "Tornado Warning", "a", threat: threat))!.BandLines[0].EndText);
		}

		[Fact]
		public void DetailsPlace_FallsBackToThePane_ForAnUnknownToken()
		{
			Assert.Equal(DetailsPlace.Map, DetailsPlace.Normalize("map"));
			Assert.Equal(DetailsPlace.Pane, DetailsPlace.Normalize("pane"));
			Assert.Equal(DetailsPlace.Pane, DetailsPlace.Normalize("sideways"));
			Assert.Equal(DetailsPlace.Pane, DetailsPlace.Normalize(null));
		}
	}
}
