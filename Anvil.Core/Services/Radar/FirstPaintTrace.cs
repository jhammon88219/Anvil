using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;

namespace Anvil.Services
{
	/// <summary>
	/// FIRST PAINT TRACE (added 2026-12-17): where the seconds between a site click and its first radar picture go.
	/// First paint was parked that day with the cause of the slow launch loads unproven: 45 logged live loads showed
	/// about 3.7 s at launch against 1.3 to 3 s later, but not why. These lines fill the gaps, so the history is there
	/// when it is picked up again. How to read them: docs/performance-measurement.md, "First paint trace".
	/// </summary>
	/// <remarks>
	/// The lines, all in the run's radar-diag file (grep <c>"sub":"paint"</c>):
	/// <list type="bullet">
	/// <item><c>run.info</c>: once per run. Debug or Release, debugger attached or not, .NET and app version.</item>
	/// <item><c>step</c>: one stage before the download (list, passes), its start after the click and its length.</item>
	/// <item><c>request</c>: one download the first picture waited on. headersMs = until the server answered (a new
	/// connection included), bodyMs = the transfer. A listing has only its total, ms.</item>
	/// <item><c>connect</c>: one new connection to any host, split into dnsMs, tcpMs and tlsMs.</item>
	/// <item><c>first</c>: the whole wait. Unlike <c>timing</c> "first", PastCast's clock starts at the click too.</item>
	/// <item><c>abandoned</c>: a load replaced or cleared before it painted.</item>
	/// </list>
	/// Important: MEASUREMENT ONLY. Nothing reads it back, and nothing here may change what is downloaded or when.
	/// Important: quiet once the picture is up. Steps and requests log only while a load waits for its first picture,
	/// connections also in the first minute of the run.
	/// Important: the connection times come from .NET's own "Experimental.System.Net" activities, which need the .NET 9
	/// runtime or later. Do NOT listen to "System.Net.Http" as well: that one adds a traceparent header to every request.
	/// Excisable: this file and its call sites (grep <c>FirstPaintTrace</c>).
	/// </remarks>
	public static class FirstPaintTrace
	{
		private const string ConnectSource = "Experimental.System.Net.Http.Connections";
		private const string DnsSource = "Experimental.System.Net.NameResolution";
		private const string SocketSource = "Experimental.System.Net.Sockets";

		private static readonly TimeSpan LaunchWindow = TimeSpan.FromSeconds(60);
		private static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(120); // a load this old never painted
		internal static readonly TimeSpan SameClick = TimeSpan.FromSeconds(2);

		private static readonly Stopwatch SinceStart = Stopwatch.StartNew();
		private static readonly AsyncLocal<string?> CurrentStep = new();
		private static ActivityListener? _listener;
		private static Load? _load;
		private static int _loads, _connects;

		private sealed record Load(string Site, bool Past, int Number, int ConnectsBefore, double StartedAtSec)
		{
			public Stopwatch Clock { get; } = Stopwatch.StartNew();
		}

		// The load still waiting for its first picture, or null.
		private static Load? Waiting => Volatile.Read(ref _load) is { } load && load.Clock.Elapsed < LoadLimit ? load : null;

		/// <summary>Writes the run's <c>run.info</c> line and starts listening for new connections. Once, right after
		/// <see cref="RadarDiagnostics.Init"/>.</summary>
		public static void Start()
		{
			if (_listener is not null) return;
#if DEBUG
			const string build = "Debug";
#else
			const string build = "Release";
#endif
			RadarDiagnostics.Log("paint", "run.info", ("build", build), ("debugger", Debugger.IsAttached),
				("runtime", Environment.Version.ToString()), ("cores", Environment.ProcessorCount),
				("version", Assembly.GetEntryAssembly()?.GetName().Version?.ToString()));

			_listener = new ActivityListener
			{
				ShouldListenTo = source => source.Name is ConnectSource or DnsSource or SocketSource,
				Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
				ActivityStopped = OnConnectionPart,
			};
			ActivitySource.AddActivityListener(_listener);
		}

		/// <summary>The user (or a restored state) picked a site, or cleared it (null). Starts the clock.</summary>
		public static void SiteChosen(string? siteId, bool past)
		{
			Abandon(siteId is null ? "cleared" : "replaced");
			if (siteId is not null) Begin(siteId, past);
		}

		/// <summary>A load really started. Keeps the clock of the click that caused it; a load with no click of its own
		/// (a new timeframe at the same site, a mode change) starts one here.</summary>
		public static void LoadBegan(string siteId, bool past)
		{
			if (Waiting is { } load && KeepsClock(load.Site, load.Past, siteId, past, load.Clock.Elapsed)) return;
			Abandon("replaced");
			Begin(siteId, past);
		}

		/// <summary>Whether a load beginning now belongs to the click already being timed.</summary>
		internal static bool KeepsClock(string clickedSite, bool clickedPast, string site, bool past, TimeSpan sinceClick) =>
			clickedPast == past && sinceClick <= SameClick && string.Equals(clickedSite, site, StringComparison.OrdinalIgnoreCase);

		/// <summary>The load's first picture is up: the one line with the whole wait.</summary>
		public static void FirstPicture()
		{
			var load = Waiting;
			Volatile.Write(ref _load, null);
			if (load is null) return;
			RadarDiagnostics.Log("paint", "first", ("mode", load.Past ? "past" : "live"), ("sec", Sec(load.Clock.Elapsed)),
				("load", load.Number), ("runSec", load.StartedAtSec),
				("connects", Volatile.Read(ref _connects) - load.ConnectsBefore));
		}

		/// <summary>Names the work inside the <c>using</c>, so the requests it makes are logged under that name.</summary>
		/// <param name="isTimed">False when the work outlives the <c>using</c>: its requests are named, no step line.</param>
		public static StepScope? Step(string name, bool isTimed = true) => Waiting is { } load ? new StepScope(load.Clock, name, isTimed) : null;

		/// <summary>Times one request. Null (nothing logged) unless the first picture is waiting on it.</summary>
		public static RequestScope? Request(string kind) =>
			CurrentStep.Value is { } step && Waiting is { } load ? new RequestScope(load.Clock, step, kind) : null;

		private static void Begin(string siteId, bool past) =>
			Volatile.Write(ref _load, new Load(siteId, past, Interlocked.Increment(ref _loads), Volatile.Read(ref _connects), Sec(SinceStart.Elapsed)));

		private static void Abandon(string why)
		{
			if (Interlocked.Exchange(ref _load, null) is not { } load) return;
			RadarDiagnostics.Log("paint", "abandoned", ("was", load.Site), ("mode", load.Past ? "past" : "live"),
				("why", why), ("sec", Sec(load.Clock.Elapsed)));
		}

		// DNS and socket parts finish first and leave their time on the connection they belong to; the connection logs them.
		private static void OnConnectionPart(Activity part)
		{
			if (part.Source.Name != ConnectSource)
			{
				part.Parent?.SetCustomProperty(part.Source.Name, part.Duration);
				return;
			}
			if (!part.OperationName.EndsWith("ConnectionSetup", StringComparison.Ordinal)) return; // a request's wait for one
			Interlocked.Increment(ref _connects);
			var load = Waiting;
			if (load is null && SinceStart.Elapsed > LaunchWindow) return;
			var dns = part.GetCustomProperty(DnsSource) as TimeSpan? ?? TimeSpan.Zero;
			var tcp = part.GetCustomProperty(SocketSource) as TimeSpan? ?? TimeSpan.Zero;
			RadarDiagnostics.Log("paint", "connect", ("host", part.GetTagItem("server.address")?.ToString()),
				("atMs", load is null ? null : Ms(load.Clock.Elapsed - part.Duration)), ("ms", Ms(part.Duration)),
				("dnsMs", Ms(dns)), ("tcpMs", Ms(tcp)), ("tlsMs", Ms(TlsTime(part.Duration, dns, tcp))),
				("ok", part.Status != ActivityStatusCode.Error));
		}

		/// <summary>What is left of a connection after DNS and TCP. .NET's own TLS activity reads about 0 ms, so it is
		/// worked out; on a plain http connection it is only the remainder.</summary>
		internal static TimeSpan TlsTime(TimeSpan whole, TimeSpan dns, TimeSpan tcp) =>
			whole - dns - tcp is { Ticks: > 0 } rest ? rest : TimeSpan.Zero;

		private static double Sec(TimeSpan t) => Math.Round(t.TotalSeconds, 2);
		private static long Ms(TimeSpan t) => (long)Math.Round(t.TotalMilliseconds);

		/// <summary>One named stage: see <see cref="Step"/>.</summary>
		public sealed class StepScope : IDisposable
		{
			private readonly Stopwatch _click;
			private readonly string _name;
			private readonly string? _outer;
			private readonly bool _isTimed;
			private readonly TimeSpan _began;

			internal StepScope(Stopwatch click, string name, bool isTimed)
			{
				(_click, _name, _isTimed, _began, _outer) = (click, name, isTimed, click.Elapsed, CurrentStep.Value);
				CurrentStep.Value = name;
			}

			public void Dispose()
			{
				CurrentStep.Value = _outer;
				if (_isTimed) RadarDiagnostics.Log("paint", "step", ("step", _name), ("atMs", Ms(_began)), ("ms", Ms(_click.Elapsed - _began)));
			}
		}

		/// <summary>One request: see <see cref="Request"/>. Logs on dispose, so a failed one shows too (no kb).</summary>
		public sealed class RequestScope : IDisposable
		{
			private readonly Stopwatch _click;
			private readonly string _step, _kind;
			private readonly TimeSpan _began;
			private TimeSpan? _answered;
			private long? _bytes;

			internal RequestScope(Stopwatch click, string step, string kind) =>
				(_click, _step, _kind, _began) = (click, step, kind, click.Elapsed);

			/// <summary>The server answered; the body follows.</summary>
			public void Answered() => _answered = _click.Elapsed;

			/// <summary>The body is in.</summary>
			public void Received(long bytes) => _bytes = bytes;

			public void Dispose()
			{
				var now = _click.Elapsed;
				RadarDiagnostics.Log("paint", "request", ("step", _step), ("kind", _kind), ("atMs", Ms(_began)), ("ms", Ms(now - _began)),
					("headersMs", _answered is { } a ? Ms(a - _began) : null), ("bodyMs", _answered is { } b ? Ms(now - b) : null),
					("kb", _bytes is { } n ? n / 1024 : null));
			}
		}
	}
}
