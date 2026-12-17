using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// PastCast's warning text: the part of an archived NWS bulletin that is about the clicked warning (WarningBulletin), the
	/// card made of it (AlertPopup.ForPast), and the ids the click needs in the past warnings file. The first bulletin is a
	/// shortened real one (OUN tornado warning 97, 2024-05-06); the others are its shape with the case under test.
	/// </summary>
	public class WarningBulletinTests
	{
		private const string NewWarning = """
			928
			WFUS54 KOUN 062320
			TOROUN
			OKC011-043-070000-
			/O.NEW.KOUN.TO.W.0097.240506T2320Z-240507T0000Z/

			BULLETIN - EAS ACTIVATION REQUESTED
			Tornado Warning
			National Weather Service Norman OK
			620 PM CDT Mon May 6 2024

			The National Weather Service in Norman has issued a

			* Tornado Warning for...
			  Northwestern Blaine County in northwestern Oklahoma...

			* Until 700 PM CDT.
			* At 619 PM CDT, a severe thunderstorm was located near Putnam.

			  IMPACT...Flying debris will be dangerous to those caught without
			           shelter.

			&&

			LAT...LON 3608 9851 3583 9848 3581 9896 3581 9900
			TORNADO...RADAR INDICATED

			$$
			""";

		private const string TwoSegments = """
			WWUS54 KOUN 062332
			SVSOUN

			SEVERE WEATHER STATEMENT
			NATIONAL WEATHER SERVICE NORMAN OK
			632 PM CDT MON MAY 6 2024

			OKC043-062342-
			/O.CAN.KOUN.TO.W.0097.000000T0000Z-240507T0000Z/
			DEWEY OK-
			632 PM CDT MON MAY 6 2024

			...THE TORNADO WARNING FOR DEWEY COUNTY IS CANCELLED...

			$$

			OKC011-070000-
			/O.CON.KOUN.TO.W.0097.000000T0000Z-240507T0000Z/
			BLAINE OK-
			632 PM CDT MON MAY 6 2024

			...A TORNADO WARNING REMAINS IN EFFECT FOR BLAINE COUNTY...

			LAT...LON 3608 9851

			$$
			""";

		[Fact]
		public void ANewWarning_ReadsFromAfterItsHeading_ToTheComputerPart()
		{
			var bulletin = WarningBulletin.Parse(NewWarning.Replace("\n", "\r\r\n"), "OUN.TO.W.97")!;

			Assert.Equal("Blaine, OK; Dewey, OK", bulletin.Area);
			Assert.Equal(new DateTimeOffset(2024, 5, 7, 0, 0, 0, TimeSpan.Zero), bulletin.Until);
			Assert.StartsWith("The National Weather Service in Norman has issued a", bulletin.Text);
			Assert.EndsWith("IMPACT...Flying debris will be dangerous to those caught without\nshelter.", bulletin.Text);
			// Two bullets with no blank line between them still read as two paragraphs.
			Assert.Contains("* Until 700 PM CDT.\n\n* At 619 PM", bulletin.Text);
		}

		[Fact]
		public void AStatementThatEndsItInOneCounty_ReadsThePartWhereItGoesOn()
		{
			var bulletin = WarningBulletin.Parse(TwoSegments, "OUN.TO.W.97")!;

			Assert.Equal("...A TORNADO WARNING REMAINS IN EFFECT FOR BLAINE COUNTY...", bulletin.Text);
			Assert.Equal("Blaine, OK", bulletin.Area);
		}

		[Fact]
		public void CountyCodes_ReadAsNames_OverSeveralLines_InSeveralStates_AndAsRanges()
		{
			Assert.Equal("Benson, ND; Eddy, ND; Clay, MN", CountyNames.Area(["NDC005-027-", "MNC027-210430-"]));
			Assert.Equal("Blaine, OK; Bryan, OK; Caddo, OK", CountyNames.Area(["OKC011>015-070000-"]));
			Assert.Equal("Orleans, LA; City of Richmond, VA", CountyNames.Area(["LAC071-VAC760-070000-"]));
			// Waters and forecast zones have no county.
			Assert.Equal("", CountyNames.Area(["GMZ335-355-070000-"]));
		}

		[Fact]
		public void AMarineWarning_IsWhereItsOwnWordsSay()
		{
			var raw = NewWarning.Replace("OKC011-043-", "GMZ335-").Replace("Tornado Warning for", "Special Marine Warning for")
				.Replace("Northwestern Blaine County in northwestern Oklahoma...", "Galveston Bay...");

			Assert.Equal("Galveston Bay", WarningBulletin.Parse(raw, "OUN.TO.W.97")!.Area);
		}

		[Fact]
		public void NothingToRead_IsNull()
		{
			Assert.Null(WarningBulletin.Parse(null, "OUN.TO.W.97"));
			Assert.Null(WarningBulletin.Parse("  \n ", "OUN.TO.W.97"));
		}

		private static PastWarningClick Click(string phenom, string product, string key) =>
			PastWarningClick.From(new Dictionary<string, object>
			{
				["phenom"] = phenom, ["prod_type"] = product, ["vtec_key"] = key, ["sent"] = "2024-05-06T23:20:00+00:00",
				["product_id"] = "202405062320-KOUN-WFUS54-TOROUN", ["threat"] = "",
			})!;

		[Fact]
		public void TheCard_WaitsForTheText_ThenCarriesIt_WithThePlaceAndTheEnd()
		{
			var click = Click("TO", "Tornado Warning", "OUN.TO.W.97");

			var waiting = AlertPopup.ForPast(click, null, AlertPopup.GettingText);
			Assert.Equal("TOR", waiting.Title);
			Assert.Equal(AlertPopup.GettingText, waiting.Body);
			Assert.True(waiting.CanDock);

			var complete = AlertPopup.ForPast(click, WarningBulletin.Parse(NewWarning, "OUN.TO.W.97"), AlertPopup.NoText);
			Assert.Equal("TOR - Blaine, OK +1 more", complete.Title);
			Assert.StartsWith("The National Weather Service in Norman", complete.Body);
			Assert.StartsWith("Until ", complete.BandLines[1].Text);
			Assert.Equal("OUN.TO.W.97", complete.BandLines[1].EndText);

			Assert.Equal(AlertPopup.NoText, AlertPopup.ForPast(click, null, AlertPopup.NoText).Body);
		}

		[Fact]
		public void ALiveWarningOrAWatch_IsNotAPastWarning()
		{
			Assert.Null(PastWarningClick.From(new Dictionary<string, object> { ["phenom"] = "TO", ["vtec_key"] = "OUN.TO.W.97" }));
		}

		[Fact]
		public void ThePastWarningsFile_NamesEachVersionsBulletin()
		{
			var rows = IemShapefile.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "iem-warnings-TSA-20240507.zip")));
			var (json, _) = PastAlertService.Build(rows, new DateTimeOffset(2024, 5, 7, 2, 0, 0, TimeSpan.Zero),
				new DateTimeOffset(2024, 5, 7, 3, 30, 0, TimeSpan.Zero), watches: false);

			var barnsdall = JsonDocument.Parse(json).RootElement.GetProperty("features").EnumerateArray()
				.Select(f => f.GetProperty("properties"))
				.Where(p => p.GetProperty("vtec_key").GetString() == "TSA.TO.W.47").ToList();
			Assert.Equal(4, barnsdall.Count);
			// Each version was drawn by its own bulletin.
			Assert.Equal(4, barnsdall.Select(p => p.GetProperty("product_id").GetString()).Distinct().Count());
			Assert.All(barnsdall, p => Assert.Contains("-KTSA-", p.GetProperty("product_id").GetString()));
			Assert.All(barnsdall, p => Assert.Equal("Tornado Warning", p.GetProperty("prod_type").GetString()));
		}
	}
}
