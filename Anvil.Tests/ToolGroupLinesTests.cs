using System.Linq;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>How Map Tools' groups fall on lines, and when its tools get their names. The widths are its own: networks and map, fit,
	/// north and map as a section, markers and location, inspect and rings.</summary>
	public class ToolGroupLinesTests
	{
		private static readonly double[] MapTools = [76, 104, 68, 68];
		private static readonly int[] Sizes = [2, 3, 2, 2];

		// The room under the title in a section this high: 32 of title, 2 of frame and 4 under the tools are gone.
		private static double Under(double section) => section - 38;

		[Theory]
		[InlineData(40, 1)]
		[InlineData(70, 1)]
		[InlineData(104, 1)]
		[InlineData(106, 2)]
		[InlineData(142, 3)]
		[InlineData(178, 4)]
		public void A_higher_section_fits_more_lines(double section, int lines) =>
			Assert.Equal(lines, ToolGroupLines.Fitting(Under(section), 32, 4));

		[Fact]
		public void A_hair_too_low_still_fits() => Assert.Equal(2, ToolGroupLines.Fitting(Under(105.4), 32, 4));

		[Theory]
		[InlineData(1000, 1, "4")]
		[InlineData(1000, 2, "2 2")]
		[InlineData(1000, 3, "1 1 2")]
		[InlineData(1000, 4, "1 1 1 1")]
		[InlineData(1000, 9, "1 1 1 1")]
		[InlineData(355, 1, "4")]      // still one line, the groups closer together
		[InlineData(354, 1, "2 2")]    // the width asks for another line than the height does
		[InlineData(193, 1, "2 2")]
		[InlineData(192, 1, "1 1 2")]
		[InlineData(148, 1, "1 1 1 1")]
		[InlineData(20, 1, "1 1 1 1")]
		public void Whole_groups_are_shared_out_in_order(double room, int asked, string counts)
		{
			var lines = ToolGroupLines.Of(MapTools, room, 21, 13, asked);
			Assert.Equal(counts, string.Join(" ", lines.Select(l => l.Count)));
			Assert.Equal(Enumerable.Range(0, 4), lines.SelectMany(l => Enumerable.Range(l.First, l.Count)));
		}

		[Theory]
		[InlineData(1000, 1, 21)]
		[InlineData(379, 1, 21)]
		[InlineData(367, 1, 17)]
		[InlineData(355, 1, 13)]
		[InlineData(196, 2, 16)]
		public void The_gaps_give_way_first_and_are_the_same_on_every_line(double room, int asked, double gap) =>
			Assert.All(ToolGroupLines.Of(MapTools, room, 21, 13, asked), l => Assert.Equal(gap, l.Gap, 3));

		[Fact]
		public void Nothing_is_no_line_and_one_group_is_one()
		{
			Assert.Empty(ToolGroupLines.Of([], 100, 21, 13, 1));
			Assert.Equal(new ToolGroupLine(0, 1, 21), ToolGroupLines.Of([32], 100, 21, 13, 3).Single());
		}

		[Theory]
		[InlineData(360, 225, 2)]
		[InlineData(360, 223, 0)]
		[InlineData(300, 225, 2)]
		[InlineData(298, 225, 0)]    // too narrow for two, and too low for one under the other
		[InlineData(298, 353, 1)]
		[InlineData(145, 351, 0)]
		[InlineData(360, 900, 2)]
		public void The_names_come_when_every_tool_can_have_one(double width, double section, int across) =>
			Assert.Equal(across, ToolGroupLines.NamesAcross(width, Under(section), Sizes, 32, 9, 300));
	}
}
