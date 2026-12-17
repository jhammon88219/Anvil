using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.UI.Dispatching;
using Anvil.Services;

namespace Anvil.Diagnostics
{
	/// <summary>
	/// DEV-ONLY UI-thread heartbeat (<c>perf.ui</c>): is input to the map delayed on THIS thread? The native map draws
	/// on the UI thread, so a busy or CPU-starved UI thread delays every drag and every frame.
	/// </summary>
	/// <remarks>
	/// <para>How it works: the UI thread is asked to tick every 50 ms. Lateness is how much longer than 50 ms the gap
	/// between two ticks really was. Once a second a pool timer reads the lateness, the work cost and the CPU, and writes
	/// one perf.ui line.</para>
	/// <para>How to read it:</para>
	/// <list type="bullet">
	/// <item>High lateness with high syncMs or map* numbers: our own UI-thread work is the delay.</item>
	/// <item>High lateness with both low but high cpu: CPU starvation.</item>
	/// <item>Low lateness: input is not delayed on this thread.</item>
	/// </list>
	/// <para>The fields:</para>
	/// <list type="bullet">
	/// <item>svcHops: download chunks that resumed ON this thread (Level2RadarService.ReadBodyAsync).</item>
	/// <item>readouts, readoutMs: radar readout refreshes and their cost, bindings included (RaiseRadarReadout).</item>
	/// <item>feeds, feedMs: overlay-feed refreshes (warnings and the rest) and their parse and merge time ON this thread.
	/// feedBy is the same per feed, as "name:refreshes/ms", costliest first (outlookRead is the outlook VMs' cache reads).</item>
	/// <item>scrubs, scrubMs: dot-matrix scrubber paints and their cost. scrubBy is the same per kind (paint, lit, relay)
	/// as "kind:count/ms".</item>
	/// <item>map*: the native map's draws ON this thread (NativeMaps MapDrawTimings): count, total and worst ms, and the
	/// parts: tiles (GPU copies included, mapNewTiles of them), label placing, layers and labels, present.</item>
	/// <item>gz*: legacy .gz volumes streamed, completeness checks, their gunzip and tilt-walk CPU, and the download's wait
	/// on them. That work runs on pool threads, NOT this thread; it is logged here only because this is the one
	/// per-second line.</item>
	/// <item>diag*: RadarDiagnostics cost: radarLog lines, their debugger echo, Gate wait (and worst) and hold; report
	/// rebuilds, render ms under the Gate (and worst), .md write ms, and the run-wide sample lists' length.</item>
	/// <item>gc*: .NET GC: collections per generation, total pause ms (a blocking GC stops the UI thread too), and the
	/// latest GC's generation, pause, concurrent and compacted flags, plus the managed heap in MB.</item>
	/// <item>cpuApp is this process and cpuSys the whole machine, both as a percentage of every core.</item>
	/// </list>
	/// Important: IT MUST NOT PERTURB WHAT IT MEASURES: the UI thread does one timestamp per tick; process CPU and the JSONL
	/// write happen on the pool timer.
	/// Important: Quiet when idle: a window is written only when something happened (late tick, work cost, radar CPU jobs),
	/// else every 10th window as a baseline.
	/// Important: Debug runs it all run long, Release only for the first minutes (the launch, for FirstPaintTrace).
	/// Important: EXCISABLE: this file, its start in MainWindow.NativeMap.cs and <see cref="RadarPerfCounters"/>.
	/// Grep <c>perf.ui</c>.
	/// </remarks>
	internal sealed class UiThreadProbe
	{
		private const int TickMs = 50;
		private const int WindowMs = 1000;
		private const int BaselineEvery = 10;

		private static UiThreadProbe? _instance;

		private readonly NoPumpLock _gate = new(); // OnTick takes it on the UI thread: see NoPumpLock
		private readonly Stopwatch _clock = Stopwatch.StartNew();
		private readonly DispatcherQueueTimer _tick;
		private readonly Timer _window;
		private readonly int _cores = Environment.ProcessorCount;
		private readonly Process _self = Process.GetCurrentProcess();

		// Window accumulators (UI thread writes, pool timer reads + resets) - all under _gate.
		private double _lastTickMs;
		private int _ticks, _late50, _late100;
		private double _lateMax;

		private TimeSpan? _lastCpu;
		private double _lastWall;
		private long _lastSysIdle, _lastSysTotal;
		private int _windowNo;
		// .NET GC baselines as of the last WRITTEN window (pool timer only) - a quiet window's collections carry forward.
		private int _gc0 = GC.CollectionCount(0), _gc1 = GC.CollectionCount(1), _gc2 = GC.CollectionCount(2);
		private TimeSpan _gcPause = GC.GetTotalPauseDuration();
		private long _gcLastIndex = GC.GetGCMemoryInfo(GCKind.Any).Index;

		private readonly TimeSpan? _stopAfter; // null = the whole run

		private UiThreadProbe(TimeSpan? stopAfter)
		{
			_stopAfter = stopAfter;
			_lastWall = _clock.Elapsed.TotalMilliseconds;
			SampleCpu(_lastWall); // prime the per-process baselines

			_tick = DispatcherQueue.GetForCurrentThread().CreateTimer();
			_tick.Interval = TimeSpan.FromMilliseconds(TickMs);
			_tick.IsRepeating = true;
			_tick.Tick += OnTick;
			_lastTickMs = _clock.Elapsed.TotalMilliseconds;
			_tick.Start();

			_window = new Timer(_ => EmitWindow(), null, WindowMs, WindowMs);
		}

		/// <summary>Start the probe (once). Call ON THE UI THREAD.</summary>
		/// <param name="stopAfter">How long it runs; null = the whole run.</param>
		public static void Start(TimeSpan? stopAfter = null) => _instance ??= new UiThreadProbe(stopAfter);

		private void OnTick(DispatcherQueueTimer sender, object args)
		{
			if (_stopAfter is { } limit && _clock.Elapsed > limit)
			{
				sender.Stop();
				_window.Dispose();
				return;
			}
			var now = _clock.Elapsed.TotalMilliseconds;
			var late = Math.Max(0, now - _lastTickMs - TickMs);
			_lastTickMs = now;
			using (_gate.Hold())
			{
				_ticks++;
				if (late > _lateMax) _lateMax = late;
				if (late > 50) _late50++;
				if (late > 100) _late100++;
			}
		}

		private int _emitting; // pool-timer callbacks can overlap if one stalls; the CPU dictionaries are not shared-safe

		private void EmitWindow()
		{
			if (Interlocked.Exchange(ref _emitting, 1) == 1) return;
			try
			{
				var now = _clock.Elapsed.TotalMilliseconds;
				int ticks, late50, late100;
				double lateMax;
				using (_gate.Hold())
				{
					// A tick that is overdue RIGHT NOW (the UI thread is stuck) has not reported yet - count it.
					var pending = Math.Max(0, now - _lastTickMs - TickMs);
					ticks = _ticks; late50 = _late50; late100 = _late100;
					lateMax = Math.Max(_lateMax, pending);
					_ticks = _late50 = _late100 = 0;
					_lateMax = 0;
				}
				var (jobs, jobsPeak) = RadarPerfCounters.TakeJobs();
				var syncMs = RadarPerfCounters.TakeSyncMs();
				var svcHops = RadarPerfCounters.TakeHops();
				var (readouts, readoutMs) = RadarPerfCounters.TakeReadouts();
				var (feeds, feedMs, feedBy) = RadarPerfCounters.TakeFeeds();
				var (scrubs, scrubMs, scrubBy) = RadarPerfCounters.TakeScrubs();
				var map = RadarPerfCounters.TakeMapDraws();
				var gz = RadarPerfCounters.TakeGz();
				var cpu = SampleCpu(now);

				// .NET GC since the last written window: collections per generation, total pause (EVERY thread stops in a
				// blocking GC - the UI thread included), and the latest GC's shape. Lead: the 1-3 s stall at a load's end.
				int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
				var gcPause = GC.GetTotalPauseDuration();
				var gcPauseMs = (gcPause - _gcPause).TotalMilliseconds;
				var lastGc = GC.GetGCMemoryInfo(GCKind.Any);
				var gcNew = lastGc.Index != _gcLastIndex;

				// A loop that is up refreshes its readout every second; only a readout second that COST something counts
				// as busy (logging every one wrote ~50,000 lines over an idle overnight loop - 77% of a 38 MB file).
				// A feed refresh is logged too, so a fix that takes its cost to ~0 still shows the refresh it measured.
				var busy = lateMax >= 40 || syncMs >= 5 || jobsPeak > 0 || svcHops > 0 || readoutMs >= 5 || feedBy is not null || scrubs > 0 || gz.Volumes > 0 || gz.Checks > 0
					|| gc2 > _gc2 || gcPauseMs >= 20 || map.Ms >= 20;
				if (!busy && ++_windowNo % BaselineEvery != 0) return;
				int dGc0 = gc0 - _gc0, dGc1 = gc1 - _gc1, dGc2 = gc2 - _gc2;
				_gc0 = gc0; _gc1 = gc1; _gc2 = gc2; _gcPause = gcPause; _gcLastIndex = lastGc.Index;
				double lastPauseMs = 0;
				if (gcNew) foreach (var p in lastGc.PauseDurations) lastPauseMs += p.TotalMilliseconds;
				// Taken only for a window that is WRITTEN, so a quiet window's report rebuild carries into the next line. Not part
				// of `busy`: this line's own write dirties the report, so a rebuild would keep every window busy forever.
				var diag = RadarPerfCounters.TakeDiag();

				static double R(double v) => Math.Round(v, 1);
				RadarDiagnostics.Log("ui", "perf.ui",
					("ticks", ticks), ("lateMax", R(lateMax)), ("late50", late50), ("late100", late100),
					("syncMs", R(syncMs)), ("svcHops", svcHops), ("readouts", readouts), ("readoutMs", R(readoutMs)),
					("feeds", feeds), ("feedMs", R(feedMs)), ("feedBy", feedBy),
					("scrubs", scrubs), ("scrubMs", R(scrubMs)), ("scrubBy", scrubBy),
					("mapDraws", map.Draws), ("mapDrawMs", R(map.Ms)), ("mapDrawMax", R(map.Max)), ("mapTilesMs", R(map.TilesMs)),
					("mapLabelsMs", R(map.LabelsMs)), ("mapLayersMs", R(map.LayersMs)), ("mapPresentMs", R(map.PresentMs)),
					("mapNewTiles", map.NewTiles),
					("gzVols", gz.Volumes), ("gzChecks", gz.Checks), ("gzInflateMs", R(gz.InflateMs)), ("gzWalkMs", R(gz.WalkMs)),
					("gzWaitMs", R(gz.WaitMs)),
					("diagLogs", diag.Logs), ("diagEchoMs", R(diag.EchoMs)), ("diagWaitMs", R(diag.WaitMs)),
					("diagWaitMax", R(diag.WaitMax)), ("diagHeldMs", R(diag.HeldMs)), ("diagReports", diag.Reports),
					("diagRenderMs", R(diag.RenderMs)), ("diagRenderMax", R(diag.RenderMax)), ("diagWriteMs", R(diag.WriteMs)),
					("diagLists", diag.Lists),
					("gc0", dGc0), ("gc1", dGc1), ("gc2", dGc2), ("gcPauseMs", R(gcPauseMs)),
					("gcLastGen", gcNew ? lastGc.Generation : null), ("gcLastPauseMs", gcNew ? R(lastPauseMs) : null),
					("gcLastConc", gcNew ? lastGc.Concurrent : null), ("gcLastCompact", gcNew ? lastGc.Compacted : null),
					("gcHeapMb", R(lastGc.HeapSizeBytes / 1048576.0)),
					("jobs", jobs), ("jobsPeak", jobsPeak),
					("cpuApp", R(cpu.App)), ("cpuSys", R(cpu.System)), ("cores", _cores));
			}
			catch { /* a measurement must never break the app */ }
			finally { Volatile.Write(ref _emitting, 0); }
		}

		// CPU since the previous sample, as % of the WHOLE machine (100 = every core busy) - so the process
		// columns and cpuSys add up on the same scale.
		private (double App, double System) SampleCpu(double nowMs)
		{
			var wallMs = Math.Max(1, nowMs - _lastWall);
			_lastWall = nowMs;
			var app = CpuDelta() * 100.0 / (wallMs * _cores);

			double sys = 0;
			if (GetSystemTimes(out var idle, out var kernel, out var user))
			{
				long total = kernel + user; // kernel time INCLUDES idle
				long dTotal = total - _lastSysTotal, dIdle = idle - _lastSysIdle;
				if (_lastSysTotal != 0 && dTotal > 0) sys = 100.0 * (dTotal - dIdle) / dTotal;
				_lastSysTotal = total; _lastSysIdle = idle;
			}
			return (app, sys);
		}

		// ms of CPU this process used since we last asked (0 the first time).
		private double CpuDelta()
		{
			try
			{
				_self.Refresh();
				var t = _self.TotalProcessorTime;
				var prev = _lastCpu;
				_lastCpu = t;
				return prev is { } p ? (t - p).TotalMilliseconds : 0;
			}
			catch { return 0; }
		}

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);
	}
}
