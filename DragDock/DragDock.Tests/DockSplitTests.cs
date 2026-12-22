using Xunit;

namespace DragDock.Tests
{
	/// <summary>The handle between two docked sections: where a section stops, and who gives up the space.</summary>
	public class DockSplitTests
	{
		[Theory]
		[InlineData(200, 200)]   // free between the stops
		[InlineData(900, 400)]   // no further than the room
		[InlineData(60, 92)]     // held at its least
		[InlineData(46, 92)]     // half of its least still shows it
		[InlineData(45, 0)]      // under half: shut to the title row
		[InlineData(-50, 0)]
		public void ASectionStopsAtItsLeastAndThenShuts(double wanted, double expected) =>
			Assert.Equal(expected, DockSplit.Stop(wanted, 92, 400));

		[Fact]
		public void WithNoRoomAtAllItStillOpensAtItsLeast() => Assert.Equal(92, DockSplit.Stop(100, 92, 20));

		[Fact]
		public void TheNeighbourGivesFirstThenTheRestOfThePane()
		{
			Assert.Equal(150 + 170 + 80, DockSplit.Most(150, neighbour: 200, neighbourLeast: 30, rest: 200, restLeast: 120));
			// A shut neighbour, and a rest already at its least, have nothing to give.
			Assert.Equal(150, DockSplit.Most(150, neighbour: 0, neighbourLeast: 30, rest: 100, restLeast: 120));
		}

		[Fact]
		public void WhatOneTakesTheOtherGives()
		{
			Assert.Equal(140, DockSplit.Yield(200, 30, 60));
			Assert.Equal(260, DockSplit.Yield(200, 30, -60));
		}

		[Fact]
		public void OnlyItsOwnHandleShutsOrOpensANeighbour()
		{
			Assert.Equal(30, DockSplit.Yield(200, 30, 500));
			Assert.Equal(0, DockSplit.Yield(0, 30, -500));
		}
	}
}
