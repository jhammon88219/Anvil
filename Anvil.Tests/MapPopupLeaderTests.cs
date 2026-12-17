using System.Collections.Generic;
using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The line from a dragged map card to its warning or report: it starts on the card's edge, stops at the warning's outline
	/// (or short of the dot), ends at the pane's edge, and is gone while the card covers what it points at.
	/// </summary>
	public class MapPopupLeaderTests
	{
		private static readonly ScreenBox Pane = new(0, 0, 1000, 800);

		// 100 wide, 60 tall, middle at 150, 130.
		private static readonly ScreenBox Card = new(100, 100, 200, 160);

		private static IReadOnlyList<IReadOnlyList<(double X, double Y)>> Square(double left, double top, double right, double bottom) =>
			[[(left, top), (right, top), (right, bottom), (left, bottom)]];

		[Fact]
		public void ItRunsFromTheCardsEdge_ToTheOutline_NotIntoTheWarning()
		{
			var line = MapPopupLeader.ToOutline(Card, (500, 130), Square(400, 50, 600, 250), Pane);

			Assert.Equal(((200, 130), (400, 130)), line);
		}

		[Fact]
		public void ADentedWarning_IsMetAtItsFirstSide()
		{
			// Two prongs reaching left to 300, the dent between them in to 450; the line runs along the dent's height.
			IReadOnlyList<IReadOnlyList<(double X, double Y)>> rings =
				[[(300, 50), (600, 50), (600, 250), (300, 250), (300, 200), (450, 200), (450, 100), (300, 100)]];

			Assert.Equal((450, 130), MapPopupLeader.ToOutline(Card, (500, 130), rings, Pane)!.Value.To);
		}

		[Fact]
		public void NoLine_WhileTheCardCoversTheSpot_OrItsEdgeIsInsideTheWarning()
		{
			Assert.Null(MapPopupLeader.ToOutline(Card, (150, 130), Square(50, 50, 250, 250), Pane));
			Assert.Null(MapPopupLeader.ToOutline(Card, (500, 130), Square(50, 50, 600, 250), Pane));
		}

		[Fact]
		public void AWarningThatMovedOffTheClickedSpot_IsMetAtItsNearestSide()
		{
			var line = MapPopupLeader.ToOutline(Card, (500, 130), Square(700, 100, 900, 200), Pane);

			Assert.Equal(((200, 130), (700, 130)), line);
		}

		[Fact]
		public void NoLine_WhileTheWarningIsNotOnTheMap() =>
			Assert.Null(MapPopupLeader.ToOutline(Card, (500, 130), [], Pane));

		[Fact]
		public void AWarningOffTheMap_EndsTheLineAtThePanesEdge()
		{
			var line = MapPopupLeader.ToOutline(Card, (1500, 130), Square(1400, 50, 1600, 250), Pane);

			Assert.Equal(((200, 130), (1000, 130)), line);
		}

		[Fact]
		public void ACardDroppedOverAnotherPane_StillReachesItsWarning_ButNeverPastIt()
		{
			var right = new ScreenBox(300, 0, 1000, 800);

			Assert.Equal((400, 130), MapPopupLeader.ToOutline(Card, (500, 130), Square(400, 50, 600, 250), right)!.Value.To);
			// The warning is up and out of its own pane, and the line there would only cross the other one.
			Assert.Null(MapPopupLeader.ToOutline(Card, (250, -300), Square(200, -400, 290, -200), right));
		}

		[Fact]
		public void AReportsLine_StopsShortOfItsDot_AndIsGoneBesideIt()
		{
			Assert.Equal(((150, 160), (150, 290)), MapPopupLeader.ToPoint(Card, (150, 300), 10, Pane));
			Assert.Null(MapPopupLeader.ToPoint(Card, (205, 130), 10, Pane));
			Assert.Null(MapPopupLeader.ToPoint(Card, (150, 130), 10, Pane));
		}
	}
}
