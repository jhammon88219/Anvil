using System;
using System.Threading;
using System.Threading.Tasks;
using Anvil.Services;
using Xunit;

namespace Anvil.Tests
{
	/// <summary>
	/// <see cref="NoPumpLock"/>, the lock the UI thread can take without XAML being re-entered (the start-up crash of
	/// 2026-12-08). It must still be a real lock: one holder at a time, re-entrant, on STA and other threads alike.
	/// </summary>
	public class NoPumpLockTests
	{
		[Fact]
		public void OnlyOneThreadHoldsItAtATime()
		{
			var gate = new NoPumpLock();
			var count = 0;
			Parallel.For(0, 8, _ =>
			{
				for (var i = 0; i < 50_000; i++)
				{
					using (gate.Hold())
						count++;
				}
			});
			Assert.Equal(8 * 50_000, count);
		}

		[Fact]
		public void TheSameThreadCanTakeItAgain()
		{
			var gate = new NoPumpLock();
			using (gate.Hold())
			using (gate.Hold())
			{
				Assert.True(true);
			}
		}

		[Fact]
		public void AnStaThreadWaitsForTheHolderAndThenGetsIt()
		{
			var gate = new NoPumpLock();
			using var held = new ManualResetEventSlim();
			using var release = new ManualResetEventSlim();
			var holder = Task.Run(() =>
			{
				using (gate.Hold())
				{
					held.Set();
					release.Wait();
				}
			});
			held.Wait();

			var gotIt = false;
			var sta = new Thread(() =>
			{
				using (gate.Hold())
					gotIt = true;
			});
			sta.SetApartmentState(ApartmentState.STA);
			sta.Start();

			Thread.Sleep(100);
			Assert.False(gotIt); // still waiting while the other thread holds it
			release.Set();
			Assert.True(sta.Join(TimeSpan.FromSeconds(5)));
			Assert.True(gotIt);
			holder.Wait();
		}
	}
}
