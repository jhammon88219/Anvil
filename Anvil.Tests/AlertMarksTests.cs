using System.Collections.Generic;
using System.Linq;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>What the map's hover and selected looks go by: which warnings can be read, and when two marks are one thing.</summary>
	public class AlertMarksTests
	{
		private static Dictionary<string, object> Past(string key, string product) =>
			new() { ["phenom"] = "TO", ["vtec_key"] = key, ["product_id"] = product };

		[Fact]
		public void OnlyAWarningThatCanBeRead_HasAMark()
		{
			Assert.NotNull(WarningMark.From("now", new Dictionary<string, object> { ["phenom"] = "SV", ["cap_id"] = "urn:1", ["description"] = "Text." }));
			Assert.NotNull(WarningMark.From("past", Past("OUN.TO.W.97", "202405062320-KOUN")));
			// The archive has no bulletin for it: the card opens all the same, and says so.
			Assert.NotNull(WarningMark.From("past", Past("OUN.TO.W.97", "")));

			// An earlier run's file with no text, and a watch.
			Assert.Null(WarningMark.From("now", new Dictionary<string, object> { ["phenom"] = "SV", ["cap_id"] = "urn:1", ["description"] = "" }));
			Assert.Null(WarningMark.From("now", new Dictionary<string, object> { ["phenom"] = "TO" }));
		}

		[Fact]
		public void AnUpdatedWarning_IsStillTheSame_UnlessEveryVersionIsDrawn()
		{
			var first = WarningMark.From("past", Past("OUN.TO.W.97", "202405062320-KOUN"))!;
			var update = WarningMark.From("past", Past("OUN.TO.W.97", "202405062332-KOUN"))!;

			Assert.True(first.IsSameWarning(update, sameVersion: false));
			Assert.False(first.IsSameWarning(update, sameVersion: true));
			Assert.False(first.IsSameWarning(WarningMark.From("past", Past("OUN.TO.W.98", "202405062320-KOUN")), sameVersion: false));
			Assert.False(first.IsSameWarning(update with { Source = "now" }, sameVersion: false));
			Assert.False(first.IsSameWarning(null, sameVersion: false));
		}

		[Fact]
		public void WarningsWithNoVtecKey_AreToldApartByTheirMessage()
		{
			WarningMark Live(string id) => WarningMark.From("now", new Dictionary<string, object> { ["cap_id"] = id, ["description"] = "Text." })!;

			Assert.True(Live("urn:1").IsSameWarning(Live("urn:1"), sameVersion: false));
			Assert.False(Live("urn:1").IsSameWarning(Live("urn:2"), sameVersion: false));
		}

		[Fact]
		public void AReport_IsTheSame_AfterItsRemarkWasFilledIn()
		{
			Dictionary<string, object> Report(string remark) =>
				new() { ["kind"] = "torn", ["time"] = "2338", ["mag"] = "", ["loc"] = "2 N Hitchcock", ["county"] = "Blaine", ["st"] = "OK", ["com"] = remark };

			var mark = ReportMark.From(Report("TOR"));
			Assert.Equal(mark, ReportMark.From(Report("A tornado was seen by a trained spotter.")));
			// Empty ones are left out: a file without that property would never match it.
			Assert.Equal(["kind", "time", "loc", "county", "st"], mark.Properties().Select(p => p.Key));
		}
	}
}
