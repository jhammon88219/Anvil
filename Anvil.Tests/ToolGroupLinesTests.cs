using System.Linq;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>How Map Tools' groups fall on lines. The widths are its own: networks, map, fit and north, markers and location, inspect
	/// and rings.</summary>
	public class ToolGroupLinesTests
	{
		private static readonly double[] MapTools = [32, 40, 68, 68, 68];

		[Theory]
		[InlineData(1000, "5")]
		[InlineData(412, "5")]
		[InlineData(348, "5")]    // still one line, the groups closer together
		[InlineData(347, "4 1")]
		[InlineData(224, "3 2")]
		[InlineData(184, "2 2 1")]
		[InlineData(76, "1 1 1 1 1")]
		[InlineData(20, "1 1 1 1 1")]
		public void Whole_groups_go_to_the_next_line(double room, string counts)
		{
			var lines = ToolGroupLines.Of(MapTools, room, 34, 18);
			Assert.Equal(counts, string.Join(" ", lines.Select(l => l.Count)));
			Assert.Equal(Enumerable.Range(0, 5), lines.SelectMany(l => Enumerable.Range(l.First, l.Count)));
		}

		[Theory]
		[InlineData(1000, 34)]
		[InlineData(412, 34)]
		[InlineData(376, 25)]
		[InlineData(348, 18)]
		public void On_one_line_the_gaps_give_way_first(double room, double gap) =>
			Assert.Equal(gap, ToolGroupLines.Of(MapTools, room, 34, 18).Single().Gap, 3);

		[Fact]
		public void Nothing_is_no_line_and_one_group_is_one()
		{
			Assert.Empty(ToolGroupLines.Of([], 100, 34, 18));
			Assert.Equal(new ToolGroupLine(0, 1, 34), ToolGroupLines.Of([32], 100, 34, 18).Single());
		}
	}
}
