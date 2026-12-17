using System;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>The two rules in the first-paint log that could quietly make its numbers wrong.</summary>
	public class FirstPaintTraceTests
	{
		[Theory]
		[InlineData("KTLX", true, "KTLX", true, 0.4, true)]    // the click that caused this load
		[InlineData("KTLX", true, "KTLX", true, 5.0, false)]   // a new timeframe at the same site, later
		[InlineData("KTLX", true, "KMVX", true, 0.4, false)]   // another site
		[InlineData("KTLX", false, "KTLX", true, 0.4, false)]  // the mode changed
		public void KeepsClock_OnlyForTheClickThatCausedTheLoad(string clicked, bool clickedPast, string site, bool past,
			double seconds, bool expected) =>
			Assert.Equal(expected, FirstPaintTrace.KeepsClock(clicked, clickedPast, site, past, TimeSpan.FromSeconds(seconds)));

		[Fact]
		public void TlsTime_IsTheRestOfTheConnection_NeverNegative()
		{
			static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);
			Assert.Equal(Ms(168), FirstPaintTrace.TlsTime(Ms(263), Ms(50), Ms(45)));
			Assert.Equal(TimeSpan.Zero, FirstPaintTrace.TlsTime(Ms(40), Ms(30), Ms(20)));
		}

		[Fact]
		public void Request_LogsNothing_OutsideANamedStep() => Assert.Null(FirstPaintTrace.Request("part"));
	}
}
