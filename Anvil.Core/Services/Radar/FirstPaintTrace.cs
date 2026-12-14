using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Anvil.Services
{
	/// <summary>
	/// FIRST-PAINT TRACE (hooked 2026-12-14): where the time goes between a site click and its first radar image, and
	/// through the loop fill after it. Writes "trace fp.*" lines to the radar diagnostics log.
	/// </summary>
	/// <remarks>
	/// <para>WHY (2026-12-14): the logs showed a first click after launch taking 2.7-4.8 s against 1.7-3.0 s for later
	/// clicks, with every stage slower on it: the volume listing and pass probe 1.0-1.6 s (0.5 s later), the download at
	/// 2-3 MB/s (6-24 MB/s later), a ~0.2 s gap before the decode, and the first decode 3-4x slower than later ones. The
	/// UI thread was also 1.0-1.4 s late five times in that load while the machine sat at 6-9% CPU, and perf.ui could not
	/// say why. The fill ran at only 20-45% CPU. Suspects (hypotheses, not findings): cold network connections, UI-thread
	/// hops, JIT of cold code in a Debug build, lock waits, garbage collection.</para>
	/// <para>How it works: each site click (RadarDiagnostics.BeginSession) arms a 30 s window. While armed it records,
	/// and only at the window's end writes (so the writing does not slow what it measures):</para>
	/// <list type="bullet">
	/// <item>fp.arm: the click, which click since launch, thread pool size and backlog, managed heap.</item>
	/// <item>fp.mark: one-line marks from the code (decode asked, started, back on the UI thread, applied; image shown;
	/// the map draw that first presents it), with the thread each ran on.</item>
	/// <item>fp.http: every HTTP request (from .NET's own network events): host, path, time queued for a connection, time
	/// to response headers, total time, status, failure. fp.dns / fp.tcp / fp.tls: each name lookup, socket connect and
	/// TLS handshake with its time; fp.conn: each connection opened or closed. Many fp.tcp/fp.tls lines at the first
	/// click and few later = cold connections.</item>
	/// <item>fp.ui: each UI-thread callback posted through the UI SynchronizationContext (every await that resumes on the
	/// UI thread) that ran 20 ms or more, or waited 50 ms or more in the queue, named by its async method. A long wait on
	/// RadarLoopEngine.LoadLoopCoreAsync = the load sat behind other UI work.</item>
	/// <item>fp.stall: each time the UI thread answered a 20 ms heartbeat 150 ms or more late, with what overlapped it:
	/// the UI callbacks running, JIT on the UI thread (count, ms, top namespaces), lock waits on the UI thread, GC pauses,
	/// assemblies loaded. A stall with no callback and no JIT is XAML or framework work outside our awaits.</item>
	/// <item>fp.summary: JIT on and off the UI thread, GC pauses, UI lock waits, assemblies loaded, thread pool
	/// starvation, the costliest UI callbacks, request and connection counts.</item>
	/// </list>
	/// <para>Costs while armed: .NET runtime events (JIT verbose, GC, contention, loader, thread pool) and task activity
	/// ids are switched on for the window only, which slows JIT a little; the UI context wrapper adds one small object per
	/// post. Outside a window the wrapper passes straight through and the network events are dropped.</para>
	/// <para>Hooks (all marked "// first-paint hunt (temporary)"): Install from UiThreadProbe.Start (Debug only), Arm from
	/// RadarDiagnostics.BeginSession, marks in MapOverlayRadar.DecodeFrameAsync, NoteMapDraw in MainWindow.NativeMap.
	/// None is in the sealed radar engine. To unhook: remove those call sites; keep this file for history.</para>
	/// <para>FOUND: (fill in when the hunt closes)</para>
	/// </remarks>
	public static class FirstPaintTrace
	{
		private const double WindowMs = 30_000;
		private const double BeatMs = 20;
		private const double StallMs = 150;
		private const double SlowRunMs = 20;
		private const double LateRunMs = 50;
		private const int MaxRuntimeEvents = 400_000;

		private static readonly object Sync = new();
		private static SynchronizationContext? s_ui; // the UI thread's own context: the heartbeat posts through it directly
		private static int s_uiManagedId = -1;
		private static long s_uiOsId = -1;
		private static Listener? s_listener;
		private static Timer? s_windowEnd;
		private static readonly ManualResetEventSlim s_wake = new(false);

		private static volatile bool s_armed;
		private static DateTime s_armUtc;
		private static string? s_site;
		private static int s_clicks;
		private static string? s_pendingShown;
		private static double s_pendingShownMs;

		private static readonly List<Line> s_lines = new();
		private static readonly List<UiRun> s_runs = new();
		private static readonly List<(double From, double To)> s_stalls = new();
		private static readonly List<RtEvent> s_rt = new();
		private static readonly Dictionary<Guid, NetPending> s_net = new();
		private static readonly Dictionary<string, int> s_rtNames = new();
		private static readonly ConcurrentDictionary<object, string> s_names = new();

		private sealed record Line(double Ms, string Cat, (string Key, object? Value)[] Fields);
		private sealed record UiRun(string Name, double Posted, double Start, double End);
		private enum RtKind { JitStart, JitEnd, GcBegin, GcEnd, ContStart, ContStop, Load, PoolAdjust }
		private readonly record struct RtEvent(double Ms, long Os, RtKind Kind, long Key, string? Text);

		private sealed class NetPending
		{
			public string Kind = "";
			public double Start;
			public string? Host, Path, Version;
			public double? LeftQueue, HeadersStart, HeadersStop;
			public int? Status;
			public string? Failed;
		}

		/// <summary>Start the trace (once). Call ON THE UI THREAD with that thread's OS id (GetCurrentThreadId).</summary>
		public static void Install(long uiOsThreadId)
		{
			if (s_ui is not null || SynchronizationContext.Current is not { } current) return;
			s_ui = current;
			s_uiManagedId = Environment.CurrentManagedThreadId;
			s_uiOsId = uiOsThreadId;
			SynchronizationContext.SetSynchronizationContext(new TimedContext(current));
			s_listener = new Listener();
			s_windowEnd = new Timer(_ => Report("window end"), null, Timeout.Infinite, Timeout.Infinite);
			new Thread(Watch) { IsBackground = true, Name = "First paint trace", Priority = ThreadPriority.AboveNormal }.Start();
			AppDomain.CurrentDomain.ProcessExit += (_, _) => Report("app closing");
		}

		/// <summary>A site click: open a new window (writing the one still open). Null = close the open one.</summary>
		public static void Arm(string? siteId)
		{
			if (s_ui is null) return;
			Report("next click");
			if (siteId is null) return;
			lock (Sync)
			{
				s_lines.Clear(); s_runs.Clear(); s_stalls.Clear(); s_rt.Clear(); s_net.Clear(); s_rtNames.Clear();
				s_pendingShown = null;
				s_site = siteId;
				s_clicks++;
				s_armUtc = DateTime.UtcNow;
				s_armed = true;
				ThreadPool.GetMinThreads(out var minWorkers, out _);
				s_lines.Add(new Line(0, "arm", new (string, object?)[]
				{
					("site", siteId), ("click", s_clicks), ("uptimeSec", R(UptimeSec())),
					("poolThreads", ThreadPool.ThreadCount), ("poolMin", minWorkers), ("poolQueued", ThreadPool.PendingWorkItemCount),
					("heapMb", R(GC.GetTotalMemory(false) / 1048576.0)), ("cores", Environment.ProcessorCount),
				}));
			}
			s_listener?.SetWindow(true);
			s_windowEnd?.Change((int)WindowMs, Timeout.Infinite);
			s_wake.Set();
		}

		/// <summary>One timeline mark, with the thread it ran on. Free when no window is open.</summary>
		public static void Mark(string step, params (string Key, object? Value)[] fields)
		{
			if (!s_armed) return;
			var all = new (string, object?)[fields.Length + 2];
			all[0] = ("step", step);
			all[1] = ("thread", ThreadKind());
			Array.Copy(fields, 0, all, 2, fields.Length);
			Add(new Line(Now(), "mark", all));
		}

		/// <summary>A radar image went into a map layer: the next map draw presents it (NoteMapDraw marks that).</summary>
		public static void NoteShown(string what)
		{
			if (!s_armed) return;
			Mark("shown", ("what", what));
			lock (Sync)
			{
				s_pendingShown = what;
				s_pendingShownMs = Now();
			}
		}

		/// <summary>Every map draw on the UI thread (MainWindow.NativeMap). Marks the first draw after an image was shown.</summary>
		public static void NoteMapDraw(double totalMs)
		{
			if (!s_armed || s_pendingShown is null) return;
			string what;
			double since;
			lock (Sync)
			{
				if (s_pendingShown is null) return;
				what = s_pendingShown;
				since = Now() - s_pendingShownMs;
				s_pendingShown = null;
			}
			Mark("presented", ("what", what), ("afterShownMs", R(since)), ("drawMs", R(totalMs)));
		}

		// -- the window's end: everything is written here ----------------------------------------------------------

		private static void Report(string reason)
		{
			List<Line> lines;
			lock (Sync)
			{
				if (!s_armed) return;
				s_armed = false;
				s_listener?.SetWindow(false);
				s_windowEnd?.Change(Timeout.Infinite, Timeout.Infinite);
				lines = new List<Line>(s_lines);
				foreach (var run in s_runs)
				{
					var waited = run.Start - run.Posted;
					var ran = run.End - run.Start;
					if (ran >= SlowRunMs || waited >= LateRunMs)
						lines.Add(new Line(run.Start, "ui", new (string, object?)[] { ("name", run.Name), ("waitedMs", R(waited)), ("ranMs", R(ran)) }));
				}
				var jit = JitIntervals();
				var gc = Pairs(RtKind.GcBegin, RtKind.GcEnd, perThread: false);
				var cont = Pairs(RtKind.ContStart, RtKind.ContStop, perThread: true).Where(c => c.Os == s_uiOsId).ToList();
				var loads = s_rt.Where(e => e.Kind == RtKind.Load).ToList();
				foreach (var (from, to) in s_stalls)
					lines.Add(new Line(from, "stall", StallFields(from, to, jit, gc, cont, loads)));
				lines.Add(new Line(Now(), "summary", SummaryFields(reason, jit, gc, cont, loads)));
			}
			foreach (var line in lines.OrderBy(l => l.Ms))
			{
				var fields = new (string, object?)[line.Fields.Length + 2];
				fields[0] = ("ms", R(line.Ms));
				fields[1] = ("site", s_site);
				Array.Copy(line.Fields, 0, fields, 2, line.Fields.Length);
				RadarDiagnostics.Log("trace", "fp." + line.Cat, fields);
			}
		}

		private static (string, object?)[] StallFields(double from, double to, List<(long Os, double From, double To, string Ns)> jit,
			List<(long Os, double From, double To)> gc, List<(long Os, double From, double To)> cont, List<RtEvent> loads)
		{
			static double Overlap(double a0, double a1, double b0, double b1) => Math.Max(0, Math.Min(a1, b1) - Math.Max(a0, b0));
			var runs = s_runs.Where(r => r.End > from && r.Start < to)
				.Select(r => (r.Name, Ms: Overlap(from, to, r.Start, r.End)))
				.OrderByDescending(r => r.Ms).Take(4)
				.Select(r => $"{r.Name}:{R(r.Ms)}");
			var uiJit = jit.Where(j => j.Os == s_uiOsId && j.To > from && j.From < to).ToList();
			var jitMs = uiJit.Sum(j => Overlap(from, to, j.From, j.To));
			var jitBy = uiJit.GroupBy(j => j.Ns).Select(g => (g.Key, Ms: g.Sum(j => Overlap(from, to, j.From, j.To)), N: g.Count()))
				.OrderByDescending(g => g.Ms).Take(5).Select(g => $"{g.Key}:{g.N}/{R(g.Ms)}");
			var gcMs = gc.Sum(g => Overlap(from, to, g.From, g.To));
			var lockMs = cont.Sum(c => Overlap(from, to, c.From, c.To));
			var loaded = loads.Where(l => l.Ms >= from && l.Ms <= to).Select(l => l.Text).ToList();
			return new (string, object?)[]
			{
				("lateMs", R(to - from)), ("uiRuns", string.Join(" ", runs)),
				("uiJitN", uiJit.Count), ("uiJitMs", R(jitMs)), ("uiJitBy", string.Join(" ", jitBy)),
				("uiLockMs", R(lockMs)), ("gcPauseMs", R(gcMs)),
				("loadsN", loaded.Count), ("loads", string.Join(" ", loaded.Take(6))),
			};
		}

		private static (string, object?)[] SummaryFields(string reason, List<(long Os, double From, double To, string Ns)> jit,
			List<(long Os, double From, double To)> gc, List<(long Os, double From, double To)> cont, List<RtEvent> loads)
		{
			var uiJit = jit.Where(j => j.Os == s_uiOsId).ToList();
			var otherJit = jit.Where(j => j.Os != s_uiOsId).ToList();
			var uiJitBy = uiJit.GroupBy(j => j.Ns).Select(g => (g.Key, Ms: g.Sum(j => j.To - j.From), N: g.Count()))
				.OrderByDescending(g => g.Ms).Take(8).Select(g => $"{g.Key}:{g.N}/{R(g.Ms)}");
			var otherJitBy = otherJit.GroupBy(j => j.Ns).Select(g => (g.Key, Ms: g.Sum(j => j.To - j.From), N: g.Count()))
				.OrderByDescending(g => g.Ms).Take(8).Select(g => $"{g.Key}:{g.N}/{R(g.Ms)}");
			var adjust = s_rt.Where(e => e.Kind == RtKind.PoolAdjust).ToList();
			var runsBy = s_runs.GroupBy(r => r.Name)
				.Select(g => (g.Key, N: g.Count(), Ran: g.Sum(r => r.End - r.Start), MaxWait: g.Max(r => r.Start - r.Posted)))
				.OrderByDescending(g => g.Ran).Take(10).Select(g => $"{g.Key}:{g.N}/{R(g.Ran)}/w{R(g.MaxWait)}");
			var http = s_lines.Where(l => l.Cat == "http").ToList();
			return new (string, object?)[]
			{
				("reason", reason), ("contextWrapped", s_runs.Count > 0), ("stalls", s_stalls.Count),
				("stallMs", R(s_stalls.Sum(s => s.To - s.From))),
				("uiJitN", uiJit.Count), ("uiJitMs", R(uiJit.Sum(j => j.To - j.From))), ("uiJitBy", string.Join(" ", uiJitBy)),
				("otherJitN", otherJit.Count), ("otherJitMs", R(otherJit.Sum(j => j.To - j.From))), ("otherJitBy", string.Join(" ", otherJitBy)),
				("gcPauses", gc.Count), ("gcPauseMs", R(gc.Sum(g => g.To - g.From))), ("gcMaxMs", R(gc.Count > 0 ? gc.Max(g => g.To - g.From) : 0)),
				("uiLockN", cont.Count), ("uiLockMs", R(cont.Sum(c => c.To - c.From))),
				("loadsN", loads.Count), ("loads", string.Join(" ", loads.Take(20).Select(l => l.Text))),
				("poolAdjusts", adjust.Count), ("poolStarvation", adjust.Count(a => a.Key == 6)),
				("poolMaxWorkers", adjust.Count > 0 ? adjust.Max(a => int.TryParse(a.Text, out var n) ? n : 0) : 0),
				("uiRuns", s_runs.Count), ("uiRunMs", R(s_runs.Sum(r => r.End - r.Start))), ("uiRunsBy", string.Join(" ", runsBy)),
				("httpN", http.Count), ("tcpN", s_lines.Count(l => l.Cat == "tcp")), ("tlsN", s_lines.Count(l => l.Cat == "tls")),
				("dnsN", s_lines.Count(l => l.Cat == "dns")), ("rtEvents", s_rt.Count), ("rtCapped", s_rt.Count >= MaxRuntimeEvents),
				("rtNames", string.Join(" ", s_rtNames.OrderByDescending(n => n.Value).Take(14).Select(n => $"{n.Key}:{n.Value}"))),
			};
		}

		// JIT: MethodJittingStarted paired with the MethodLoadVerbose of the same method on the same thread.
		private static List<(long Os, double From, double To, string Ns)> JitIntervals()
		{
			var open = new Dictionary<(long, long), (double Ms, string Ns)>();
			var result = new List<(long, double, double, string)>();
			foreach (var e in s_rt)
			{
				if (e.Kind == RtKind.JitStart) open[(e.Os, e.Key)] = (e.Ms, e.Text ?? "?");
				else if (e.Kind == RtKind.JitEnd && open.Remove((e.Os, e.Key), out var start)) result.Add((e.Os, start.Ms, e.Ms, start.Ns));
			}
			return result;
		}

		private static List<(long Os, double From, double To)> Pairs(RtKind begin, RtKind end, bool perThread)
		{
			var open = new Dictionary<long, double>();
			var result = new List<(long, double, double)>();
			foreach (var e in s_rt)
			{
				var key = perThread ? e.Os : 0;
				if (e.Kind == begin) open[key] = e.Ms;
				else if (e.Kind == end)
				{
					// ContentionStop carries its own duration (DurationNs) on .NET 8 and later: prefer it.
					if (e.Kind == RtKind.ContStop && e.Key > 0) { open.Remove(key); result.Add((e.Os, e.Ms - e.Key / 1e6, e.Ms)); }
					else if (open.Remove(key, out var from)) result.Add((e.Os, from, e.Ms));
				}
			}
			return result;
		}

		// -- the UI thread: timed posts and the heartbeat ----------------------------------------------------------

		private sealed class TimedContext(SynchronizationContext inner) : SynchronizationContext
		{
			public override void Post(SendOrPostCallback d, object? state)
			{
				if (!s_armed) { inner.Post(d, state); return; }
				inner.Post(static o => ((Posted)o!).Run(), new Posted(d, state, Now()));
			}

			public override void Send(SendOrPostCallback d, object? state) => inner.Send(d, state);
			public override SynchronizationContext CreateCopy() => this;
			public override void OperationStarted() => inner.OperationStarted();
			public override void OperationCompleted() => inner.OperationCompleted();
		}

		private sealed class Posted(SendOrPostCallback d, object? state, double posted)
		{
			public void Run()
			{
				var start = Now();
				try { d(state); }
				finally
				{
					var end = Now();
					if (s_armed)
					{
						var name = Describe(d, state);
						lock (Sync) s_runs.Add(new UiRun(name, posted, start, end));
					}
				}
			}
		}

		// The async method an await continuation belongs to (its state machine's name), else the callback's method.
		private static string Describe(Delegate d, object? state)
		{
			var target = state as Delegate ?? d;
			var key = (object?)target.Target?.GetType() ?? target.Method;
			return s_names.GetOrAdd(key, _ =>
			{
				if (target.Target?.GetType() is { } type && StateMachine(type, 0) is { } sm)
				{
					var n = sm.Name;
					var close = n.IndexOf('>');
					var method = n.StartsWith('<') && close > 1 ? n[1..close] : n;
					return $"{sm.DeclaringType?.Name}.{method}";
				}
				return $"{target.Method.DeclaringType?.Name}.{target.Method.Name}";
			});
		}

		private static Type? StateMachine(Type type, int depth)
		{
			if (typeof(IAsyncStateMachine).IsAssignableFrom(type)) return type;
			if (depth < 3 && type.IsGenericType)
				foreach (var arg in type.GetGenericArguments())
					if (StateMachine(arg, depth + 1) is { } found) return found;
			return null;
		}

		// Posts a beat to the UI thread every 20 ms while a window is open; a beat 150 ms or more late is a stall.
		private static void Watch()
		{
			while (true)
			{
				try
				{
					if (!s_armed)
					{
						s_wake.Wait();
						s_wake.Reset();
						continue;
					}
					var posted = Now();
					// Not disposed: a beat that outlives the 15 s wait still sets it later, on the UI thread.
					var ran = new ManualResetEventSlim(false);
					double landed = 0;
					s_ui!.Post(_ => { landed = Now(); ran.Set(); }, null);
					if (!ran.Wait(15_000)) continue;
					if (landed - posted >= StallMs && s_armed)
						lock (Sync) s_stalls.Add((posted, landed));
					Thread.Sleep((int)BeatMs);
				}
				catch { Thread.Sleep(100); } // a measurement must never break the app
			}
		}

		// -- .NET's own events: network, runtime -------------------------------------------------------------------

		private sealed class Listener : EventListener
		{
			private readonly List<EventSource> _early = new(); // sources seen while the base constructor ran
			private readonly object _gate = new();
			private bool _ready;
			private EventSource? _runtime, _tasks;

			public Listener()
			{
				lock (_gate)
				{
					_ready = true;
					foreach (var source in _early) Take(source);
					_early.Clear();
				}
			}

			protected override void OnEventSourceCreated(EventSource source)
			{
				// Runs from the base constructor too, before this class's constructor body: those wait in _early.
				if (_early is null) return;
				lock (_gate)
				{
					if (!_ready) { _early.Add(source); return; }
					Take(source);
				}
			}

			private void Take(EventSource source)
			{
				switch (source.Name)
				{
					case "System.Net.Http":
					case "System.Net.NameResolution":
					case "System.Net.Sockets":
					case "System.Net.Security":
						EnableEvents(source, EventLevel.Informational, EventKeywords.All);
						break;
					case "System.Threading.Tasks.TplEventSource":
						_tasks = source;
						break;
					case "Microsoft-Windows-DotNETRuntime":
						_runtime = source;
						break;
				}
			}

			/// <summary>Runtime events and task activity ids are on only while a window is open.</summary>
			public void SetWindow(bool on)
			{
				try
				{
					lock (_gate)
					{
						if (_tasks is { } tasks)
						{
							if (on) EnableEvents(tasks, EventLevel.Informational, (EventKeywords)0x80); // TasksFlowActivityIds
							else DisableEvents(tasks);
						}
						if (_runtime is { } runtime)
						{
							// GC 0x1, Loader 0x8, Jit 0x10, Contention 0x4000, ThreadPool 0x10000. Verbose: JIT start/end are verbose.
							if (on) EnableEvents(runtime, EventLevel.Verbose, (EventKeywords)(0x1 | 0x8 | 0x10 | 0x4000 | 0x10000));
							else DisableEvents(runtime);
						}
					}
				}
				catch { }
			}

			protected override void OnEventWritten(EventWrittenEventArgs e)
			{
				if (!s_armed) return;
				try
				{
					var ms = (e.TimeStamp.ToUniversalTime() - s_armUtc).TotalMilliseconds;
					if (e.EventSource.Name == "Microsoft-Windows-DotNETRuntime") Runtime(e, ms);
					else if (e.EventSource.Name.StartsWith("System.Net.", StringComparison.Ordinal)) Net(e, ms);
				}
				catch { }
			}

			private static void Runtime(EventWrittenEventArgs e, double ms)
			{
				lock (Sync) // every runtime event by name, so a name this switch misses shows in the summary
				{
					var name = e.EventName ?? "?";
					s_rtNames[name] = s_rtNames.GetValueOrDefault(name) + 1;
				}
				RtKind kind;
				long key = 0;
				string? text = null;
				switch (e.EventName)
				{
					case "MethodJittingStarted_V1":
						kind = RtKind.JitStart; key = Long(P(e, "MethodID")); text = Namespace(P(e, "MethodNamespace") as string);
						break;
					case "MethodLoadVerbose_V1":
					case "MethodLoadVerbose_V2":
						kind = RtKind.JitEnd; key = Long(P(e, "MethodID"));
						break;
					case "GCSuspendEEBegin_V1": kind = RtKind.GcBegin; break;
					case "GCRestartEEEnd_V1": kind = RtKind.GcEnd; break;
					case "ContentionStart_V1":
					case "ContentionStart_V2": kind = RtKind.ContStart; break;
					case "ContentionStop":
					case "ContentionStop_V1":
						kind = RtKind.ContStop; key = (long)Dbl(P(e, "DurationNs"));
						break;
					case "AssemblyLoad_V1":
						kind = RtKind.Load; text = (P(e, "FullyQualifiedAssemblyName") as string)?.Split(',')[0];
						break;
					case "ThreadPoolWorkerThreadAdjustmentAdjustment":
						kind = RtKind.PoolAdjust; key = Long(P(e, "Reason")); text = Convert.ToString(P(e, "NewWorkerThreadCount"), CultureInfo.InvariantCulture);
						break;
					default: return;
				}
				lock (Sync)
				{
					if (s_rt.Count < MaxRuntimeEvents) s_rt.Add(new RtEvent(ms, e.OSThreadId, kind, key, text));
				}
			}

			private static void Net(EventWrittenEventArgs e, double ms)
			{
				var id = e.ActivityId;
				lock (Sync)
				{
					switch (e.EventName)
					{
						case "RequestStart":
							s_net[id] = new NetPending
							{
								Kind = "http", Start = ms, Host = P(e, "host") as string, Path = Trim(P(e, "pathAndQuery") as string),
								Version = $"{P(e, "versionMajor")}.{P(e, "versionMinor")}",
							};
							break;
						case "RequestLeftQueue":
							if (s_net.TryGetValue(id, out var q)) q.LeftQueue = Dbl(P(e, "timeOnQueueMilliseconds"));
							break;
						case "ResponseHeadersStart":
							if (s_net.TryGetValue(id, out var h0)) h0.HeadersStart = ms;
							break;
						case "ResponseHeadersStop":
							if (s_net.TryGetValue(id, out var h1)) { h1.HeadersStop = ms; h1.Status = (int?)Long(P(e, "statusCode")); }
							break;
						case "RequestFailed":
						case "RequestFailedDetailed":
							if (s_net.TryGetValue(id, out var f)) f.Failed = Convert.ToString(P(e, "exceptionMessage") ?? P(e, "message"), CultureInfo.InvariantCulture);
							break;
						case "RequestStop":
							if (s_net.Remove(id, out var r))
							{
								s_lines.Add(new Line(r.Start, "http", new (string, object?)[]
								{
									("host", r.Host), ("path", r.Path), ("http", r.Version),
									("queuedMs", r.LeftQueue is { } lq ? R(lq) : null),
									("headersMs", r.HeadersStop is { } hs ? R(hs - r.Start) : null),
									("totalMs", R(ms - r.Start)), ("status", r.Status ?? (int?)Long(P(e, "statusCode"))), ("failed", r.Failed),
								}));
							}
							break;
						case "ConnectionEstablished":
							s_lines.Add(new Line(ms, "conn", new (string, object?)[]
							{
								("what", "open"), ("host", P(e, "host")), ("id", P(e, "connectionId")),
								("http", $"{P(e, "versionMajor")}.{P(e, "versionMinor")}"), ("remote", P(e, "remoteAddress")),
							}));
							break;
						case "ConnectionClosed":
							s_lines.Add(new Line(ms, "conn", new (string, object?)[] { ("what", "closed"), ("id", P(e, "connectionId")) }));
							break;
						case "ResolutionStart":
							s_net[id] = new NetPending { Kind = "dns", Start = ms, Host = P(e, "hostNameOrAddress") as string };
							break;
						case "ConnectStart":
							s_net[id] = new NetPending { Kind = "tcp", Start = ms, Host = P(e, "address") as string };
							break;
						case "HandshakeStart":
							s_net[id] = new NetPending { Kind = "tls", Start = ms, Host = P(e, "targetHost") as string };
							break;
						case "ResolutionStop":
						case "ResolutionFailed":
						case "ConnectStop":
						case "ConnectFailed":
						case "HandshakeStop":
						case "HandshakeFailed":
							if (s_net.Remove(id, out var c))
							{
								s_lines.Add(new Line(c.Start, c.Kind, new (string, object?)[]
								{
									("host", c.Host), ("ms", R(ms - c.Start)), ("failed", e.EventName!.EndsWith("Failed", StringComparison.Ordinal)),
									("detail", e.EventName == "HandshakeStop" ? P(e, "protocol") : null),
								}));
							}
							break;
					}
				}
			}

			private static object? P(EventWrittenEventArgs e, string name)
			{
				var i = e.PayloadNames?.IndexOf(name) ?? -1;
				return i >= 0 && e.Payload is { } p && i < p.Count ? p[i] : null;
			}
		}

		// -- helpers -----------------------------------------------------------------------------------------------

		private static void Add(Line line)
		{
			lock (Sync) s_lines.Add(line);
		}

		private static double Now() => (DateTime.UtcNow - s_armUtc).TotalMilliseconds;

		private static double R(double v) => Math.Round(v, 1);

		private static long Long(object? v)
		{
			try { return v is null ? 0 : Convert.ToInt64(v, CultureInfo.InvariantCulture); }
			catch { return 0; }
		}

		private static double Dbl(object? v)
		{
			try { return v is null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture); }
			catch { return 0; }
		}

		// The first two parts of a type's full name, so JIT groups read as areas (Anvil.ViewModels, Microsoft.UI, System.Linq).
		private static string Namespace(string? full)
		{
			if (string.IsNullOrEmpty(full)) return "?";
			var parts = full.Split('.');
			return parts.Length >= 2 ? parts[0] + "." + parts[1] : parts[0];
		}

		private static string? Trim(string? path) => path is null || path.Length <= 140 ? path : path[..140];

		private static string ThreadKind()
		{
			if (Environment.CurrentManagedThreadId == s_uiManagedId) return "ui";
			var t = Thread.CurrentThread;
			return t.Name ?? (t.IsThreadPoolThread ? "pool" : "other");
		}

		private static double UptimeSec()
		{
			try
			{
				using var self = Process.GetCurrentProcess();
				return (DateTime.Now - self.StartTime).TotalSeconds;
			}
			catch { return 0; }
		}
	}
}
