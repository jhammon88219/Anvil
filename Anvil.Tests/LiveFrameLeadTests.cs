using System;
using Anvil.ViewModels;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>When the sweep on the loaded site's key runs.</summary>
	public class LiveFrameLeadTests
	{
		private static readonly DateTimeOffset Due = new(2026, 12, 18, 18, 0, 0, TimeSpan.Zero);

		private static DateTimeOffset At(double seconds) => Due.AddSeconds(seconds);

		private static LiveFrameLead Expecting()
		{
			var lead = new LiveFrameLead();
			lead.Expect(Due);
			return lead;
		}

		[Fact]
		public void ItStartsShortlyBeforeTheFrameIsDue()
		{
			var lead = Expecting();
			Assert.False(lead.IsRunning(At(-60)));
			Assert.Equal(At(-8), lead.NextChangeAt(At(-60)));
			Assert.True(lead.IsRunning(At(-8)));
			Assert.Equal(At(45), lead.NextChangeAt(At(-8)));
		}

		[Fact]
		public void ChecksThatFindNothingDoNotInterruptIt_WhileTheFrameIsDue()
		{
			var lead = Expecting();
			foreach (var stage in new[] { LiveFrameStage.Checking, LiveFrameStage.Unchanged, LiveFrameStage.Checking, LiveFrameStage.Failed })
			{
				lead.Step(stage, At(1));
				Assert.True(lead.IsRunning(At(1)));
			}
		}

		[Fact]
		public void AnEarlyCheckDoesNotStartIt()
		{
			var lead = Expecting();
			lead.Step(LiveFrameStage.Checking, At(-60));
			Assert.False(lead.IsRunning(At(-60)));
		}

		[Fact]
		public void ItRunsUntilTheFrameIsShown_AndNotAgainForTheSameFrame()
		{
			var lead = Expecting();
			lead.Step(LiveFrameStage.Found, At(2));
			lead.Step(LiveFrameStage.Decoding, At(3));
			lead.Step(LiveFrameStage.Painting, At(4));
			Assert.True(lead.IsRunning(At(4)));
			lead.Step(LiveFrameStage.Shown, At(5));
			Assert.False(lead.IsRunning(At(5)));
			Assert.Null(lead.NextChangeAt(At(5)));

			lead.Step(LiveFrameStage.Checking, At(7)); // the plan still names the frame that just came
			Assert.False(lead.IsRunning(At(7)));
		}

		[Fact]
		public void TheNextFrameCanBePlannedWhileThisOneIsBuilt()
		{
			var lead = Expecting();
			lead.Step(LiveFrameStage.Found, At(2));
			lead.Expect(At(90));
			Assert.True(lead.IsRunning(At(3)));
			lead.Step(LiveFrameStage.Shown, At(5));
			Assert.False(lead.IsRunning(At(5)));
			Assert.Equal(At(82), lead.NextChangeAt(At(5)));
			Assert.True(lead.IsRunning(At(82)));
		}

		[Fact]
		public void AFrameThatNeverComesEndsIt()
		{
			var lead = Expecting();
			Assert.True(lead.IsRunning(At(44)));
			Assert.False(lead.IsRunning(At(45)));
			Assert.Null(lead.NextChangeAt(At(45)));

			lead = Expecting();
			lead.Expect(At(120)); // planned again, later
			Assert.False(lead.IsRunning(At(0)));
		}

		[Fact]
		public void AFoundFrameThatNeverShowsEndsIt()
		{
			var lead = new LiveFrameLead();
			lead.Step(LiveFrameStage.Found, At(0));
			Assert.Equal(At(45), lead.NextChangeAt(At(1)));
			Assert.False(lead.IsRunning(At(45)));

			lead.Step(LiveFrameStage.Found, At(60));
			lead.Step(LiveFrameStage.Dropped, At(61));
			Assert.False(lead.IsRunning(At(61)));
		}

		[Fact]
		public void WithNothingPlanned_ItRunsWhileACheckDoes()
		{
			var lead = new LiveFrameLead();
			Assert.False(lead.IsRunning(At(0)));
			lead.Step(LiveFrameStage.Checking, At(0));
			Assert.True(lead.IsRunning(At(0)));
			lead.Step(LiveFrameStage.Unchanged, At(1));
			Assert.False(lead.IsRunning(At(1)));

			lead.Step(LiveFrameStage.Checking, At(20));
			lead.Step(LiveFrameStage.Found, At(21));
			Assert.True(lead.IsRunning(At(23)));
		}

		[Fact]
		public void AnotherSiteStartsFresh()
		{
			var lead = Expecting();
			lead.Step(LiveFrameStage.Found, At(0));
			lead.Reset();
			Assert.False(lead.IsRunning(At(1)));
			Assert.Null(lead.NextChangeAt(At(1)));
		}
	}
}
