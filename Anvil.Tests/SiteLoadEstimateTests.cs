using System.Linq;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>How long the ring round a loading site key takes to fill.</summary>
	public class SiteLoadEstimateTests
	{
		[Fact]
		public void UntilEnoughLoadsAreKnown_TheDefaultIsUsed()
		{
			Assert.Equal(SiteLoadEstimate.DefaultSeconds, SiteLoadEstimate.SecondsFor([]));
			Assert.Equal(SiteLoadEstimate.DefaultSeconds, SiteLoadEstimate.SecondsFor(Enumerable.Repeat(1.5, 9).ToList()));
			Assert.Equal(1.5, SiteLoadEstimate.SecondsFor(Enumerable.Repeat(1.5, 10).ToList()));
		}

		[Fact]
		public void NineteenInTwentyLoadsBeatIt_AndARareSlowOneDoesNotStretchIt()
		{
			var loads = Enumerable.Repeat(3.0, 48).Concat([9.0, 40.0]).ToList();
			Assert.Equal(3.0, SiteLoadEstimate.SecondsFor(loads));

			var spread = Enumerable.Range(1, 20).Select(i => (double)i / 2).Reverse().ToList(); // 0.5 to 10 s, any order
			Assert.Equal(9.5, SiteLoadEstimate.SecondsFor(spread));
		}

		[Fact]
		public void TheEstimateStaysInAReadableRange()
		{
			Assert.Equal(1, SiteLoadEstimate.SecondsFor(Enumerable.Repeat(0.2, 20).ToList()));
			Assert.Equal(20, SiteLoadEstimate.SecondsFor(Enumerable.Repeat(55.0, 20).ToList()));
		}

		[Fact]
		public void RememberKeepsTheNewestLoads_InANewList_AndSkipsNonsense()
		{
			var loads = Enumerable.Range(1, 50).Select(i => (double)i).ToList();
			var next = SiteLoadEstimate.Remember(loads, 3.14159);
			Assert.NotSame(loads, next); // settings save only when a new list is assigned
			Assert.Equal(50, next.Count);
			Assert.Equal(2, next[0]);
			Assert.Equal(3.14, next[^1]);

			Assert.Equal(loads, SiteLoadEstimate.Remember(loads, -2));
			Assert.Equal(loads, SiteLoadEstimate.Remember(loads, double.NaN));
		}
	}
}
