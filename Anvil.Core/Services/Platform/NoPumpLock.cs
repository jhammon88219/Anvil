using System;
using System.Threading;

namespace Anvil.Services
{
	/// <summary>
	/// A lock that never lets the UI thread handle window messages while it waits. Use it in place of the lock keyword
	/// for any lock the UI thread can take: <c>using (_gate.Hold()) { ... }</c>.
	/// </summary>
	/// <remarks>
	/// WHY: the UI thread is an STA thread. When a plain lock (or any blocking wait) makes it wait, .NET keeps handling
	/// window messages during the wait so COM calls can get in. If the wait happens inside one of XAML's own callbacks
	/// (a Rendering event, a layout pass, a click), one of those messages can make XAML run again before it has finished,
	/// and XAML ends the app at once with "Reentrancy was detected" (0xC000027B). That was the intermittent start-up
	/// crash of 2026-12-08 (NativeMaps TileMeshCache.TryGet on the map's Rendering event).
	/// <para>HOW: on an STA thread it spins until the lock is free (SpinWait: short spins, then yields and 1 ms sleeps,
	/// none of which handle messages). Every other thread takes the lock the ordinary way, so background threads behave
	/// exactly as with the lock keyword. Like the lock keyword it is re-entrant on the same thread.</para>
	/// <para>RULE for code inside a hold: only memory and file work. Never wait there for the UI thread (a dispatcher
	/// call that waits, a COM call into a UI object): the UI thread spinning for this lock could then never answer.</para>
	/// </remarks>
	public sealed class NoPumpLock
	{
		private readonly object _gate = new();

		// 0 = not checked yet on this thread, 1 = an STA thread, 2 = any other.
		[ThreadStatic] private static int t_apartment;

		/// <summary>Takes the lock; dispose the result (a using block) to release it.</summary>
		public Scope Hold()
		{
			if (OnStaThread())
			{
				var spin = new SpinWait();
				while (!Monitor.TryEnter(_gate))
					spin.SpinOnce();
			}
			else
			{
				Monitor.Enter(_gate);
			}
			return new Scope(_gate);
		}

		private static bool OnStaThread()
		{
			if (t_apartment == 0)
				t_apartment = Thread.CurrentThread.GetApartmentState() == ApartmentState.STA ? 1 : 2;
			return t_apartment == 1;
		}

		/// <summary>A held <see cref="NoPumpLock"/>; releases it when disposed.</summary>
		public readonly struct Scope : IDisposable
		{
			private readonly object _gate;

			internal Scope(object gate) => _gate = gate;

			public void Dispose() => Monitor.Exit(_gate);
		}
	}
}
