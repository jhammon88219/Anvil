using System;
using System.Collections.Generic;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>A wind at a height above the radar: metres, and the eastward (U) and northward (V) components in m/s.</summary>
	public readonly record struct RadarWindPoint(double Height, double U, double V);

	/// <summary>RADAR ENGINE V2: a Doppler cut's dealiased velocity, gate by gate on the cut's radials.</summary>
	public sealed class RadarVelocityField
	{
		internal RadarVelocityField(RadarSweep sweep, double[] values, byte[] rangeFolded, IReadOnlyList<RadarWindPoint> windProfile, string info)
		{
			Sweep = sweep;
			Values = values;
			RangeFolded = rangeFolded;
			WindProfile = windProfile;
			Info = info;
		}

		/// <summary>The cut's raw velocity: its radials, geometry and Nyquist.</summary>
		public RadarSweep Sweep { get; }

		/// <summary>Dealiased m/s, radial by radial, <see cref="RadarSweep.Gates"/> to a radial; NaN where there is none.</summary>
		public double[] Values { get; }

		/// <summary>1 where the gate is range folded (it has no value), radial by radial.</summary>
		public byte[] RangeFolded { get; }

		/// <summary>This cut's VAD wind profile, fit from the dealiased result: the seed for the loop's next decodes.</summary>
		public IReadOnlyList<RadarWindPoint> WindProfile { get; }

		/// <summary>One line of diagnostics (regions, value range, seed shift, solver iterations, pair counts), as V1 logs it.</summary>
		public string Info { get; }
	}

	/// <summary>
	/// RADAR ENGINE V2: velocity as V1 builds it (radar-decode.js velocityDealiased), PORTED LINE FOR LINE so the result is
	/// gate-for-gate identical to V1's (the user's bar, 2026-12-01): region dealias (dealiasSweepCore), the temporal seed
	/// anchor (seedExpectedVr), the dual-PRF pair unfold (pairUnfold, VCP 112) and the cut's VAD wind profile
	/// (vadFitFromRadials). Read docs/velocity-dealias.md for WHY each step is as it is; the comments here say only where the
	/// port has to be careful to match.
	/// </summary>
	/// <remarks>
	/// Matching rules: Float64 throughout (Float32 flips folds); every loop in V1's order, so sums add up identically;
	/// JavaScript's Math.round (ties go UP) via <see cref="JsRound"/>, never C#'s Math.Round (ties go to even); edges kept in
	/// insertion order, as a JavaScript Map iterates. Sines and cosines can differ from V8's in the last bit, which can
	/// only matter at an exact tie.
	/// </remarks>
	public static class RadarVelocity
	{
		private const int IntervalSplits = 3;
		private const int EdgeSkip = 100;
		private const double DealiasWmin = 0.1;
		private const double DealiasUnc = 0.25;
		private const double DealiasCgTol = 1e-6;
		private const int DealiasCgMaxIt = 5000;
		private static readonly int[] SeedShiftOrder = [0, -1, 1, -2, 2, -3, 3];
		private const double D2R = Math.PI / 180;
		private const double AeM = 8494667;

		private const double PairTol = 4.0;
		private const double PairMargin = 5.0;
		private const double PairRefTol = 8.0;
		private const double PairSpeckleTol = 10.0;
		private const int PairRefRays = 2, PairRefGates = 5;
		private const double PairMinNyqGap = 1.0;

		private const int VadMinPts = 30;
		private const int VadMinCoverageDeg = 180;
		private const int VadCoverageBinDeg = 10;
		private const double VadMaxResid = 5.0;
		private const double VadSymmetryMax = 7.0;
		private const int VadFitPasses = 2;
		private const double VadMaxSpeed = 60;
		private const double VadMinRangeM = 10000;
		private const double VadMaxRangeM = 60000;

		/// <summary>
		/// The Doppler cut's dealiased velocity, anchored to <paramref name="seed"/> (the loop's latest wind profile; null or
		/// empty: the "mean fold is about 0" anchor). Null when the file has no Doppler cut.
		/// </summary>
		public static RadarVelocityField? Decode(RadarTilt tilt, IReadOnlyList<RadarWindPoint>? seed)
		{
			ArgumentNullException.ThrowIfNull(tilt);
			if (tilt.DopplerCut is not { } elev || tilt.Sweep(elev, "VEL") is not { } a)
				return null;
			var (raw, folded) = Field(a);
			var (values, info) = Dealias(a, raw, seed);
			var outFolded = folded;
			if (FindPairCut(tilt, elev, a) is { } pair)
			{
				var (pairValues, pairFolded, pairInfo) = PairUnfold(a, raw, folded, pair, values);
				values = pairValues;
				outFolded = pairFolded;
				info += pairInfo;
			}
			return new RadarVelocityField(a, values, outFolded, VadFit(a, values), info);
		}

		/// <summary>
		/// STORM-RELATIVE velocity (radar-decode.js buildSrv): each gate's dealiased velocity minus the storm motion's
		/// component along its beam, V - S cos(az - dir), S in m/s and dir the heading the storm moves toward. The term is
		/// per radial (azimuth only), so it is a cheap pass over the dealiased field; S = 0 gives velocity back.
		/// </summary>
		public static double[] StormRelative(RadarVelocityField field, double speedMs, double directionDeg)
		{
			ArgumentNullException.ThrowIfNull(field);
			var sweep = field.Sweep;
			var g = sweep.Gates;
			var srv = (double[])field.Values.Clone();
			for (var r = 0; r < sweep.Radials; r++)
			{
				if (!sweep.HasData[r]) continue;
				double az = sweep.Azimuths[r];
				var off = speedMs * Math.Cos((az - directionDeg) * D2R);
				var rowBase = r * g;
				for (var j = 0; j < g; j++)
				{
					var v = field.Values[rowBase + j];
					if (!double.IsNaN(v)) srv[rowBase + j] = v - off;
				}
			}
			return srv;
		}

		/// <summary>JavaScript's Math.round: the nearest integer, a half going up.</summary>
		public static double JsRound(double x)
		{
			var floor = Math.Floor(x);
			return x - floor >= 0.5 ? floor + 1 : floor;
		}

		// The raw velocity as V1's decoder gives it: (code - offset) / scale, null (NaN) for codes 0 and 1, code 1 range folded.
		private static (double[] Values, byte[] Folded) Field(RadarSweep sweep)
		{
			var values = new double[sweep.Codes.Length];
			var folded = new byte[sweep.Codes.Length];
			for (var i = 0; i < values.Length; i++)
			{
				var code = sweep.Codes[i];
				values[i] = code >= 2 ? (code - sweep.Offset) / sweep.Scale : double.NaN;
				if (code == 1)
					folded[i] = 1;
			}
			return (values, folded);
		}

		// sweepNyquist: the median of the radials' Nyquists (sorted, the upper middle).
		private static double SweepNyquist(RadarSweep sweep) => Median(sweep.Nyquist.Where(n => !double.IsNaN(n)));

		// medianElevationAngle: every radial's angle. sweepAngle: every eighth radial's.
		internal static double MedianElevation(RadarSweep sweep, int step = 1) =>
			Median(sweep.Elevations.Where((_, i) => i % step == 0).Select(e => (double)e).Where(double.IsFinite));

		private static double Median(IEnumerable<double> values)
		{
			var sorted = values.OrderBy(v => v).ToArray();
			return sorted.Length == 0 ? double.NaN : sorted[sorted.Length >> 1];
		}

		// ── dealiasSweepCore ──────────────────────────────────────────────────────────────────────────────────────────
		private static (double[] Values, string Info) Dealias(RadarSweep sweep, double[] vel, IReadOnlyList<RadarWindPoint>? seed)
		{
			var med = SweepNyquist(sweep);
			if (!double.IsFinite(med))
				return (vel, "");
			var n = sweep.Radials;
			var g = sweep.Gates;
			if (n == 0 || g == 0)
				return (vel, "");
			var nyq = med;
			var nyq2 = 2 * med;

			// 1. Segment into bands; connected components per band (label < 0 = masked / unlabeled).
			double vLo = double.PositiveInfinity, vHi = double.NegativeInfinity;
			foreach (var v in vel)
			{
				if (v < vLo) vLo = v;
				if (v > vHi) vHi = v;
			}
			var interval = nyq2 / IntervalSplits;
			var addStart = vHi > nyq ? (int)Math.Ceiling((vHi - nyq) / interval) : 0;
			var addEnd = vLo < -nyq ? (int)Math.Ceiling(-(vLo + nyq) / interval) : 0;
			var bandStart = -nyq - addEnd * interval;
			var bands = IntervalSplits + addStart + addEnd;

			var label = new int[n * g];
			Array.Fill(label, -1);
			var regionCnt = new List<int>();
			var stack = new Stack<int>();
			for (var b = 0; b < bands; b++)
			{
				var lmin = bandStart + b * interval;
				var lmax = lmin + interval;
				for (var r0 = 0; r0 < n; r0++)
				{
					for (var j0 = 0; j0 < g; j0++)
					{
						var id0 = r0 * g + j0;
						if (label[id0] != -1) continue;
						var v0 = vel[id0];
						if (!(v0 >= lmin && v0 < lmax)) continue;
						var rid = regionCnt.Count;
						regionCnt.Add(0);
						stack.Clear();
						stack.Push(id0);
						label[id0] = rid;
						while (stack.Count > 0)
						{
							var id = stack.Pop();
							var r = id / g;
							var j = id % g;
							regionCnt[rid]++;
							var rowBase = r * g;
							int id2;
							double vv;
							if (j > 0) { id2 = rowBase + j - 1; if (label[id2] == -1) { vv = vel[id2]; if (vv >= lmin && vv < lmax) { label[id2] = rid; stack.Push(id2); } } }
							if (j + 1 < g) { id2 = rowBase + j + 1; if (label[id2] == -1) { vv = vel[id2]; if (vv >= lmin && vv < lmax) { label[id2] = rid; stack.Push(id2); } } }
							var ru = (r - 1 + n) % n; id2 = ru * g + j; if (label[id2] == -1) { vv = vel[id2]; if (vv >= lmin && vv < lmax) { label[id2] = rid; stack.Push(id2); } }
							var rd = (r + 1) % n; id2 = rd * g + j; if (label[id2] == -1) { vv = vel[id2]; if (vv >= lmin && vv < lmax) { label[id2] = rid; stack.Push(id2); } }
						}
					}
				}
			}
			var numReg = regionCnt.Count;
			if (numReg < 2)
				return (vel, "");

			// 2. Edges, kept per lower region in the order they were first met (a JavaScript Map's order).
			var edgesOf = new List<int>[numReg];
			for (var i = 0; i < numReg; i++) edgesOf[i] = new List<int>();
			var edgeIndex = new Dictionary<long, int>();
			var edgeHi = new List<int>();
			var edgeCount = new List<int>();
			var edgeSum = new List<double>();
			void AddEdge(int ea, int eb, double dv)
			{
				if (ea > eb) { (ea, eb) = (eb, ea); dv = -dv; }
				var key = (long)ea * numReg + eb;
				if (!edgeIndex.TryGetValue(key, out var e))
				{
					e = edgeHi.Count;
					edgeIndex[key] = e;
					edgeHi.Add(eb);
					edgeCount.Add(0);
					edgeSum.Add(0);
					edgesOf[ea].Add(e);
				}
				edgeCount[e]++;
				edgeSum[e] += dv / nyq2;
			}
			for (var r = 0; r < n; r++)
			{
				var rowBase = r * g;
				for (var j = 0; j < g; j++)
				{
					var la = label[rowBase + j];
					if (la < 0) continue;
					var va = vel[rowBase + j];
					int jj = j + 1, s = 0;
					while (jj < g && label[rowBase + jj] < 0 && s < EdgeSkip) { jj++; s++; }
					if (jj < g) { var lb = label[rowBase + jj]; if (lb >= 0 && lb != la) AddEdge(la, lb, va - vel[rowBase + jj]); }
					var rr = (r + 1) % n; s = 0;
					while (rr != r && label[rr * g + j] < 0 && s < EdgeSkip) { rr = (rr + 1) % n; s++; }
					if (rr != r) { var lb = label[rr * g + j]; if (lb >= 0 && lb != la) AddEdge(la, lb, va - vel[rr * g + j]); }
				}
			}

			// 3. Relative folds: one weighted least-squares solve over the region graph.
			var ea2 = new List<int>();
			var eb2 = new List<int>();
			var ew = new List<double>();
			var et = new List<double>();
			for (var a = 0; a < numReg; a++)
			{
				foreach (var e in edgesOf[a])
				{
					var d = edgeSum[e] / edgeCount[e];
					var t = JsRound(d);
					ea2.Add(a); eb2.Add(edgeHi[e]); et.Add(t);
					ew.Add(edgeCount[e] * (1 - (1 - DealiasWmin) * Math.Min(1, 2 * Math.Abs(d - t))));
				}
			}
			var edges = ea2.Count;
			var deg = new double[numReg];
			for (var i = 0; i < edges; i++) { deg[ea2[i]] += ew[i]; deg[eb2[i]] += ew[i]; }

			var parent = new int[numReg];
			for (var i = 0; i < numReg; i++) parent[i] = i;
			int Root(int x)
			{
				while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
				return x;
			}
			for (var i = 0; i < edges; i++)
			{
				var ra = Root(ea2[i]);
				var rb = Root(eb2[i]);
				if (ra != rb) { if (ra < rb) parent[rb] = ra; else parent[ra] = rb; }
			}
			var pinOf = new int[numReg];
			Array.Fill(pinOf, -1);
			for (var i = 0; i < numReg; i++)
			{
				var c = Root(i);
				var p = pinOf[c];
				if (p < 0 || regionCnt[i] > regionCnt[p]) pinOf[c] = i;
			}
			var pinned = new bool[numReg];
			for (var i = 0; i < numReg; i++) if (pinOf[i] >= 0) pinned[pinOf[i]] = true;

			var cgIters = "";
			double[] SolveFolds(bool[] fixedRegion, double[] x0)
			{
				var rhs = new double[numReg];
				for (var i = 0; i < edges; i++)
				{
					int a = ea2[i], b = eb2[i];
					double w = ew[i], wt = w * et[i];
					rhs[a] -= wt; rhs[b] += wt;
					if (fixedRegion[b]) rhs[a] += w * x0[b];
					if (fixedRegion[a]) rhs[b] += w * x0[a];
				}
				var x = new double[numReg];
				var dinv = new double[numReg];
				for (var i = 0; i < numReg; i++)
				{
					if (fixedRegion[i]) { rhs[i] = 0; continue; }
					x[i] = x0[i];
					if (deg[i] > 0) dinv[i] = 1 / deg[i];
				}
				void Lap(double[] p, double[] y)
				{
					for (var i = 0; i < numReg; i++) y[i] = deg[i] * p[i];
					for (var i = 0; i < edges; i++) { int a = ea2[i], b = eb2[i]; var w = ew[i]; y[a] -= w * p[b]; y[b] -= w * p[a]; }
					for (var i = 0; i < numReg; i++) if (fixedRegion[i]) y[i] = 0;
				}
				var res = new double[numReg];
				var z = new double[numReg];
				var pv = new double[numReg];
				var ap = new double[numReg];
				Lap(x, ap);
				double rz = 0, rr2 = 0, bb = 0;
				for (var i = 0; i < numReg; i++) { res[i] = rhs[i] - ap[i]; z[i] = dinv[i] * res[i]; pv[i] = z[i]; rz += res[i] * z[i]; rr2 += res[i] * res[i]; bb += rhs[i] * rhs[i]; }
				var sqrtBb = Math.Sqrt(bb);
				// JavaScript's (sqrt || 1): 0 and NaN both mean 1.
				var stop = DealiasCgTol * (sqrtBb != 0 && !double.IsNaN(sqrtBb) ? sqrtBb : 1);
				var it = 0;
				while (it < DealiasCgMaxIt && Math.Sqrt(rr2) > stop)
				{
					Lap(pv, ap);
					double pAp = 0;
					for (var i = 0; i < numReg; i++) pAp += pv[i] * ap[i];
					var alpha = rz / pAp;
					double rz2 = 0;
					rr2 = 0;
					for (var i = 0; i < numReg; i++) { x[i] += alpha * pv[i]; res[i] -= alpha * ap[i]; z[i] = dinv[i] * res[i]; rz2 += res[i] * z[i]; rr2 += res[i] * res[i]; }
					var beta = rz2 / rz;
					rz = rz2;
					for (var i = 0; i < numReg; i++) pv[i] = z[i] + beta * pv[i];
					it++;
				}
				cgIters += (cgIters.Length > 0 ? "+" : "") + it;
				for (var i = 0; i < numReg; i++) if (fixedRegion[i]) x[i] = x0[i];
				return x;
			}

			var unwrap = new int[numReg];
			var x1 = SolveFolds(pinned, new double[numReg]);
			var k = new double[numReg];
			var settled = new bool[numReg];
			var anyUnsettled = false;
			for (var i = 0; i < numReg; i++)
			{
				k[i] = JsRound(x1[i]);
				if (Math.Abs(x1[i] - k[i]) > DealiasUnc) anyUnsettled = true; else settled[i] = true;
			}
			if (anyUnsettled)
			{
				var x2 = SolveFolds(settled, k);
				for (var i = 0; i < numReg; i++) k[i] = JsRound(x2[i]);
			}
			for (var i = 0; i < numReg; i++) unwrap[i] = (int)k[i];

			// 4. Center: the absolute fold anchor (the seed, else "mean fold about 0").
			string? seedShift = null;
			var seedVr = SeedExpectedVr(seed, sweep, n, g);
			if (seedVr is not null)
			{
				int bestS = 0;
				var bestCost = double.PositiveInfinity;
				foreach (var shift in SeedShiftOrder)
				{
					double cost = 0;
					var cnt = 0;
					for (var r = 0; r < n; r++)
					{
						var rowBase = r * g;
						for (var j = 0; j < g; j++)
						{
							var id = rowBase + j;
							var lid = label[id];
							if (lid < 0) continue;
							var sv = seedVr[id]; if (double.IsNaN(sv)) continue;
							var v = vel[id]; if (double.IsNaN(v)) continue;
							cost += Math.Abs(v + (unwrap[lid] + shift) * nyq2 - sv);
							cnt++;
						}
					}
					if (cnt > 0 && cost < bestCost) { bestCost = cost; bestS = shift; }
				}
				if (bestS != 0) for (var i = 0; i < numReg; i++) unwrap[i] += bestS;
				seedShift = bestS.ToString(System.Globalization.CultureInfo.InvariantCulture);
			}
			else
			{
				double totalGates = 0, totalFolds = 0;
				for (var i = 0; i < numReg; i++) { totalGates += regionCnt[i]; totalFolds += (double)regionCnt[i] * unwrap[i]; }
				var off = totalGates != 0 ? (int)JsRound(totalFolds / totalGates) : 0;
				if (off != 0) for (var i = 0; i < numReg; i++) unwrap[i] -= off;
			}

			// 5. Apply each region's fold.
			var outValues = new double[n * g];
			double vmin = double.PositiveInfinity, vmax = double.NegativeInfinity;
			int hi = 0, tot = 0;
			for (var i = 0; i < outValues.Length; i++)
			{
				var lid = label[i];
				var v = vel[i];
				if (lid < 0 || !double.IsFinite(v)) { outValues[i] = double.NaN; continue; }
				var dv = v + unwrap[lid] * nyq2;
				outValues[i] = dv;
				tot++;
				if (dv < vmin) vmin = dv;
				if (dv > vmax) vmax = dv;
				if (dv > 55 || dv < -55) hi++;
			}
			var info = numReg + "reg splits" + IntervalSplits + " v[" + (double.IsFinite(vmin) ? JsRound(vmin).ToString(System.Globalization.CultureInfo.InvariantCulture) : "?") + ","
				+ (double.IsFinite(vmax) ? JsRound(vmax).ToString(System.Globalization.CultureInfo.InvariantCulture) : "?") + "] hi=" + hi + "/" + tot
				+ (seedShift is not null ? " seed=" + seedShift : "") + " cg=" + cgIters;
			return (outValues, info);
		}

		// seedExpectedVr: each gate's expected radial velocity from the seed profile, NaN where none; null with no seed.
		private static double[]? SeedExpectedVr(IReadOnlyList<RadarWindPoint>? seed, RadarSweep sweep, int n, int g)
		{
			if (seed is null || seed.Count == 0)
				return null;
			var phi = MedianElevation(sweep);
			if (!double.IsFinite(phi) || phi <= 0) phi = 0.5;
			double phiRad = phi * D2R, cosPhi = Math.Cos(phiRad), sinPhi = Math.Sin(phiRad);
			if (!sweep.HasData.Contains(true))
				return null;
			double firstGateM = sweep.FirstGateKm * 1000, gateSizeM = sweep.GateSpacingKm * 1000;
			if (!double.IsFinite(firstGateM) || !(gateSizeM > 0))
				return null;
			var prof = seed.OrderBy(p => p.Height).ToArray();
			var count = prof.Length;
			(double U, double V) WindAt(double h)
			{
				if (h <= prof[0].Height) return (prof[0].U, prof[0].V);
				if (h >= prof[count - 1].Height) return (prof[count - 1].U, prof[count - 1].V);
				int lo = 0, hiIndex = count - 1;
				while (hiIndex - lo > 1) { var mid = (lo + hiIndex) >> 1; if (prof[mid].Height <= h) lo = mid; else hiIndex = mid; }
				var a = prof[lo];
				var b = prof[hiIndex];
				var t = (h - a.Height) / (b.Height - a.Height);
				return (a.U + t * (b.U - a.U), a.V + t * (b.V - a.V));
			}
			var uAt = new double[g];
			var vAt = new double[g];
			for (var j = 0; j < g; j++)
			{
				var rm = firstGateM + j * gateSizeM;
				var h = rm * sinPhi + rm * rm / (2 * AeM);
				(uAt[j], vAt[j]) = WindAt(h);
			}
			var vr = new double[n * g];
			Array.Fill(vr, double.NaN);
			var used = 0;
			for (var r = 0; r < n; r++)
			{
				if (!sweep.HasData[r]) continue;
				double az = sweep.Azimuths[r];
				if (!double.IsFinite(az)) continue;
				var a = az * D2R;
				double azS = Math.Sin(a), azC = Math.Cos(a);
				var rowBase = r * g;
				for (var j = 0; j < g; j++) { vr[rowBase + j] = cosPhi * (uAt[j] * azS + vAt[j] * azC); used++; }
			}
			return used > 0 ? vr : null;
		}

		// The seed's profile: the ring fit's heights and winds.
		private static IReadOnlyList<RadarWindPoint> VadFit(RadarSweep sweep, double[] values) =>
			VadRings(sweep, values).Points.Select(p => new RadarWindPoint(p.Height, p.U, p.V)).ToList();

		/// <summary>
		/// One Doppler cut's dealiased velocity WITHOUT a seed or the pair unfold, as V1's vadPointsForCut dealiases a
		/// storm-motion cut (dealiasSweep with no seed profile).
		/// </summary>
		internal static double[] DealiasUnseeded(RadarSweep sweep)
		{
			var (raw, _) = Field(sweep);
			return Dealias(sweep, raw, null).Values;
		}

		// ── vadFitFromRadials ─────────────────────────────────────────────────────────────────────────────────────────
		// Every accepted ring (with the cut's angle and the ring's range, which the storm motion's target-height pick reads),
		// and the tally of why rings were thrown out (V1's points.rej, diagnostics only). Rejects is null where V1 returns
		// before it makes one (no radial with data, unreadable geometry).
		internal static (List<RadarVwpPoint> Points, RadarVadRejects? Rejects) VadRings(RadarSweep sweep, double[] values)
		{
			var points = new List<RadarVwpPoint>();
			var n = sweep.Radials;
			var g = sweep.Gates;
			var phi = MedianElevation(sweep);
			if (!double.IsFinite(phi) || phi <= 0) phi = 0.5;
			double phiRad = phi * D2R, cosPhi = Math.Cos(phiRad), sinPhi = Math.Sin(phiRad);
			var refRow = -1;
			for (var i = 0; i < n; i++) if (sweep.HasData[i]) { refRow = i; break; }
			if (refRow < 0)
				return (points, null);
			double firstGateM = sweep.FirstGateKm * 1000, gateSizeM = sweep.GateSpacingKm * 1000;
			var nGates = g;
			if (!double.IsFinite(firstGateM) || !(gateSizeM > 0))
				return (points, null);

			var azSin = new double[n];
			var azCos = new double[n];
			var has = new bool[n];
			var nBins = (int)Math.Ceiling(360.0 / VadCoverageBinDeg);
			var azBin = new int[n];
			for (var i = 0; i < n; i++)
			{
				if (!sweep.HasData[i]) continue;
				double az = sweep.Azimuths[i];
				var a = az * D2R;
				azSin[i] = Math.Sin(a); azCos[i] = Math.Cos(a); has[i] = true;
				var bin = (int)Math.Floor((((az % 360) + 360) % 360) / VadCoverageBinDeg);
				if (bin >= nBins) bin = nBins - 1;
				azBin[i] = bin;
			}

			var stride = Math.Max(1, (int)JsRound(1000 / gateSizeM));
			var rej = new RadarVadRejects();
			var maxRangeM = VadMaxRangeM;
			var unamb = Median(sweep.UnambiguousRangeKm.Where(km => km > 1 && double.IsFinite(km)).Select(km => km * 1000));
			if (unamb > 0) maxRangeM = Math.Min(maxRangeM, unamb);
			rej.MaxKm = (int)JsRound(maxRangeM / 1000);
			var jStart = Math.Max(0, (int)Math.Ceiling((VadMinRangeM - firstGateM) / gateSizeM));
			var jEnd = Math.Min(nGates - 1, (int)Math.Floor((maxRangeM - firstGateM) / gateSizeM));
			var sBuf = new double[n];
			var cBuf = new double[n];
			var vBuf = new double[n];
			var keep = new bool[n];
			var bins = new bool[nBins];
			for (var j = jStart; j <= jEnd; j += stride)
			{
				rej.Rings++;
				var m = 0;
				Array.Clear(bins);
				for (var i = 0; i < n; i++)
				{
					if (!has[i]) continue;
					var v = values[i * g + j];
					if (double.IsNaN(v)) continue;
					sBuf[m] = azSin[i]; cBuf[m] = azCos[i]; vBuf[m] = v; keep[m] = true;
					bins[azBin[i]] = true;
					m++;
				}
				if (m < VadMinPts) { rej.Pts++; continue; }
				var occupied = bins.Count(b => b);
				if (occupied * VadCoverageBinDeg < VadMinCoverageDeg) { rej.Cov++; continue; }
				double[]? sol = null;
				var rms = double.PositiveInfinity;
				for (var pass = 0; pass < VadFitPasses; pass++)
				{
					double sN = 0, ss = 0, sc = 0, sss = 0, scc = 0, ssc = 0, sv = 0, svs = 0, svc = 0;
					for (var i = 0; i < m; i++)
					{
						if (!keep[i]) continue;
						double s = sBuf[i], c = cBuf[i], v = vBuf[i];
						sN++; ss += s; sc += c; sss += s * s; scc += c * c; ssc += s * c; sv += v; svs += v * s; svc += v * c;
					}
					if (sN < VadMinPts) { sol = null; break; }
					sol = Solve3(sN, ss, sc, ss, sss, ssc, sc, ssc, scc, sv, svs, svc);
					if (sol is null) break;
					double se = 0;
					for (var i = 0; i < m; i++)
					{
						if (!keep[i]) continue;
						var e = vBuf[i] - (sol[0] + sol[1] * sBuf[i] + sol[2] * cBuf[i]);
						se += e * e;
					}
					rms = Math.Sqrt(se / sN);
					if (pass + 1 < VadFitPasses)
					{
						for (var i = 0; i < m; i++)
						{
							if (!keep[i]) continue;
							var e = vBuf[i] - (sol[0] + sol[1] * sBuf[i] + sol[2] * cBuf[i]);
							if (Math.Abs(e) > rms) keep[i] = false;
						}
					}
				}
				if (sol is null) { rej.Sng++; continue; }
				if (rms > VadMaxResid) { rej.Res++; continue; }
				double a0 = sol[0], a1 = sol[1], b1 = sol[2];
				var amp = double.Hypot(a1, b1);
				if (!(Math.Abs(a0) < VadSymmetryMax && Math.Abs(a0) - amp <= 0)) { rej.Sym++; continue; }
				double u = a1 / cosPhi, vv = b1 / cosPhi;
				if (!(double.Hypot(u, vv) < VadMaxSpeed)) { rej.Spd++; continue; }
				var range = firstGateM + j * gateSizeM;
				rej.LastOkKm = (int)JsRound(range / 1000);
				points.Add(new RadarVwpPoint(range * sinPhi + range * range / (2 * AeM), u, vv, phi, range));
			}
			return (points, rej);
		}

		private static double[]? Solve3(double a, double b, double c, double d, double e, double f, double g, double h, double ii,
			double r0, double r1, double r2)
		{
			var det = a * (e * ii - f * h) - b * (d * ii - f * g) + c * (d * h - e * g);
			if (Math.Abs(det) < 1e-9) return null;
			var inv = 1 / det;
			var x0 = (r0 * (e * ii - f * h) - b * (r1 * ii - f * r2) + c * (r1 * h - e * r2)) * inv;
			var x1 = (a * (r1 * ii - f * r2) - r0 * (d * ii - f * g) + c * (d * r2 - r1 * g)) * inv;
			var x2 = (a * (e * r2 - r1 * h) - b * (d * r2 - r1 * g) + r0 * (d * h - e * g)) * inv;
			return [x0, x1, x2];
		}

		// ── findPairCut + pairUnfold (VCP 112's two Doppler cuts) ────────────────────────────────────────────────────
		private sealed record PairCut(RadarSweep B, double NyqA, double NyqB, double RangeKm);

		private static PairCut? FindPairCut(RadarTilt tilt, int elev, RadarSweep a)
		{
			var k = -1;
			for (var i = 0; i < tilt.ElevationNumbers.Count; i++) if (tilt.ElevationNumbers[i] == elev) { k = i; break; }
			if (k < 0 || k + 1 >= tilt.ElevationNumbers.Count)
				return null;
			var nyqA = SweepNyquist(a);
			var angA = MedianElevation(a, 8);
			if (tilt.Sweep(tilt.ElevationNumbers[k + 1], "VEL") is not { } b)
				return null;
			var nyqB = SweepNyquist(b);
			var angB = MedianElevation(b, 8);
			if (!double.IsFinite(nyqA) || !double.IsFinite(nyqB) || Math.Abs(nyqA - nyqB) < PairMinNyqGap)
				return null;
			if (double.IsFinite(angA) && double.IsFinite(angB) && Math.Abs(angA - angB) > 0.25)
				return null;
			var ra = double.NaN;
			foreach (var km in b.UnambiguousRangeKm)
				if (!double.IsNaN(km)) { ra = km; break; }
			return new PairCut(b, nyqA, nyqB, ra);
		}

		private static double Pmod(double x, double m) { var r = x % m; return r < 0 ? r + m : r; }

		private static double AliasInto(double v, double n) => Pmod(v + n, 2 * n) - n;

		private static double NearestFold(double v, double n, double reference) => v + 2 * n * Math.Floor((reference - v) / (2 * n) + 0.5);

		// k-th smallest (0-based) of a[0..n) in place (quickselect), as V1's selectKth.
		private static double SelectKth(double[] a, int n, int k)
		{
			int lo = 0, hi = n - 1;
			while (lo < hi)
			{
				var pivot = a[(lo + hi) >> 1];
				int i = lo, j = hi;
				while (i <= j)
				{
					while (a[i] < pivot) i++;
					while (a[j] > pivot) j--;
					if (i <= j) { (a[i], a[j]) = (a[j], a[i]); i++; j--; }
				}
				if (k <= j) hi = j; else if (k >= i) lo = i; else return a[k];
			}
			return a[k];
		}

		// nan-median over rows r +- hr (wrapping) by gates g +- hg (clamped); NaN if the window is empty.
		private static double WindowMedian(double[] grid, int n, int g, int r, int gate, int hr, int hg, double[] scratch)
		{
			var count = 0;
			for (var dr = -hr; dr <= hr; dr++)
			{
				var rowBase = (((r + dr) % n) + n) % n * g;
				for (var dg = -hg; dg <= hg; dg++)
				{
					var gg = gate + dg;
					if (gg < 0) gg = 0; else if (gg >= g) gg = g - 1;
					var v = grid[rowBase + gg];
					if (!double.IsNaN(v)) scratch[count++] = v;
				}
			}
			if (count == 0) return double.NaN;
			var h = count >> 1;
			var hiV = SelectKth(scratch, count, h);
			if ((count & 1) == 1) return hiV;
			var loV = double.NegativeInfinity;
			for (var i = 0; i < h; i++) if (scratch[i] > loV) loV = scratch[i];
			return (loV + hiV) / 2;
		}

		private static (double[] Values, byte[] Folded, string Info) PairUnfold(RadarSweep a, double[] rawA, byte[] foldedA,
			PairCut pair, double[] backbone)
		{
			var b = pair.B;
			double n1 = pair.NyqA, n2 = pair.NyqB;
			if (!(n1 > n2))
				return (backbone, foldedA, "");
			var n = a.Radials;
			var g = a.Gates;
			if (n == 0 || g == 0)
				return (backbone, foldedA, "");
			var (rawB, _) = Field(b);

			// B radial nearest each A radial by azimuth (sorted B azimuths + binary search).
			var bIdx = new List<int>();
			for (var i = 0; i < b.Radials; i++) if (b.HasData[i] && double.IsFinite(b.Azimuths[i])) bIdx.Add(i);
			var sortedB = bIdx.OrderBy(i => b.Azimuths[i]).ToArray();
			int NearestB(double az)
			{
				int lo = 0, hi = sortedB.Length - 1;
				while (lo < hi) { var mid = (lo + hi) >> 1; if (b.Azimuths[sortedB[mid]] < az) lo = mid + 1; else hi = mid; }
				int best = -1;
				var bd = double.PositiveInfinity;
				foreach (var c in new[] { lo - 1, lo, 0, sortedB.Length - 1 })
				{
					if (c < 0 || c >= sortedB.Length) continue;
					var d = Math.Abs(((b.Azimuths[sortedB[c]] - az + 540) % 360) - 180);
					if (d < bd) { bd = d; best = sortedB[c]; }
				}
				return best;
			}

			var v1 = new double[n * g];
			var v2 = new double[n * g];
			var bk = new double[n * g];
			Array.Fill(v1, double.NaN);
			Array.Fill(v2, double.NaN);
			Array.Fill(bk, double.NaN);
			var rngKm = new double[g];
			double fg = a.FirstGateKm, gs = a.GateSpacingKm;
			double bFirst = b.FirstGateKm, bSize = b.GateSpacingKm;
			for (var i = 0; i < n; i++)
			{
				if (!a.HasData[i]) continue;
				var rowBase = i * g;
				for (var j = 0; j < g; j++)
				{
					var v = rawA[rowBase + j]; if (double.IsFinite(v)) v1[rowBase + j] = v;
					var w = backbone[rowBase + j]; if (double.IsFinite(w)) bk[rowBase + j] = w;
				}
				var bi = double.IsFinite(a.Azimuths[i]) && sortedB.Length > 0 ? NearestB(a.Azimuths[i]) : -1;
				if (bi >= 0)
				{
					for (var j = 0; j < g; j++)
					{
						var range = fg + j * gs;
						var jb = (int)JsRound((range - bFirst) / bSize);
						if (jb < 0 || jb >= b.Gates) continue;
						var v = rawB[bi * b.Gates + jb]; if (double.IsFinite(v)) v2[rowBase + j] = v;
					}
				}
			}
			for (var j = 0; j < g; j++) rngKm[j] = fg + j * gs;

			// 1. Pair candidates.
			var p = new double[n * g];
			var reference = new double[n * g];
			Array.Fill(p, double.NaN);
			Array.Fill(reference, double.NaN);
			var pairOk = new bool[n * g];
			int nBoth = 0, nOk = 0, nConf = 0;
			for (var q = 0; q < n * g; q++)
			{
				double a1 = v1[q], a2 = v2[q];
				if (!(!double.IsNaN(a1) && !double.IsNaN(a2))) continue;
				double r0 = double.PositiveInfinity, r1 = double.PositiveInfinity, c0 = double.NaN;
				for (var kk = -1; kk <= 1; kk++)
				{
					var c = a1 + 2 * n1 * kk;
					var res = Math.Abs(AliasInto(c - a2, n2));
					if (res < r0) { r1 = r0; r0 = res; c0 = c; } else if (res < r1) r1 = res;
				}
				p[q] = c0;
				nBoth++;
				if (r0 < PairTol) { pairOk[q] = true; nOk++; if (r1 - r0 > PairMargin) { reference[q] = c0; nConf++; } }
			}

			// 2. Combine, in precedence order.
			var scratch = new double[128];
			var output = new double[n * g];
			Array.Fill(output, double.NaN);
			var src = new byte[n * g];
			int nPair = 0, nA = 0, nB = 0, nBk = 0;
			for (var r = 0; r < n; r++)
			{
				for (var gate = 0; gate < g; gate++)
				{
					var q = r * g + gate;
					double a1 = v1[q], a2 = v2[q];
					if (!(!double.IsNaN(a1) || !double.IsNaN(a2))) { var w = bk[q]; if (!double.IsNaN(w)) { output[q] = w; src[q] = 4; nBk++; } continue; }
					var rf = WindowMedian(reference, n, g, r, gate, PairRefRays, PairRefGates, scratch);
					if (!double.IsNaN(rf))
					{
						if (pairOk[q] && Math.Abs(p[q] - rf) <= PairRefTol) { output[q] = p[q]; src[q] = 1; nPair++; continue; }
						if (!double.IsNaN(a1)) { output[q] = NearestFold(a1, n1, rf); src[q] = 2; nA++; continue; }
						if (!(rngKm[gate] > pair.RangeKm)) { output[q] = NearestFold(a2, n2, rf); src[q] = 3; nB++; continue; }
						continue;
					}
					var bw = bk[q]; if (!double.IsNaN(bw)) { output[q] = bw; src[q] = 4; nBk++; }
				}
			}

			// 3. Despeckle (3 x 5), then the wide re-fold pass (5 x 9).
			var nDrop = 0;
			var speckles = new List<int>();
			for (var r = 0; r < n; r++)
			{
				for (var gate = 0; gate < g; gate++)
				{
					var q = r * g + gate;
					if (src[q] == 4 || double.IsNaN(output[q])) continue;
					var m = WindowMedian(output, n, g, r, gate, 1, 2, scratch);
					if (!double.IsNaN(m) && Math.Abs(output[q] - m) > PairSpeckleTol) speckles.Add(q);
				}
			}
			foreach (var q in speckles) { output[q] = double.NaN; nDrop++; }
			var refoldTol = 0.75 * n2;
			var odd = new List<int>();
			var oddVal = new List<double>();
			for (var r = 0; r < n; r++)
			{
				for (var gate = 0; gate < g; gate++)
				{
					var q = r * g + gate;
					if (src[q] == 4 || double.IsNaN(output[q])) continue;
					var m = WindowMedian(output, n, g, r, gate, 2, 4, scratch);
					if (!double.IsNaN(m) && Math.Abs(output[q] - m) > refoldTol)
					{
						var useA = !double.IsNaN(v1[q]);
						var f = NearestFold(useA ? v1[q] : v2[q], useA ? n1 : n2, m);
						odd.Add(q);
						oddVal.Add(Math.Abs(f - m) <= refoldTol ? f : double.NaN);
					}
				}
			}
			var nRefold = 0;
			for (var i = 0; i < odd.Count; i++) { output[odd[i]] = oddVal[i]; if (!double.IsNaN(oddVal[i])) nRefold++; else nDrop++; }

			// 4. Back on cut A's radials; a gate the pair FILLED is no longer range folded. A radial without data keeps the backbone.
			var folded = (byte[])foldedA.Clone();
			var filled = 0;
			for (var r = 0; r < n; r++)
			{
				var rowBase = r * g;
				if (!a.HasData[r])
				{
					for (var j = 0; j < g; j++) output[rowBase + j] = backbone[rowBase + j];
					continue;
				}
				for (var j = 0; j < g; j++)
				{
					var v = output[rowBase + j];
					if (folded[rowBase + j] == 1 && !double.IsNaN(v)) { folded[rowBase + j] = 0; filled++; }
				}
			}
			var info = " pair N" + n1.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "/" + n2.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
				+ " both" + nBoth + " ok" + nOk + " conf" + nConf + " p" + nPair + " a" + nA + " b" + nB + " bk" + nBk
				+ " fill" + filled + " refold" + nRefold + " drop" + nDrop;
			return (output, folded, info);
		}
	}
}
