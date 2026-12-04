using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Anvil.ViewModels;

namespace Anvil
{
	/// <summary>
	/// Routes JS→C# WebView2 messages (posted by map.js / radar.js) to the view models and the
	/// radar diagnostics. Extracted from MainWindow so the window isn't a giant message switch.
	/// Owns the one-shot map-ready latch.
	///
	/// Each message is a JSON object with a <c>type</c>. Synchronous messages dispatch through the
	/// <see cref="_handlers"/> table (built once in the ctor); <c>mapReady</c> is the one exception — a
	/// one-shot async latch handled inline. The per-message property reads go through the typed helpers
	/// at the bottom (<see cref="Str"/>/<see cref="Dbl"/>/…) instead of repeating the
	/// TryGetProperty/ValueKind dance at every call site.
	/// </summary>
	public sealed class WebMessageRouter
	{
		// The radarRamps payload comes from JS with camelCase keys; deserialize case-insensitively.
		private static readonly JsonSerializerOptions RampJsonOptions = new() { PropertyNameCaseInsensitive = true };

		private readonly MapViewModel _viewModel;

		/// <summary>Serilog-backed log. Deliberately used by ONE handler — <see cref="HandlePageError"/>; the
		/// high-volume <c>radarLog</c> channel stays on <c>Debug.WriteLine</c> so it can't flood the file.</summary>
		private readonly ILogger<WebMessageRouter> _logger;

		// type → handler for every synchronous message. mapReady is NOT here (it's an async one-shot).
		private readonly Dictionary<string, Action<JsonElement>> _handlers;

		private bool _mapReady;

		/// <summary>
		/// Raised once, right after the first map-ready is handled, so the host can run WebView setup
		/// that isn't a view-model concern (e.g. pushing the OS theme accent to the page).
		/// </summary>
		public event Func<Task>? MapReady;

		/// <summary>
		/// A map site key's menu chevron was clicked: (site id, x, y), the point under the key in the page's
		/// client pixels — WebView DIPs at the default zoom. A VIEW concern (it opens a WinUI flyout), so it is
		/// raised for the host rather than routed to a view model.
		/// </summary>
		public event Action<string, double, double>? RadarSiteMenuRequested;

		/// <summary>NATIVE-MAP (bolt-on): the page drew the range rings at (reflectivity m, velocity m, site lat, site lon); 0 = none.</summary>
		public event Action<double, double, double, double>? ScopeReachReported;

		/// <summary>
		/// NATIVE-MAP (bolt-on), radar engine V2: the loop's storm motion as the page now subtracts it for SRV (radar.js
		/// publishAutoMotion, whether its own VAD or the host's): speed m/s, heading deg, whether it was insufficient, and its
		/// source ("Bunkers R", "Mean wind", "NVW", ...; null when insufficient).
		/// </summary>
		public event Action<double, double, bool, string?>? StormMotionReported;

		/// <summary>NATIVE-MAP (bolt-on), radar engine V2 shadow (cutover phase 2): the page decoded frame (index, hasData).</summary>
		public event Action<int, bool>? RadarFrameReadyReported;

		/// <summary>NATIVE-MAP (bolt-on), radar engine V2 shadow: the page's readiness report (activeReady, fillBuilt).</summary>
		public event Action<bool[]?, bool[]?>? BuildProgressReported;

		/// <summary>NATIVE-MAP (bolt-on), radar engine V2 shadow: the page drew the watched frame (index).</summary>
		public event Action<int>? RadarPaintedReported;

		/// <summary>NATIVE-MAP (bolt-on), radar engine V2 shadow: the page's legend table.</summary>
		public event Action<IReadOnlyDictionary<string, Models.RadarRampInfo>?>? RampsReported;

		/// <summary>
		/// FULL-SCREEN (bolt-on): F11 / Escape pressed while the MAP had keyboard focus (map.js) — a focused WebView2
		/// swallows keys, so the window's own F11 accelerator and Esc handler never see them. Raised for the host.
		/// </summary>
		public event Action<string>? HostKeyPressed;

		/// <summary>
		/// NATIVE-MAP (bolt-on), radar engine V2 (docs/radar-cutover-plan.md phase 5): whether the page's radar reports
		/// (frame ready, build progress, painted, storm motion, Inspect value, ring reach) reach the app. False while the
		/// native map shows: V2 makes those reports then, and anything the page still had in flight is dropped. The legend
		/// table (radarRamps) and the diagnostics streams always pass.
		/// </summary>
		public bool RadarFromPage { get; set; } = true;

		public WebMessageRouter(MapViewModel viewModel, ILogger<WebMessageRouter> logger)
		{
			_viewModel = viewModel;
			_logger = logger;
			_handlers = new Dictionary<string, Action<JsonElement>>
			{
				["radarLog"] = HandleRadarLog,
				["radarFrame"] = static root => Services.RadarDiagnostics.JsFrame(root),
				["radarStormMotion"] = HandleStormMotion,
				["radarBuildProgress"] = HandleBuildProgress,
				["radarRender"] = static root => Services.RadarDiagnostics.JsRender(root),
				["radarRamps"] = HandleRadarRamps,
				["radarInspect"] = HandleRadarInspect,
				["radarSiteClick"] = HandleRadarSiteClick,
				// A site key's CHEVRON was clicked (radar-sites.js) — the menu is WinUI, so the host shows it.
				["radarSiteMenu"] = root =>
				{
					if (Str(root, "id") is { Length: > 0 } id)
					{
						RadarSiteMenuRequested?.Invoke(id, Dbl(root, "x"), Dbl(root, "y"));
					}
				},
				// FULL-SCREEN (bolt-on): F11 / Escape with the map focused (map.js) — full screen is the host's.
				["hostKey"] = root =>
				{
					if (Str(root, "key") is { Length: > 0 } key)
					{
						HostKeyPressed?.Invoke(key);
					}
				},
				["stateIsolated"] = HandleStateIsolated,
				// The distance labels' drag handle was let go (radar-scope.js) — persist its bearing, no echo.
				["rangeRingLabelBearing"] = root => _viewModel.Radar.RangeRings.OnLabelBearingDragged(Dbl(root, "deg")),
				// NATIVE-MAP (bolt-on): where the page draws the range rings from and to (radar-scope.js postReach).
				["scopeReach"] = root =>
				{
					if (RadarFromPage) ScopeReachReported?.Invoke(Dbl(root, "refl"), Dbl(root, "vel"), Dbl(root, "lat"), Dbl(root, "lon"));
				},
				["markerClick"] = HandleMarkerClick,
				// A mesoscale discussion's area was clicked (discussions.js) — read it.
				["discussionPicked"] = root =>
				{
					if (root.TryGetProperty("key", out var k) && k.GetString() is { Length: > 0 } key)
					{
						_viewModel.Discussions.SelectByKey(key);
					}
				},
				["markerMoved"] = HandleMarkerMoved,
				["radarFrameReady"] = HandleRadarFrameReady,
				["radarPainted"] = root =>
				{
					if (!RadarFromPage || !root.TryGetProperty("index", out var i)) return;
					_viewModel.Radar.OnRadarPainted(i.GetInt32());
					RadarPaintedReported?.Invoke(i.GetInt32());
				},
				["pageError"] = HandlePageError,
				["radarMemory"] = HandleRadarMemory,
				["radarBookkeeping"] = HandleRadarBookkeeping,
				["perfPan"] = HandlePerfPan,
			};
		}

		/// <summary>
		/// Periodic retained-geometry sample from <c>radar.js</c> (<c>sampleMemory</c>). READ-ONLY telemetry:
		/// how many bytes of decoded geometry the page is holding, plus the heap limit the WebView enforces.
		/// </summary>
		/// <remarks>
		/// ⚠️ Diagnostics stream ONLY, never Serilog — it is periodic, and the point of it is a graphable
		/// series sitting in the same timeline as the frame events and (if it happens again) the
		/// <c>webview.processfailed</c> line. Added to turn the ESTIMATED ~2.1 GB footprint behind the
		/// 2026-09-03 renderer OOM into a measured one; <c>docs/app-notes.md</c> carries that story.
		/// </remarks>
		private static void HandleRadarMemory(JsonElement root) =>
			Services.RadarDiagnostics.Log("js", "memory",
				("frames", Int(root, "frames")), ("cached", Int(root, "cached")),
				("geoms", Int(root, "geoms")), ("grids", Int(root, "grids")),
				("geomMb", Int(root, "geomMb")), ("gridMb", Int(root, "gridMb")),
				("retainedMb", Int(root, "retainedMb")),
				("heapMb", Int(root, "heapMb")), ("heapTotalMb", Int(root, "heapTotalMb")),
				("heapLimitMb", Int(root, "heapLimitMb")));

		/// <summary>
		/// DEV-ONLY (radar.js, <c>?perf=1</c>): one second of the loop's main-thread BOOKKEEPING — the upgrade queue's
		/// scans (pump*) and building the readiness report (prog*) — for perf audit issues 9 + 10. Diagnostics stream
		/// only, as <c>perf.book</c>; the host's handling of each report is in perf.ui's <c>msgBy</c>. Grep <c>perf.book</c>.
		/// </summary>
		private static void HandleRadarBookkeeping(JsonElement root) =>
			Services.RadarDiagnostics.Log("js", "perf.book",
				("pumpN", Int(root, "pumpN")), ("pumpMs", Dbl(root, "pumpMs")), ("pumpMax", Dbl(root, "pumpMax")),
				("progN", Int(root, "progN")), ("progMs", Dbl(root, "progMs")), ("progMax", Dbl(root, "progMax")),
				("frames", Int(root, "frames")));

		/// <summary>
		/// DEV-ONLY frame-time sample for one camera gesture, from <c>perf-probe.js</c>. READ-ONLY
		/// telemetry: how long each rendered frame took while the user was panning or zooming.
		/// </summary>
		/// <remarks>
		/// ⚠️ Only ever fires in a DEBUG build — the probe is imported solely when <c>BuildMapUrl</c>
		/// appends <c>?perf=1</c>, which it does under <c>#if DEBUG</c>. The handler is registered
		/// unconditionally anyway, because a message type that is silently unroutable is worse than a
		/// dictionary entry that never fires.
		/// <para>Diagnostics stream ONLY, never Serilog, for the same reason as
		/// <see cref="HandleRadarMemory"/>: it is a series, and it is only meaningful sitting in the same
		/// timeline as the memory samples and frame events. <c>tools/perf_compare.py</c> reads it from
		/// there.</para>
		/// <para>⚠️ <c>p95</c> and <c>long</c> are the pair worth reading, not <c>p50</c>: a drag that is
		/// smooth apart from four 90 ms stalls has a fine median and feels broken.</para>
		/// <para>⚠️ <c>longPct</c> IS MEANINGLESS WITHOUT <c>cadence</c>/<c>longMs</c>, which is why all
		/// three are logged together. "Long" is relative to the display's measured frame interval, not a
		/// fixed millisecond count: the probe's first version used a flat 32 ms and reported ~98% long on
		/// a 30 Hz machine whose idle cadence is 33.3 ms — including on an empty basemap with no radar
		/// loaded. A sample must carry the calibration it was judged against or the log cannot be read
		/// back later. <c>cal</c> is 0 when the baseline had not settled when the gesture ran.</para>
		/// </remarks>
		private static void HandlePerfPan(JsonElement root) =>
			Services.RadarDiagnostics.Log("js", "perf.pan",
				("n", Int(root, "n")), ("durMs", Int(root, "durMs")),
				("p50", Dbl(root, "p50")), ("p95", Dbl(root, "p95")), ("max", Dbl(root, "max")),
				("long", Int(root, "long")), ("longPct", Dbl(root, "longPct")),
				("cadence", Dbl(root, "cadence")), ("longMs", Dbl(root, "longMs")), ("cal", Int(root, "cal")),
				("panes", Int(root, "panes")),
				("mkAttached", Int(root, "mkAttached")), ("mkShown", Int(root, "mkShown")),
				// Radar-site marker repositioning during the gesture (radar-sites.js takeUpdateStats): calls, summed ms.
				("mkUpd", Int(root, "mkUpd")), ("mkUpdMs", Dbl(root, "mkUpdMs")),
				// Input delivery during the gesture + decode jobs in flight (see perf-probe.js "Input delivery").
				// Read with the perf.ui lines (UiThreadProbe) from the same seconds.
				("inN", Int(root, "inN")), ("inGapP95", Dbl(root, "inGapP95")), ("inGapMax", Dbl(root, "inGapMax")),
				("inGap100", Int(root, "inGap100")), ("inCoal", Int(root, "inCoal")),
				("inLatP95", Dbl(root, "inLatP95")), ("inLatMax", Dbl(root, "inLatMax")),
				("decBusy", Int(root, "decBusy")), ("decPeak", Int(root, "decPeak")), ("decQueued", Int(root, "decQueued")),
				// Radar GL re-uploads during the gesture (radar.js noteUpload): count, summed ms, worst ms.
				("upN", Int(root, "upN")), ("upMs", Int(root, "upMs")), ("upMax", Int(root, "upMax")));

		/// <summary>
		/// An uncaught JS error / rejected promise / failed script load in the page (map.html registers the
		/// handlers as its first script). PURE INSTRUMENTATION.
		/// </summary>
		/// <remarks>
		/// ⚠️ Logged at CRITICAL and NOT batched with the <c>radarLog</c> traffic. <see cref="HandleRadarLog"/>
		/// deliberately stays on <c>Debug.WriteLine</c> because it is a flood; this is the opposite — it should
		/// never fire, and when it does the page is broken in a way the user sees as a blank or half-drawn map.
		/// It goes to BOTH sinks for the same reason <c>MainWindow.OnWebViewProcessFailed</c> does: Serilog is
		/// where a session is reconstructed, and the radar JSONL is the timeline the JS events stop in.
		/// </remarks>
		private void HandlePageError(JsonElement root)
		{
			var kind = Str(root, "kind") ?? "unknown";
			var msg = Str(root, "msg") ?? string.Empty;
			var src = Str(root, "src") ?? string.Empty;
			var line = (int)Dbl(root, "line");
			var col = (int)Dbl(root, "col");
			var stack = Str(root, "stack") ?? string.Empty;

			_logger.LogCritical(
				"Map page error ({Kind}): {Message} at {Source}:{Line}:{Column}. Stack: {Stack}",
				kind, msg, src, line, col, stack);
			Services.RadarDiagnostics.Log("js", "page.error",
				("kind", kind), ("msg", msg), ("src", src), ("line", line), ("col", col), ("stack", stack));
		}

		public async void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
		{
			var message = args.TryGetWebMessageAsString();
			if (string.IsNullOrEmpty(message))
			{
				return;
			}

			try
			{
#if DEBUG
				var started = System.Diagnostics.Stopwatch.GetTimestamp(); // perf.ui: parse + handler
#endif
				using var doc = JsonDocument.Parse(message);
				var root = doc.RootElement;
				if (root.ValueKind != JsonValueKind.Object ||
					!root.TryGetProperty("type", out var typeEl))
				{
					return;
				}
				var type = typeEl.GetString();
				if (type is null)
				{
					return;
				}

				// The page posts {type:"mapReady"} once its map's 'load' fires. It's an async one-shot
				// (awaits host setup + the VM's map-ready fan-out), so it's handled here rather than in the
				// synchronous handler table. Enable style / outlook commands the first time we see it.
				if (type == "mapReady")
				{
					if (!_mapReady)
					{
						_mapReady = true;
						LaunchTiming.Mark("page");
						// Push the theme accent (MapReady) BEFORE the VM's map-ready work, which creates the
						// radar-site markers: their halo reads a CSS var, so setting it first means the markers
						// render in the accent from the start instead of flashing the green fallback for the
						// ~second OnMapsReadyAsync takes.
						if (MapReady is not null)
						{
							await MapReady.Invoke();
						}
						await _viewModel.OnMapsReadyAsync();
						LaunchTiming.Mark("map-ready");
						LaunchTiming.LogMarks(_logger);
					}
					return;
				}

				if (_handlers.TryGetValue(type, out var handler))
				{
#if DEBUG
					// perf.ui: what each routed message costs the UI thread.
					handler(root);
					UiThreadProbe.NoteMessage(type, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds);
#else
					handler(root);
#endif
				}
			}
			catch (JsonException)
			{
				// Ignore malformed messages from the page.
			}
		}

		// ── Handlers (one per message type) ─────────────────────────────────────────────────────────────

		// Free-form diagnostics line from radar.js (also echoed to the VS Output window, off this thread — RadarEcho).
		private static void HandleRadarLog(JsonElement root)
		{
			if (root.TryGetProperty("msg", out var msgEl))
			{
				var msg = msgEl.GetString();
				var t0 = System.Diagnostics.Stopwatch.GetTimestamp(); // perf audit issue 12: the echo's cost (perf.ui diagEchoMs)
				EchoRadarLog(msg);
				Services.RadarPerfCounters.NoteDiagEcho(System.Diagnostics.Stopwatch.GetTimestamp() - t0);
				if (msg is not null) Services.RadarDiagnostics.JsLog(msg);
			}
		}

		// Debug-only like the Debug.WriteLine it wraps: in Release the call (and RadarEcho's queue + reader) never exist.
		[System.Diagnostics.Conditional("DEBUG")]
		private static void EchoRadarLog(string? msg) => RadarEcho.Lines.Writer.TryWrite($"[radar-js] {msg}");

		/// <summary>
		/// ⚠️ The <c>[radar-js]</c> Output-window echo is written by ONE background reader, never on the UI thread.
		/// Under the VS debugger a Debug.WriteLine cost ~7 ms of UI time per line (up to ~44 ms when a load's burst
		/// flooded the Output window) — ~1.25 s per run, measured (perf audit issue 12, 2026-10-13). A single reader
		/// keeps the lines in order.
		/// </summary>
		private static class RadarEcho
		{
			public static readonly System.Threading.Channels.Channel<string> Lines =
				System.Threading.Channels.Channel.CreateUnbounded<string>(new() { SingleReader = true });

			static RadarEcho()
			{
				_ = Task.Run(async () =>
				{
					await foreach (var line in Lines.Reader.ReadAllAsync().ConfigureAwait(false))
						System.Diagnostics.Debug.WriteLine(line);
				});
			}
		}

		// The automatic (VAD-derived) storm motion the WebView computed for the displayed volume's
		// full-volume wind profile — drives the App Settings "Auto" readout. speed is m/s; the VM
		// converts to knots. `insufficient` means the profile was too shallow to trust.
		private void HandleStormMotion(JsonElement root)
		{
			if (!RadarFromPage) return;
			_viewModel.Radar.SetAutoStormMotion(
				Dbl(root, "speedMs"), Dbl(root, "dirDeg"), Str(root, "source"), Flag(root, "insufficient"),
				Str(root, "why"), Str(root, "tier"));
			// NATIVE-MAP (bolt-on), radar engine V2: the native SRV subtracts the same motion.
			StormMotionReported?.Invoke(Dbl(root, "speedMs"), Dbl(root, "dirDeg"), Flag(root, "insufficient"), Str(root, "source"));
		}

		// Build progress: per frame, the visible panes' products built (activeReady — holds playback at the built
		// frontier), refl+velocity built (fillBuilt — the scrubber fill; SRV deliberately out), and which frames a
		// worker is decoding right now (the loading screen's build cells). The kinds of "ready": RadarViewModel.
		private void HandleBuildProgress(JsonElement root)
		{
			if (!RadarFromPage) return;
			var activeReady = BoolArray(root, "activeReady");
			var fillBuilt = BoolArray(root, "fillBuilt");
			_viewModel.Radar.SetBuildProgress(
				Int(root, "built"), Int(root, "total"), activeReady, fillBuilt, BoolArray(root, "decoding"));
			BuildProgressReported?.Invoke(activeReady, fillBuilt);
		}

		// The FULL ramp table keyed by product id, pushed ONCE when radar-ramps.js loads. ⚠️ This is the only
		// ramp feed: each RadarProductOption keeps its own ramp, and a pane's notch resolves the legend it
		// draws LOCALLY from the option its product selector holds — so no per-switch push is needed.
		private void HandleRadarRamps(JsonElement root)
		{
			if (root.TryGetProperty("ramps", out var rampsEl))
			{
				var ramps = JsonSerializer.Deserialize<Dictionary<string, Models.RadarRampInfo>>(
					rampsEl.GetRawText(), RampJsonOptions);
				_viewModel.Radar.SetAllRamps(ramps);
				RampsReported?.Invoke(ramps);
			}
		}

		// Inspect-mode value under the cursor (pushed from radar.js as the pointer moves) — drives the live
		// tick on that pane's chip ramp. has=false clears it. `pane` says WHICH pane reported: Inspect is
		// one cursor over the map, but each pane reads its own product's grid at that point, so the panes
		// report independently.
		private void HandleRadarInspect(JsonElement root)
		{
			if (!RadarFromPage) return;
			var has = Flag(root, "has");
			double? val = has ? DblOrNull(root, "value") : null;
			_viewModel.Radar.SetInspectValue(Int(root, "pane"), val);
		}

		// A radar site marker was clicked.
		private void HandleRadarSiteClick(JsonElement root)
		{
			if (root.TryGetProperty("id", out var siteEl))
			{
				_viewModel.Radar.OnRadarSiteClicked(siteEl.GetString());
			}
		}

		// State Isolation reported which state is isolated (name) or that it cleared (name absent/null).
		private void HandleStateIsolated(JsonElement root) =>
			_viewModel.StateIso.OnStateIsolated(Str(root, "name"));

		// A map marker (e.g. the user-location marker) was clicked — select it for editing.
		private void HandleMarkerClick(JsonElement root)
		{
			if (root.TryGetProperty("id", out var mIdEl))
			{
				_viewModel.Markers.OnMarkerClicked(mIdEl.GetString());
			}
		}

		// A draggable marker was moved — record the refined position (needs all three fields).
		private void HandleMarkerMoved(JsonElement root)
		{
			if (root.TryGetProperty("id", out var idEl) &&
				root.TryGetProperty("lng", out var lngEl) &&
				root.TryGetProperty("lat", out var latEl))
			{
				_viewModel.Markers.OnMarkerMoved(idEl.GetString(), lngEl.GetDouble(), latEl.GetDouble());
			}
		}

		// A radar loop frame finished decoding in the WebView.
		private void HandleRadarFrameReady(JsonElement root)
		{
			if (RadarFromPage && root.TryGetProperty("index", out var idxEl))
			{
				_viewModel.Radar.OnRadarFrameReady(idxEl.GetInt32(), Flag(root, "hasData"));
				RadarFrameReadyReported?.Invoke(idxEl.GetInt32(), Flag(root, "hasData"));
			}
		}

		// ── Typed JSON readers: pull a named property with a sane default, so a missing/mistyped field
		//    degrades gracefully instead of throwing. ────────────────────────────────────────────────────

		// True only when the named property is present and JSON `true`.
		private static bool Flag(JsonElement root, string name) =>
			root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.True;

		private static double Dbl(JsonElement root, string name, double fallback = 0) =>
			root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : fallback;

		private static double? DblOrNull(JsonElement root, string name) =>
			root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetDouble() : null;

		private static int Int(JsonElement root, string name, int fallback = 0) =>
			root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Number ? el.GetInt32() : fallback;

		private static string? Str(JsonElement root, string name) =>
			root.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

		// A JSON bool array → bool[] (each element true iff JSON `true`), or null when the field is absent
		// or not an array. Used for the per-frame ready/complete flags.
		private static bool[]? BoolArray(JsonElement root, string name)
		{
			if (!root.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.Array)
			{
				return null;
			}
			var arr = new bool[el.GetArrayLength()];
			var i = 0;
			foreach (var e in el.EnumerateArray())
			{
				arr[i++] = e.ValueKind == JsonValueKind.True;
			}
			return arr;
		}
	}
}
