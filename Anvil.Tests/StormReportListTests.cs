using System.IO;
using System.Linq;
using Anvil.Models;
using Anvil.Services;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The Storm reports LIST: row wording (mirrors storm-reports.js magText), newest-first over the CONVECTIVE
	/// day, counts taken from the same list, and a cache file read back into rows.
	/// </summary>
	public class StormReportListTests
	{
		private static StormReportItem R(string kind, string time, string mag = "UNK", string loc = "X", string st = "KS") =>
			new(kind, 38, -99, time, mag, loc, "Pawnee", st);

		[Fact]
		public void RowWording_MatchesThePopup()
		{
			var t = R("torn", "2049", "2", "3 SSW Ash Valley");
			Assert.Equal("20:49Z", t.TimeText);
			Assert.Equal("3 SSW Ash Valley, KS", t.Place);
			Assert.Equal("EF2", t.MagText);
			Assert.Equal("65 mph", R("wind", "1812", "65").MagText);
			Assert.Equal("1.75 in", R("hail", "0105", "175").MagText);
			Assert.Equal("01:05Z", R("hail", "105").TimeText);
			Assert.Equal(string.Empty, R("torn", "1600").MagText);   // UNK says nothing
		}

		// The native map's card for a dot: the same wording as storm-reports.js popupContent.
		[Fact]
		public void Popup_WordsAReportLikeTheMapLibrePopup()
		{
			var properties = new System.Collections.Generic.Dictionary<string, object>
			{
				["kind"] = "torn", ["time"] = "2049", ["mag"] = "2", ["loc"] = "3 SSW Ash Valley",
				["county"] = "Pawnee", ["st"] = "KS", ["com"] = "Tornado crossed the highway.",
			};

			var popup = StormReportPopup.For(properties, day: null);

			Assert.Equal("Tornado · EF2", popup.Title);
			Assert.Equal("#E51919", popup.ChipColor);
			Assert.True(popup.ChipIsRound);
			Assert.Equal(new[] { "3 SSW Ash Valley, Pawnee Co., KS", "20:49Z" }, popup.Facts.Select(f => f.Text));
			Assert.All(popup.Facts, f => Assert.True(f.IsPlain));
			Assert.Equal("Tornado crossed the highway.", popup.Body);
			Assert.False(popup.HasSource);
		}

		[Fact]
		public void Popup_LeavesOutWhatTheReportLacks()
		{
			var popup = StormReportPopup.For(new System.Collections.Generic.Dictionary<string, object> { ["kind"] = "hail", ["mag"] = "UNK" }, day: null);

			Assert.Equal("Hail", popup.Title);
			Assert.Empty(popup.Facts);
			Assert.False(popup.HasBody);
		}

		[Fact]
		public void Newest_IsOverTheConvectiveDay_SoEarlyMorningIsNewest()
		{
			var rows = StormReportsViewModel.Newest(new[] { R("torn", "1600"), R("wind", "0105"), R("hail", "2330"), R("wind", "1200") });
			Assert.Equal(new[] { "0105", "2330", "1600", "1200" }, rows.Select(r => r.Time));
		}

		[Fact]
		public void Sync_EditsInPlace_AndLeavesAnUnchangedListAlone()
		{
			var a = R("torn", "1600"); var b = R("wind", "1812"); var c = R("hail", "2049");
			var rows = new System.Collections.ObjectModel.ObservableCollection<StormReportRow>(new[] { new StormReportRow(b, true), new StormReportRow(a, true) });
			var first = rows[0];
			var edits = 0;
			rows.CollectionChanged += (_, _) => edits++;
			void Sync(params StormReportItem[] target) => RowSync.Sync(rows, target, r => r.Report, r => new StormReportRow(r, true));

			Sync(b with { }, a with { });                                         // a refresh with nothing new
			Assert.Equal(0, edits);

			Sync(c, b, a);                                                        // one new report on top
			Assert.Equal(1, edits);
			Assert.Equal(new[] { c, b, a }, rows.Select(r => r.Report));
			Assert.Same(first, rows[1]);                                          // a kept row keeps its object

			Sync(a, c);                                                           // a report gone + reorder
			Assert.Equal(new[] { a, c }, rows.Select(r => r.Report));
		}

		[Fact]
		public void Counts_ComeFromTheList()
		{
			var result = StormReportService.Found(new[] { R("torn", "1600"), R("torn", "2049"), R("wind", "1812"), R("zzz", "1300") });
			Assert.Equal((2, 1, 0), (result.Tornado, result.Wind, result.Hail));
			Assert.Equal(4, result.Reports!.Count);                      // an odd kind lists but counts nowhere, as before
		}

		[Fact]
		public void ReadItems_ReadsBackWhatTheWriterWrites()
		{
			var path = Path.GetTempFileName();
			try
			{
				File.WriteAllText(path, """
					{"type":"FeatureCollection","features":[
					 {"type":"Feature","geometry":{"type":"Point","coordinates":[-80.48,25.05]},
					  "properties":{"kind":"torn","time":"1600","mag":"UNK","loc":"2 SW Rock Harbor","county":"FLC087","st":"FL","com":"…"}},
					 {"type":"Feature","geometry":null,"properties":{"kind":"wind"}}]}
					""");
				var row = Assert.Single(StormReportService.ReadItems(path));
				Assert.Equal(("torn", 25.05, -80.48, "2 SW Rock Harbor, FL"), (row.Kind, row.Lat, row.Lon, row.Place));
			}
			finally
			{
				File.Delete(path);
			}
		}
	}
}
