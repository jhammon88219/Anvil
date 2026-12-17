using Anvil.Models;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// The stops of a clicked warning's or report's text, in the pane and on the map's card: all of it, any height down to four
	/// lines, the header alone, closed. And where a card opens: above its warning, or beside it when it would be cut off there.
	/// </summary>
	public class DetailsHeightTests
	{
		// A warning: no facts, 300 px of text.
		private static (double Size, bool Closes) DragWarning(double wanted) => DetailsHeight.Drag(wanted, 0, 300, DetailsHeight.Full);

		[Theory]
		[InlineData(400, DetailsHeight.Full)]
		[InlineData(300, DetailsHeight.Full)]
		[InlineData(200, 200)]
		[InlineData(60, DetailsHeight.LeastText)]
		[InlineData(40, DetailsHeight.HeaderOnly)]
		[InlineData(-20, DetailsHeight.HeaderOnly)]
		public void ADrag_IsFreeDownToFourLines_ThenSnapsToTheHeader(double wanted, double size) =>
			Assert.Equal((size, false), DragWarning(wanted));

		[Fact]
		public void PastTheHeader_LettingGoCloses() => Assert.True(DragWarning(-25).Closes);

		[Fact]
		public void AReportsFacts_AreNotPartOfTheSize()
		{
			Assert.Equal((120, false), DetailsHeight.Drag(170, 50, 300, DetailsHeight.Full));
			Assert.Equal(170, DetailsHeight.Shown(120, 50, 500));
			Assert.Equal((DetailsHeight.HeaderOnly, false), DetailsHeight.Drag(50, 50, 300, DetailsHeight.Full));
			Assert.Equal(50, DetailsHeight.Shown(DetailsHeight.HeaderOnly, 50, 500));
		}

		[Fact]
		public void AShortText_HasOnlyTheTwoStops()
		{
			Assert.Equal((DetailsHeight.HeaderOnly, false), DetailsHeight.Drag(10, 0, 40, DetailsHeight.Full));
			Assert.Equal((DetailsHeight.Full, false), DetailsHeight.Drag(25, 0, 40, DetailsHeight.HeaderOnly));
		}

		[Fact]
		public void WithNoText_ADragKeepsTheRememberedSize() =>
			Assert.Equal((200, false), DetailsHeight.Drag(40, 50, 50, 200));

		[Fact]
		public void FullHeight_IsAsMuchAsThereIsRoomFor_ButNeverCutsTheFacts()
		{
			Assert.Equal(500, DetailsHeight.Shown(DetailsHeight.Full, 50, 500));
			Assert.Equal(180, DetailsHeight.Shown(400, 50, 180));
			Assert.Equal(50, DetailsHeight.Shown(DetailsHeight.Full, 50, 20));
		}

		private static readonly ScreenBox OpenMap = new(300, 60, 1300, 860);

		[Fact]
		public void ACardWithNoRoomAbove_GoesBeside_OnTheSideWithMoreMap()
		{
			Assert.False(MapPopupPlace.Fits(new ScreenBox(400, 20, 800, 400), OpenMap));
			Assert.Equal((628, 100), MapPopupPlace.Beside(new ScreenBox(500, 200, 600, 400), (550, 300), 400, 400, OpenMap));
			Assert.Equal((572, 100), MapPopupPlace.Beside(new ScreenBox(1000, 200, 1100, 400), (1050, 300), 400, 400, OpenMap));
			Assert.Equal((588, 100), MapPopupPlace.Beside(null, (550, 300), 400, 400, OpenMap));
		}

		[Fact]
		public void ByAWarningTooWideForIt_TheCardGoesBesideTheSpot_OnTheOpenMap()
		{
			Assert.Equal((838, 60), MapPopupPlace.Beside(new ScreenBox(350, 70, 1250, 200), (800, 80), 400, 400, OpenMap));
			Assert.Equal((300, 60), MapPopupPlace.Beside(new ScreenBox(500, 200, 1250, 400), (600, 300), 1200, 900, OpenMap));
		}
	}
}
