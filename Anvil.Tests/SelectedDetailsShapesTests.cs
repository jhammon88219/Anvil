using System;
using System.Collections.Generic;
using Anvil.Models;
using DragDock;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>What Selected Details shows at each size (canvas row 23), and the words the small ones take from a popup.</summary>
	public class SelectedDetailsShapesTests
	{
		// A whole section of this height, and a whole strip.
		private static SelectedDetailsShape Section(double height, bool band = true, double width = 380, bool details = true) =>
			SelectedDetailsShapes.For(DockViewSize.In(DockShape.Section, width, height), details, band);

		private static SelectedDetailsShape Strip(double width, double height, bool details, bool band) =>
			SelectedDetailsShapes.For(DockViewSize.In(DockShape.Strip, width, height), details, band);

		[Theory]
		[InlineData(70, SelectedDetailsShape.Line)]
		[InlineData(94.9, SelectedDetailsShape.Line)]
		[InlineData(96, SelectedDetailsShape.ShortHeading)]
		[InlineData(95.6, SelectedDetailsShape.ShortHeading)] // a share that comes out a hair small
		[InlineData(110, SelectedDetailsShape.Heading)]
		[InlineData(149, SelectedDetailsShape.Text)]
		[InlineData(148, SelectedDetailsShape.Heading)]
		[InlineData(400, SelectedDetailsShape.Text)]
		public void A_warning_shows_more_with_height(double height, SelectedDetailsShape shape)
		{
			Assert.Equal(shape, Section(height));
		}

		[Fact]
		public void Without_a_band_the_facts_come_as_soon_as_there_is_more_than_a_line()
		{
			Assert.Equal(SelectedDetailsShape.Line, Section(70, band: false));
			Assert.Equal(SelectedDetailsShape.Text, Section(96, band: false));
			Assert.Equal(SelectedDetailsShape.Beside, Section(96, band: false, width: 640));
		}

		[Fact]
		public void Wide_the_text_goes_beside_the_heading_once_the_heading_fits()
		{
			Assert.Equal(SelectedDetailsShape.LineWide, Section(70, width: 640));
			Assert.Equal(SelectedDetailsShape.ShortHeading, Section(96, width: 640));
			Assert.Equal(SelectedDetailsShape.Beside, Section(110, width: 640));
			Assert.Equal(SelectedDetailsShape.Beside, Section(500, width: 640));
			Assert.Equal(SelectedDetailsShape.Text, Section(500, width: 630));
		}

		[Fact]
		public void A_strip_is_one_line_whatever_its_height()
		{
			Assert.Equal(SelectedDetailsShape.Line, Strip(380, 40, details: true, band: true));
			Assert.Equal(SelectedDetailsShape.LineWide, Strip(640, 69, details: true, band: false));
			Assert.Equal(SelectedDetailsShape.EmptyLine, Strip(1136, 69, details: false, band: false));
		}

		[Fact]
		public void Empty_has_a_short_hint_only_where_one_line_fits()
		{
			Assert.Equal(SelectedDetailsShape.EmptyLine, Section(70, details: false));
			Assert.Equal(SelectedDetailsShape.Empty, Section(96, details: false));
			Assert.Equal(SelectedDetailsShape.Empty, Section(300, details: false, width: 1100));
		}

		[Theory]
		[InlineData(0, 16)]
		[InlineData(31.5, 32)]
		[InlineData(47, 48)]
		[InlineData(46, 32)]
		[InlineData(100, 96)]
		public void Only_whole_lines_show(double room, double view) => Assert.Equal(view, SelectedDetailsShapes.WholeLines(room));

		[Fact]
		public void A_warning_in_one_line()
		{
			var warning = new MapPopup("TOR - Cleveland, OK", "#FF0000", false, [], Body: "First line.\n\nSecond.")
			{
				BandFill = "#610000", BandInk = "#FF0000",
				BandLines = [new("Issued 3:42 PM", "Considerable"), new("Until 4:15 PM", "OUN.TO.W.12")],
			};
			Assert.Equal("Until 4:15 PM", warning.KeyText);
			Assert.Equal(new MapPopupBandLine("Issued 3:42 PM · until 4:15 PM", "Considerable"), warning.ShortBandLine);
			Assert.Equal(new[] { "Issued 3:42 PM", "Until 4:15 PM", "Considerable" }, Split(warning.WideFacts));
			Assert.Equal("First line. Second.", warning.WideBody);

			// PastCast's before its text came: no end time yet.
			var waiting = warning with { BandLines = [new("Issued 3:42 PM"), new("", "OUN.TO.W.12")] };
			Assert.Equal("Issued 3:42 PM", waiting.KeyText);
			Assert.Equal(new MapPopupBandLine("Issued 3:42 PM"), waiting.ShortBandLine);
		}

		[Fact]
		public void Anything_else_in_one_line()
		{
			var cell = new MapPopup("Cell K4", "#FF0000", true, [new("Mesocyclone", "Rotation"), new("70% severe", "Hail"), new("VIL 58", "Core"), new("from 240°", "Motion")]);
			Assert.Equal("Mesocyclone", cell.KeyText);
			Assert.Equal(new[] { "Mesocyclone", "70% severe", "VIL 58" }, Split(cell.WideFacts));

			// Another product at the same spot is not this one's fact.
			var zone = new MapPopup("Hurricane Warning", "#DC143C", false, [new("Storm Surge Watch", ChipColor: "#DB7FF7")]);
			Assert.Equal(("", ""), (zone.KeyText, zone.WideFacts));
		}

		[Fact]
		public void A_storm_report_leads_with_its_time_not_its_place()
		{
			var report = StormReportPopup.For(new Dictionary<string, object> { ["kind"] = "hail", ["time"] = "2014", ["mag"] = "175", ["loc"] = "2 SE Norman", ["st"] = "OK" }, null);
			Assert.Equal("20:14Z", report.KeyText);
		}

		private static string[] Split(string text) => text.Split("  ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
	}
}
