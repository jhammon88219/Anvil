using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Anvil.Services
{
	/// <summary>
	/// Where <see cref="Level2RadarService"/>'s CPU-bound work runs (tilt extraction, gunzip, sweep select):
	/// a FIXED set of <see cref="Threads"/> BELOW-NORMAL priority threads instead of the thread pool.
	/// </summary>
	/// <remarks>
	/// Two lanes feed the same fixed threads (T0, T1, T2 at BelowNormal):
	/// - the URGENT lane: the first-paint frame, a cache-hit parse, the live select;
	/// - the NORMAL lane: everything else, e.g. EnsureCachedAsync (up to 12 callers) and EnsureVwpTilts...
	/// Work is queued here, never more than 3 running (one per core while Wide: a held load); urgent work goes first.
	/// WHY (measured 2026-10-01, perf.ui): a cold replay ran up to 12 extractions at once on the pool at NORMAL
	/// priority, beside the page's 4 decode workers, on 8 logical cores. The machine sat at 93-100%, the WinUI
	/// UI thread waited for CPU (up to 5 s late), and because WinUI's WebView2 receives mouse input THROUGH that
	/// thread, pan/zoom lagged while the map's own frame rate stayed perfect. BelowNormal means Windows always
	/// runs the UI thread first; the cap keeps a core free even for normal-priority work. Idle machine = the
	/// threads still run flat out, so an untouched load is not meant to get slower: check `timing` rows.
	/// Important: Downloads stay as wide as before (12 replay / 6 live); only the DECOMPRESS is queued here.
	/// Important: Urgent = work something is visibly waiting on. Don't put backfill there or the lanes mean nothing.
	/// Important: Work here must not block on other tasks scheduled here (3 threads, so a deadlock). HideScheduler
	/// keeps any Task.Factory call inside the work off these threads.
	/// </remarks>
	public static class RadarCpuWork
	{
		/// <summary>Concurrent CPU jobs. 3 of 8 logical cores: extraction keeps moving, the UI keeps a core.</summary>
		public const int Threads = 3;

		/// <summary>Concurrent CPU jobs while <see cref="Wide"/> is on: one per logical core.</summary>
		public static readonly int WideThreads = Math.Max(Threads, Environment.ProcessorCount);

		private static readonly NoPumpLock Gate = new(); // work queued from the UI thread takes it: see NoPumpLock
		private static readonly Queue<(Task Task, Lane Lane)> UrgentQueue = new(), NormalQueue = new();
		private static readonly SemaphoreSlim Signal = new(0);
		private static readonly Lane Urgent = new(urgent: true), Normal = new(urgent: false);

		// WIDE WHILE HELD (the user's call, 2026-12-06): the 3-thread cap exists so the map stays responsive, but while
		// the loop holding gate is up the map takes no input, so that reason is gone. Measured the same day: a held
		// 27-frame KTLX load sat at about 55% CPU with all 3 threads full and each volume waiting about 8 s for one.
		// The extra threads (index 3 and up) take work only while this is on. One already waiting for work when it
		// turns off finishes at most one more job before it parks again.
		private static readonly ManualResetEventSlim WideOpen = new(false);

		/// <summary>Run up to <see cref="WideThreads"/> jobs at once instead of <see cref="Threads"/>. On only while the
		/// loop holding gate swallows the map's input (LoopHoldingGateViewModel sets it). Also widens Level2Format's
		/// decompress helpers.</summary>
		public static bool Wide
		{
			get => WideOpen.IsSet;
			set { if (value) WideOpen.Set(); else WideOpen.Reset(); }
		}

		static RadarCpuWork()
		{
			for (var i = 0; i < WideThreads; i++)
			{
				var extra = i >= Threads;
				new Thread(() => Loop(extra)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = $"Radar CPU {i}" }.Start();
			}
		}

		// FIRST PAINT GETS EVERY CORE (2026-12-06): a site click's newest frame is the only thing on screen being waited
		// for, and on a SAILS site its whole-volume decompress took 1.3-2.2 s through Level2Format's narrow helper cap
		// (KLVX, KFFC, KMXX that day). A job run with wide: true lets its record walk use one helper per core, like a
		// held load. Only the prioritized first-paint frame asks for it, so it is one short burst per click. The
		// helpers still run below normal priority, so the UI thread still goes first.
		[ThreadStatic] private static bool t_wideJob;

		/// <summary>True on a radar CPU thread while it runs a job started with wide: true (Level2Format reads it).</summary>
		public static bool OnWideJob => t_wideJob;

		/// <summary>Run <paramref name="work"/> on the radar CPU threads. <paramref name="urgent"/> jumps the queue;
		/// <paramref name="wide"/> lets the job's decompress use every core (the first-paint frame only).</summary>
		public static Task<T> Run<T>(Func<T> work, CancellationToken ct, bool urgent = false, bool wide = false) =>
			Task.Factory.StartNew(() =>
			{
				var started = RadarPerfCounters.JobStarted(); // perf.ui probe (excisable)
				t_wideJob = wide;
				try { return work(); }
				finally
				{
					t_wideJob = false;
					RadarPerfCounters.JobEnded(started);
				}
			}, ct, TaskCreationOptions.DenyChildAttach | TaskCreationOptions.HideScheduler, urgent ? Urgent : Normal);

		private static void Loop(bool extra)
		{
			while (true)
			{
				if (extra) WideOpen.Wait(); // the extra threads work only while a held load has made the map input-free
				Signal.Wait();
				(Task Task, Lane Lane) next;
				using (Gate.Hold())
				{
					next = UrgentQueue.Count > 0 ? UrgentQueue.Dequeue() : NormalQueue.Dequeue();
				}
				next.Lane.Execute(next.Task);
			}
		}

		// Two schedulers over ONE set of threads; the lane only decides which queue a task waits in.
		private sealed class Lane : TaskScheduler
		{
			private readonly bool _urgent;

			public Lane(bool urgent) => _urgent = urgent;

			public override int MaximumConcurrencyLevel => WideThreads;

			internal void Execute(Task task) => TryExecuteTask(task);

			protected override void QueueTask(Task task)
			{
				using (Gate.Hold())
				{
					(_urgent ? UrgentQueue : NormalQueue).Enqueue((task, this));
				}
				Signal.Release();
			}

			// Never inline onto a caller's thread - that would run the work at the caller's priority, possibly
			// on the UI thread.
			protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

			protected override IEnumerable<Task> GetScheduledTasks()
			{
				using (Gate.Hold())
				{
					var list = new List<Task>();
					foreach (var (t, lane) in _urgent ? UrgentQueue : NormalQueue) if (lane == this) list.Add(t);
					return list;
				}
			}
		}
	}
}
