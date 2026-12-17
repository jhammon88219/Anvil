using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The card for a click on warning polygons (AlertPopup): the topmost warning's text on its hazard band, the others
	/// under the click as chip rows, and a polygon with no text left out so the click falls through.
	/// </summary>
	public class AlertPopupTests
	{
		private static Dictionary<string, object> Warning(string phenom, string product, string id, string description = "Text.",
			string instruction = "", string key = "OUN.TO.W.24", string threat = "")
		{
			return new Dictionary<string, object>
			{
				["phenom"] = phenom, ["prod_type"] = product, ["cap_id"] = id, ["description"] = description,
				["instruction"] = instruction, ["vtec_key"] = key, ["threat"] = threat, ["area"] = "Cleveland, OK",
				["sender"] = "NWS Norman OK",
			};
		}

		[Fact]
		public void TopWarning_IsTheTitle_OnItsHazardBand_AndCanGoToThePane()
		{
			var popup = AlertPopup.For([Warning("TO", "Tornado Warning", "a")])!;

			Assert.Equal("Tornado Warning", popup.Title);
			Assert.Equal("#610000", popup.BandFill);
			Assert.Equal("#FF0000", popup.BandInk);
			Assert.True(popup.HasBand);
			Assert.True(popup.CanDock);
			Assert.Contains(popup.Facts, f => f.Label == "TOR" && f.Text == "OUN.TO.W.24");
			Assert.Contains(popup.Facts, f => f.Text == "Cleveland, OK");
		}

		[Fact]
		public void FlashFlood_WearsTheTilesLightInk_BecauseItsOfficialDarkRedCantBeRead()
		{
			var popup = AlertPopup.For([Warning("FF", "Flash Flood Warning", "a")])!;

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
		public void OtherWarningsUnderTheClick_ListAsChipRows_AndOneWarningsPolygonsCountOnce()
		{
			var popup = AlertPopup.For(
			[
				Warning("TO", "Tornado Warning", "a"),
				Warning("TO", "Tornado Warning", "a"),
				Warning("SV", "Severe Thunderstorm Warning", "b", key: "OUN.SV.W.61"),
			])!;

			var also = popup.Facts.Where(f => f.HasChip).ToList();
			Assert.Single(also);
			Assert.Equal("Also here: Severe Thunderstorm Warning", also[0].Text);
			Assert.Equal("#FFA500", also[0].ChipColor);
		}

		[Fact]
		public void AWarningWithNoText_IsLeftOut_SoTheClickFallsThrough()
		{
			Assert.Null(AlertPopup.For([Warning("TO", "Tornado Warning", "a", description: "")]));
			Assert.Null(AlertPopup.For([]));

			var popup = AlertPopup.For([Warning("TO", "Tornado Warning", "a", description: ""), Warning("SV", "Severe Thunderstorm Warning", "b")])!;
			Assert.Equal("Severe Thunderstorm Warning", popup.Title);
		}

		[Fact]
		public void DamageThreat_ShowsAsALabelledRow()
		{
			var popup = AlertPopup.For([Warning("TO", "Tornado Warning", "a", threat: "considerable")])!;

			Assert.Contains(popup.Facts, f => f.Label == "Threat" && f.Text == "Considerable");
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
