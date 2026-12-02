using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// RADAR ENGINE V2, cutover phase 2 (docs/radar-cutover-plan.md): V2 works out every report the map page sends V1's
	/// loop (frame ready, build progress, painted, the range rings' reach, the legend colours) while the page still sends
	/// them, and this compares the two and writes where they disagree. Nothing here feeds V1; it only logs.
	/// </summary>
	/// <remarks>
	/// The two engines decode at different speeds and in a different order, so the comparisons are by CONTENT, never by
	/// moment:
	/// <list type="bullet">
	/// <item>Frame ready: per frame file, whether it has data, once both sides have said (a line only on a disagreement).</item>
	/// <item>Build progress: each side's latest report, compared when both have the whole loop ready for the visible
	/// panes ("settled"), when both have the whole scrubber fill ("filled"), and when the loop ends ("end"), with how long
	/// each side took from the loop's start.</item>
	/// <item>Painted: per watch (a new live frame), how long each side took to draw it.</item>
	/// <item>Reach: the shown frame's reflectivity and velocity reach, within a metre (a line when agreement changes).</item>
	/// <item>Ramps: the legend table, once, product by product.</item>
	/// </list>
	/// Every line goes to <c>log(category, fields)</c>; the app writes them to the radar diagnostics as sub "v2".
	/// </remarks>
	public sealed class RadarReportShadow
	{
		private readonly Action<string, (string Key, object? Value)[]> _log;
		private readonly Func<double> _nowMs;

		public RadarReportShadow(Action<string, (string Key, object? Value)[]> log, Func<double> nowMs)
		{
			_log = log;
			_nowMs = nowMs;
			_loopStartMs = nowMs();
		}

		private double _loopStartMs;
		private int _loop;

		/// <summary>A new loop (or none): the last one's summary is written and everything starts again.</summary>
		public void BeginLoop()
		{
			Summarize("end");
			FinishPaintWatch("loop");
			_frames.Clear();
			_page = new ProgressSide();
			_v2 = new ProgressSide();
			_bothSettled = false;
			_bothFilled = false;
			_reported = false;
			_pageReach = _v2Reach = null;
			_reachAgree = null;
			_loopStartMs = _nowMs();
			_loop++;
		}

		// ── Frame ready ──────────────────────────────────────────────────────────────────────────────────

		private sealed class FrameEntry
		{
			public bool? Page;
			public bool? V2;
			public bool? Agree;
		}

		private readonly Dictionary<string, FrameEntry> _frames = new();

		/// <summary>The page decoded a frame (radarFrameReady), named by the file now at its index.</summary>
		public void PageFrameReady(string? url, bool hasData)
		{
			if (url is null)
				return;
			Entry(url).Page = hasData;
			CompareFrame(url);
		}

		/// <summary>V2 decoded a frame: whether any product has data (radar.js res.empty, negated).</summary>
		public void V2FrameReady(string url, bool hasData)
		{
			Entry(url).V2 = hasData;
			CompareFrame(url);
		}

		private FrameEntry Entry(string url)
		{
			_reported = true;
			if (!_frames.TryGetValue(url, out var entry))
				_frames[url] = entry = new FrameEntry();
			return entry;
		}

		private void CompareFrame(string url)
		{
			var e = _frames[url];
			if (e.Page is not { } page || e.V2 is not { } v2)
				return;
			var agree = page == v2;
			if (e.Agree == agree)
				return;
			e.Agree = agree;
			if (!agree)
				_log("frame.disagree", [("file", FileName(url)), ("page", page), ("v2", v2)]);
		}

		// ── Build progress ───────────────────────────────────────────────────────────────────────────────

		private sealed class ProgressSide
		{
			public bool[]? Active;
			public bool[]? Fill;
			public int Reports;
			public double? ActiveMs;
			public double? FillMs;
		}

		private ProgressSide _page = new();
		private ProgressSide _v2 = new();
		private bool _bothSettled;
		private bool _bothFilled;
		private bool _reported;

		/// <summary>The page's radarBuildProgress (activeReady, fillBuilt).</summary>
		public void PageProgress(bool[]? activeReady, bool[]? fillBuilt) => Progress(_page, activeReady, fillBuilt);

		/// <summary>V2's own report (<see cref="RadarBuildProgress.Compute"/>).</summary>
		public void V2Progress(bool[] activeReady, bool[] fillBuilt) => Progress(_v2, activeReady, fillBuilt);

		private void Progress(ProgressSide side, bool[]? active, bool[]? fill)
		{
			_reported = true;
			side.Active = active ?? [];
			side.Fill = fill ?? [];
			side.Reports++;
			var ms = Math.Round(_nowMs() - _loopStartMs);
			// When it FIRST became whole this time (a live frame added later makes it unwhole again).
			side.ActiveMs = AllTrue(side.Active) ? side.ActiveMs ?? ms : null;
			side.FillMs = AllTrue(side.Fill) ? side.FillMs ?? ms : null;
			// A line when both sides first have the visible products on every frame, and again when both have the fill.
			// Only over the same number of frames: the page's list grows as frames decode while V2's holds every frame the
			// host has added, so a page whole over its first few frames is not yet the loop.
			var other = OtherOf(side);
			var sameLength = side.Active.Length == other.Active?.Length;
			var bothActive = sameLength && side.ActiveMs is not null && other.ActiveMs is not null;
			var bothFill = sameLength && side.FillMs is not null && other.FillMs is not null;
			if (bothActive && !_bothSettled)
				Summarize("settled");
			if (bothFill && !_bothFilled)
			{
				_reported = true;
				Summarize("filled");
			}
			_bothSettled = bothActive;
			_bothFilled = bothFill;
		}

		private ProgressSide OtherOf(ProgressSide side) => ReferenceEquals(side, _page) ? _v2 : _page;

		private static bool AllTrue(bool[] flags) => flags.Length > 0 && flags.All(f => f);

		// One line for the frames and one for the progress, at a settle or when the loop ends (if anything was reported).
		private void Summarize(string when)
		{
			if (!_reported)
				return;
			_reported = false;
			var both = _frames.Values.Where(e => e.Page is not null && e.V2 is not null).ToList();
			_log("frames.compare",
			[
				("when", when), ("loop", _loop), ("frames", _frames.Count), ("both", both.Count),
				("agree", both.Count(e => e.Page == e.V2)),
				("pageOnly", _frames.Values.Count(e => e.Page is not null && e.V2 is null)),
				("v2Only", _frames.Values.Count(e => e.Page is null && e.V2 is not null)),
				// Which files only one side reported (the first 20 each), to find out why.
				("pageOnlyFiles", OneSided(e => e.Page is not null && e.V2 is null)),
				("v2OnlyFiles", OneSided(e => e.Page is null && e.V2 is not null)),
			]);
			_log("progress.compare",
			[
				("when", when), ("loop", _loop),
				("pageTotal", _page.Active?.Length), ("v2Total", _v2.Active?.Length),
				("activeAgree", SameFlags(_page.Active, _v2.Active)), ("activeDiff", DiffIndices(_page.Active, _v2.Active)),
				("fillAgree", SameFlags(_page.Fill, _v2.Fill)), ("fillDiff", DiffIndices(_page.Fill, _v2.Fill)),
				("pageActiveMs", _page.ActiveMs), ("v2ActiveMs", _v2.ActiveMs),
				("pageFillMs", _page.FillMs), ("v2FillMs", _v2.FillMs),
				("pageReports", _page.Reports), ("v2Reports", _v2.Reports),
			]);
		}

		private string? OneSided(Func<FrameEntry, bool> which)
		{
			var names = _frames.Where(kv => which(kv.Value)).Select(kv => FileName(kv.Key)).Take(20).ToList();
			return names.Count == 0 ? null : string.Join(",", names);
		}

		private static bool SameFlags(bool[]? a, bool[]? b) => a is not null && b is not null && a.SequenceEqual(b);

		// The indices where the two differ, as "3,7,12" (a length mismatch counts every index past the shorter); null when none.
		private static string? DiffIndices(bool[]? a, bool[]? b)
		{
			if (a is null || b is null)
				return null;
			var diff = Enumerable.Range(0, Math.Max(a.Length, b.Length))
				.Where(i => i >= a.Length || i >= b.Length || a[i] != b[i]).ToList();
			return diff.Count == 0 ? null : string.Join(",", diff);
		}

		// ── Painted ──────────────────────────────────────────────────────────────────────────────────────

		private (int Index, double StartMs, double? PageMs, double? V2Ms)? _watch;

		/// <summary>V1 armed a paint watch for a new live frame (MapService.WatchRadarPaintAsync).</summary>
		public void Watch(int index)
		{
			FinishPaintWatch("rearmed");
			_watch = (index, _nowMs(), null, null);
		}

		public void PagePainted(int index) => Painted(index, page: true);

		public void V2Painted(int index) => Painted(index, page: false);

		private void Painted(int index, bool page)
		{
			if (_watch is not { } w || w.Index != index)
				return;
			var ms = Math.Round(_nowMs() - w.StartMs);
			w = (w.Index, w.StartMs, page ? w.PageMs ?? ms : w.PageMs, page ? w.V2Ms : w.V2Ms ?? ms);
			_watch = w;
			if (w.PageMs is not null && w.V2Ms is not null)
				FinishPaintWatch("both");
		}

		private void FinishPaintWatch(string why)
		{
			if (_watch is not { } w)
				return;
			_watch = null;
			_log("painted.compare", [("index", w.Index), ("why", why), ("pageMs", w.PageMs), ("v2Ms", w.V2Ms)]);
		}

		// ── Reach ────────────────────────────────────────────────────────────────────────────────────────

		private (double Refl, double Vel)? _pageReach;
		private (double Refl, double Vel)? _v2Reach;
		private bool? _reachAgree;

		/// <summary>The page drew the range rings (scopeReach), in metres; zero = none.</summary>
		public void PageReach(double refl, double vel)
		{
			_pageReach = refl > 0 ? (refl, vel) : null;
			CompareReach();
		}

		/// <summary>The reach of the frame V2 shows, in metres.</summary>
		public void V2Reach(double refl, double vel)
		{
			_v2Reach = refl > 0 ? (refl, vel) : null;
			CompareReach();
		}

		private void CompareReach()
		{
			if (_pageReach is not { } page || _v2Reach is not { } v2)
				return;
			var agree = Math.Abs(page.Refl - v2.Refl) < 1 && Math.Abs(page.Vel - v2.Vel) < 1;
			if (_reachAgree == agree)
				return;
			_reachAgree = agree;
			_log("reach.compare",
			[
				("agree", agree), ("pageRefl", Math.Round(page.Refl, 1)), ("v2Refl", Math.Round(v2.Refl, 1)),
				("pageVel", Math.Round(page.Vel, 1)), ("v2Vel", Math.Round(v2.Vel, 1)),
			]);
		}

		// ── Ramps ────────────────────────────────────────────────────────────────────────────────────────

		private IReadOnlyDictionary<string, RadarRampInfo>? _pageRamps;
		private IReadOnlyDictionary<string, RadarRampInfo>? _v2Ramps;
		private bool _rampsCompared;

		/// <summary>The page's legend table (radarRamps), once on load.</summary>
		public void PageRamps(IReadOnlyDictionary<string, RadarRampInfo>? ramps)
		{
			_pageRamps = ramps;
			CompareRamps();
		}

		/// <summary>The same table, built by V2 from radar-ramp-tables.js (<see cref="RadarRamps.Legend"/>).</summary>
		public void V2Ramps(IReadOnlyDictionary<string, RadarRampInfo>? ramps)
		{
			_v2Ramps = ramps;
			CompareRamps();
		}

		private void CompareRamps()
		{
			if (_rampsCompared || _pageRamps is not { } page || _v2Ramps is not { } v2)
				return;
			_rampsCompared = true;
			var differ = page.Keys.Intersect(v2.Keys).OrderBy(k => k)
				.Select(k => RampDifference(page[k], v2[k]) is { } d ? k + ": " + d : null)
				.OfType<string>().ToList();
			var pageOnly = page.Keys.Except(v2.Keys).OrderBy(k => k).ToList();
			var v2Only = v2.Keys.Except(page.Keys).OrderBy(k => k).ToList();
			_log("ramps.compare",
			[
				("agree", differ.Count == 0 && pageOnly.Count == 0 && v2Only.Count == 0),
				("ramps", page.Count), ("pageOnly", pageOnly.Count == 0 ? null : string.Join(",", pageOnly)),
				("v2Only", v2Only.Count == 0 ? null : string.Join(",", v2Only)),
				("differ", differ.Count == 0 ? null : string.Join("; ", differ)),
			]);
		}

		/// <summary>The first way two legend ramps differ, or null when they are the same (values to 1e-9).</summary>
		public static string? RampDifference(RadarRampInfo a, RadarRampInfo b)
		{
			if (a.Label != b.Label) return $"label {a.Label} / {b.Label}";
			if (a.Unit != b.Unit) return $"unit {a.Unit} / {b.Unit}";
			if (!Near(a.Min, b.Min) || !Near(a.Max, b.Max)) return $"range {a.Min}..{a.Max} / {b.Min}..{b.Max}";
			if (a.Interpolate != b.Interpolate) return $"interpolate {a.Interpolate} / {b.Interpolate}";
			if (a.Stops.Count != b.Stops.Count) return $"stops {a.Stops.Count} / {b.Stops.Count}";
			for (var i = 0; i < a.Stops.Count; i++)
			{
				var (x, y) = (a.Stops[i], b.Stops[i]);
				if (!Near(x.V, y.V)) return $"stop {i} value {x.V} / {y.V}";
				if (!x.Color.SequenceEqual(y.Color)) return $"stop {i} colour {string.Join(",", x.Color)} / {string.Join(",", y.Color)}";
			}
			return null;
		}

		private static bool Near(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Abs(a));

		// The file name at the end of a frame URL (no folders, so the log carries nothing private).
		private static string FileName(string url)
		{
			var cut = url.LastIndexOf('/');
			return cut >= 0 ? url[(cut + 1)..] : url;
		}
	}
}
