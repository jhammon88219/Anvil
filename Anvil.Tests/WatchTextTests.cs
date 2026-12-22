using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// A click on a watch: which one it is (WatchClick), SPC's text and probabilities (WatchBulletin, WatchProbabilities), the card
	/// made of them (WatchPopup), and the one line round its counties (WatchOutline). The bulletins are real ones, whole: tornado
	/// watch 191 of 2013 (Moore, all capitals), 189 of 2024 (PDS) and severe thunderstorm watch 726 of 2024 (coastal waters).
	/// </summary>
	public class WatchTextTests
	{
		private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

		private static DateTimeOffset Z(int y, int mo, int d, int h, int mi) => new(y, mo, d, h, mi, 0, TimeSpan.Zero);

		private static readonly DateTimeOffset Issued191 = Z(2013, 5, 20, 18, 10);
		private static readonly DateTimeOffset Issued189 = Z(2024, 5, 6, 19, 0);

		private static WatchText Text(string watch, DateTimeOffset issued) =>
			new(issued, Fixture($"watch-{watch}-sel.txt"), Fixture($"watch-{watch}-wwp.txt"));

		private static WatchClick Past(string phenom, string key) => WatchClick.From("past",
			new Dictionary<string, object> { ["phenom"] = phenom, ["key"] = key, ["t0"] = 1369073400000L, ["t1"] = 1369105200000L })!;

		[Fact]
		public void APastWatch_IsKnownByItsKey_AndALiveOneByItsNumber()
		{
			var past = Past("TO", "TO.A.191.2013");
			Assert.Equal((191, 2013), (past.Number, past.Year));
			Assert.Equal(Issued191, past.Issued);

			var live = WatchClick.From("now", new Dictionary<string, object>
				{ ["phenom"] = "SV", ["event"] = "0730", ["wfo"] = "KLUB", ["expiration"] = "2026-12-22T20:00:00-06:00" })!;
			Assert.Equal(730, live.Number);
			Assert.Null(live.Year);
			Assert.Equal(Z(2026, 12, 23, 2, 0), live.Until);
		}

		[Fact]
		public void AFloodWatchOrAWarning_IsNotAWatchToRead()
		{
			Assert.Null(WatchClick.From("past", new Dictionary<string, object> { ["phenom"] = "FA", ["key"] = "OUN.FA.A.8.2026" }));
			Assert.Null(WatchClick.From("now", new Dictionary<string, object> { ["phenom"] = "FA", ["event"] = "0008" }));
			Assert.Null(WatchClick.From("past", new Dictionary<string, object> { ["phenom"] = "TO", ["key"] = "OUN.TO.W.24.2024" }));
		}

		[Fact]
		public void EveryCountyOfAWatch_IsPartOfIt()
		{
			var mark = Past("TO", "TO.A.191.2013").Mark;
			Assert.True(mark.IsPart(new Dictionary<string, object> { ["phenom"] = "TO", ["key"] = "TO.A.191.2013", ["t0"] = 5L }));
			Assert.False(mark.IsPart(new Dictionary<string, object> { ["phenom"] = "TO", ["key"] = "TO.A.192.2013" }));
		}

		[Fact]
		public void TheText_ListsAreasAndThreats_AndJoinsWrappedLines()
		{
			var bulletin = WatchBulletin.Parse(Fixture("watch-2013-0191-sel.txt"), Issued191)!;

			Assert.StartsWith("THE NWS STORM PREDICTION CENTER HAS ISSUED A\n\n* TORNADO WATCH FOR PORTIONS OF\n- NORTHWEST ARKANSAS\n- CENTRAL AND EASTERN OKLAHOMA\n- NORTHWEST TEXAS\n\n", bulletin.Text);
			Assert.Contains("\n- NUMEROUS LARGE HAIL EVENTS LIKELY WITH A FEW VERY LARGE HAIL EVENTS TO 4 INCHES IN DIAMETER POSSIBLE\n", bulletin.Text);
			Assert.Contains("FROM 110 PM UNTIL 1000 PM CDT.", bulletin.Text);
			// Its discussion comes after the "&&", between two parts that are not for reading.
			Assert.Contains("\n\nDISCUSSION...RAPID INTENSE STORM DEVELOPMENT", bulletin.Text);
			Assert.DoesNotContain("AVIATION", bulletin.Text);
			Assert.DoesNotContain("&&", bulletin.Text);
			Assert.DoesNotContain("SEL1", bulletin.Text);
		}

		[Fact]
		public void TheEndAndTheStates_AreInItsCodes()
		{
			var moore = WatchBulletin.Parse(Fixture("watch-2013-0191-sel.txt"), Issued191)!;
			Assert.Equal(Z(2013, 5, 21, 3, 0), moore.Until);
			Assert.Equal("AR, OK, TX", moore.States);
			Assert.False(moore.IsParticularlyDangerous);

			// "NCZ000-SCZ000-CWZ000-292200-": CW is the coastal waters.
			var coast = WatchBulletin.Parse(Fixture("watch-2024-0726-sel.txt"), Z(2024, 12, 29, 14, 45))!;
			Assert.Equal("NC, SC", coast.States);
			Assert.Equal(Z(2024, 12, 29, 22, 0), coast.Until);
		}

		[Fact]
		public void AWatchOverTheEndOfAMonth_EndsInTheNext()
		{
			var raw = Fixture("watch-2013-0191-sel.txt").Replace("-210300-", "-010300-");
			Assert.Equal(Z(2013, 6, 1, 3, 0), WatchBulletin.Parse(raw, Z(2013, 5, 31, 18, 10))!.Until);
		}

		[Fact]
		public void TheProbabilities_AreAsPrinted_WithoutLeadingZeros()
		{
			var pds = WatchProbabilities.Parse(Fixture("watch-2024-0189-wwp.txt"))!;
			Assert.Equal(new WatchProbabilities(">95%", "90%", "EF2+", "70%", "60%", "80%", "80%"), pds);
			Assert.Equal("F2+", WatchProbabilities.Parse(Fixture("watch-2013-0191-wwp.txt"))!.StrongScale);
			var weak = WatchProbabilities.Parse(Fixture("watch-2024-0726-wwp.txt"))!;
			Assert.Equal(("5%", "<5%"), (weak.StrongTornadoes, weak.Hail));
			Assert.Null(WatchProbabilities.Parse(""));
			Assert.Null(WatchProbabilities.Parse("PROB OF 2 OR MORE TORNADOES : 40%"));
		}

		[Fact]
		public void TheCard_HasTheNumber_TheDanger_AndTheProbabilities()
		{
			var click = Past("TO", "TO.A.189.2024");
			var card = WatchPopup.For(click, Text("2024-0189", Issued189));

			Assert.Equal("Tornado watch 189", card.Title);
			Assert.Equal("PDS", card.BandLines[0].EndText);
			Assert.Equal("KS, OK, TX", card.BandLines[1].EndText);
			Assert.Equal(["Tornado", "Wind", "Hail"], card.Facts.Select(f => f.Label));
			Assert.Equal(">95% for 2 or more, 90% for a strong one (EF2+)", card.Facts[0].Text);
			Assert.True(card.CanDock);
			Assert.Equal(click.Mark, card.Mark);
		}

		[Fact]
		public void TheCard_SaysSo_WhenThereIsNoText()
		{
			var click = Past("SV", "SV.A.12.1999");

			Assert.Equal(WatchPopup.GettingText, WatchPopup.Waiting(click).Body);
			Assert.Equal(WatchPopup.NoText, WatchPopup.For(click, null).Body);
			var old = WatchPopup.For(click, new WatchText(Issued191, "", ""));
			Assert.Equal(WatchPopup.NotArchived, old.Body);
			Assert.False(old.HasFacts);
			Assert.Equal("Severe thunderstorm watch 12", old.Title);
		}

		[Fact]
		public void TheYearsList_NamesTheTwoProducts()
		{
			const string list = """
				{"events": [
				{"year": 2006, "num": 1, "type": "TOR", "issue": "2006-01-01T23:15:00Z", "product_id_sel": "200601012315-KWNS-WWUS20-SEL1", "product_id_wwp": null},
				{"year": 2006, "num": 2, "type": "SVR", "issue": "2006-01-02T10:00:00Z", "product_id_sel": null, "product_id_wwp": null}]}
				""";

			Assert.Equal(new PastAlertService.ListedWatch(Z(2006, 1, 1, 23, 15), "200601012315-KWNS-WWUS20-SEL1", ""), PastAlertService.ParseWatchList(list, 1));
			Assert.Equal("", PastAlertService.ParseWatchList(list, 2)!.BulletinId);
			Assert.Null(PastAlertService.ParseWatchList(list, 3));
			Assert.ThrowsAny<Exception>(() => PastAlertService.ParseWatchList("<html>busy</html>", 1));
		}

		// Unit squares, as counties.
		private static (int, int)[] County(int x, int y) => [(x, y), (x + 1, y), (x + 1, y + 1), (x, y + 1)];

		[Fact]
		public void NeighbouringCounties_HaveOneLineRoundThem()
		{
			// The second is drawn the other way round, and the first is there twice.
			var outer = Assert.Single(WatchOutline.Outer<(int, int)>([County(0, 0), County(1, 0).Reverse().ToArray(), County(0, 0)]));

			Assert.Equal([(0, 0), (0, 1), (1, 0), (1, 1), (2, 0), (2, 1)], outer.Order());
			AssertClosed(outer);
		}

		[Fact]
		public void PartsAndHoles_HaveTheirOwnLines()
		{
			// A ring of eight counties round a gap, and one on its own.
			var counties = (from x in Enumerable.Range(0, 3) from y in Enumerable.Range(0, 3) where (x, y) != (1, 1) select County(x, y))
				.Append(County(10, 10)).ToArray();
			var outer = WatchOutline.Outer<(int, int)>(counties);

			Assert.Equal([4, 4, 12], outer.Select(r => r.Count).Order());
			Assert.All(outer, AssertClosed);
			Assert.Empty(WatchOutline.Outer<(int, int)>([]));
		}

		// Moore's watch, the 34 counties of it that Norman's office had: every border between two of them is gone.
		[Fact]
		public void ARealWatch_IsOneLine()
		{
			var rings = IemShapefile.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "iem-watches-OUN-20130520.zip")))
				.Where(r => r.Fields["PHENOM"] == "TO")
				.SelectMany(r => r.Polygons).SelectMany(p => p)
				.Select(ring => (IReadOnlyList<(double, double)>)ring.Select(p => (p[0], p[1])).SkipLast(1).ToArray()).ToArray();
			var outer = WatchOutline.Outer(rings);

			Assert.Equal(36, rings.Length); // two of the counties have an island
			Assert.InRange(outer.Count, 1, 3);
			Assert.True(outer.Sum(r => r.Count) < rings.Sum(r => r.Count) / 2);
		}

		// Each point is one step from the next, the last from the first.
		private static void AssertClosed(IReadOnlyList<(int X, int Y)> ring)
		{
			for (var i = 0; i < ring.Count; i++)
			{
				var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
				Assert.Equal(1, Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y));
			}
		}
	}
}
