using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Anvil.Models
{
	/// <summary>
	/// One accepted VAD ring: its beam height (m), the eastward (U) and northward (V) wind (m/s), the cut's elevation angle
	/// (deg) and the ring's range (m).
	/// </summary>
	public readonly record struct RadarVwpPoint(double Height, double U, double V, double Phi, double Range);

	/// <summary>Why a cut's rings were thrown out (V1's points.rej): diagnostics only, never read by the result.</summary>
	public sealed class RadarVadRejects
	{
		public int Rings { get; set; }
		public int Pts { get; set; }
		public int Cov { get; set; }
		public int Sng { get; set; }
		public int Res { get; set; }
		public int Sym { get; set; }
		public int Spd { get; set; }
		public int LastOkKm { get; set; }
		public int MaxKm { get; set; }
	}

	/// <summary>
	/// The radar's own storm motion (V1's decodeVwp result). <see cref="Insufficient"/>: no motion can be trusted, SRV stays
	/// velocity. Otherwise <see cref="SpeedMs"/> toward <see cref="DirectionDeg"/>, from <see cref="Source"/> ("Bunkers R" or
	/// "Mean wind").
	/// </summary>
	public sealed record RadarStormMotionResult(
		bool Insufficient,
		double SpeedMs,
		double DirectionDeg,
		string? Source,
		int Layers,
		int TopM,
		bool Deep,
		string? Why,
		int Cuts,
		int Rings,
		IReadOnlyList<string> Detail);

	/// <summary>
	/// RADAR ENGINE V2: the automatic storm motion, PORTED LINE FOR LINE from radar-decode.js decodeVwp and its helpers
	/// (vadPointsForCut, profileFoldSuspect, selectTargetHeights, meanLayer, bunkersFromProfile, cutTag), so the motion is the
	/// one V1 computes from the same tilt files. Every velocity cut at or below 7 deg in every file is dealiased (no seed),
	/// VAD-fit ring by ring, checked for a fold, and merged; one level per 250 m target height feeds Bunkers (2000).
	/// docs/radar/storm-motion.md and the comments in radar-decode.js say WHY each constant is what it is; this file only
	/// mirrors them.
	/// </summary>
	public static class RadarStormMotion
	{
		private const double D2R = Math.PI / 180;
		private const double VadSanityGapM = 500;
		private const double VadSanityDirDeg = 90;
		private const double BunkersD = 7.5;
		private const double BunkersMinShear = 1;
		private const double VwpMinTop = 5000;
		private const int VwpMinPts = 8;
		private const double VwpMeanMinTop = 2500;
		private const int VwpMeanMinPts = 5;
		private const double VwpMaxGapM = 1500;
		private const double VwpMaxPhi = 7.0;
		private const double BunkersMeanTop = 6000;
		private const double BunkersTailTop = 500;
		private const double BunkersHeadBot = 5500;
		private const double BunkersHeadTop = 6000;
		private const int VadTargetStepM = 250;
		private const double VadTargetTolM = VadTargetStepM / 2.0;

		/// <summary>The storm motion from a volume's tilt files (each file's bytes), as decodeVwp(buffers).</summary>
		public static RadarStormMotionResult Compute(IEnumerable<byte[]> files)
		{
			ArgumentNullException.ThrowIfNull(files);
			return Compute(files.Select(f => new Func<RadarTilt>(() => RadarTilt.Parse(f))));
		}

		/// <summary>The storm motion from already parsed tilt files.</summary>
		public static RadarStormMotionResult Compute(IEnumerable<RadarTilt> tilts)
		{
			ArgumentNullException.ThrowIfNull(tilts);
			return Compute(tilts.Select(t => new Func<RadarTilt>(() => t)));
		}

		private static RadarStormMotionResult Compute(IEnumerable<Func<RadarTilt>> files)
		{
			var merged = new List<RadarVwpPoint>();
			var detail = new List<string>();
			var cuts = 0;
			foreach (var open in files)
			{
				// A file that will not decode is skipped; cuts it already gave stay merged (decodeVwp's per-buffer catch).
				try
				{
					var tilt = open();
					foreach (var elev in tilt.ElevationNumbers)
					{
						if (tilt.Sweep(elev, "VEL") is not { } sweep) continue;
						var phi = RadarVelocity.MedianElevation(sweep);
						if (double.IsFinite(phi) && phi > VwpMaxPhi) continue;
						var (pts, rej) = RadarVelocity.VadRings(sweep, RadarVelocity.DealiasUnseeded(sweep));
						if (pts.Count == 0) { detail.Add(CutTag(phi, pts, rej, null)); continue; }
						if (ProfileFoldSuspect(pts)) { detail.Add(CutTag(phi, pts, rej, "fold")); continue; }
						merged.AddRange(pts);
						cuts++;
						detail.Add(CutTag(phi, pts, rej, null));
					}
				}
				catch (Exception)
				{
				}
			}
			// One level per target height BEFORE Bunkers. OrderBy is stable, as JavaScript's sort.
			var sorted = merged.OrderBy(p => p.Height).ToList();
			var profile = SelectTargetHeights(sorted);
			return BunkersFromProfile(profile) with { Cuts = cuts, Rings = merged.Count, Detail = detail };
		}

		/// <summary>
		/// selectTargetHeights: one level per 250 m target from 0 to 6 km, the candidate closest to it within half a step,
		/// the lowest elevation angle winning a tie.
		/// </summary>
		public static List<RadarVwpPoint> SelectTargetHeights(IReadOnlyList<RadarVwpPoint> points)
		{
			ArgumentNullException.ThrowIfNull(points);
			var output = new List<RadarVwpPoint>();
			for (var t = 0; t <= BunkersMeanTop; t += VadTargetStepM)
			{
				RadarVwpPoint? best = null;
				var bestD = double.PositiveInfinity;
				foreach (var p in points)
				{
					var d = Math.Abs(p.Height - t);
					if (d > VadTargetTolM) continue;
					var bPhi = best is { } b ? b.Phi : double.PositiveInfinity;
					if (d < bestD - 1e-9 || (Math.Abs(d - bestD) <= 1e-9 && best is not null && p.Phi < bPhi))
					{
						best = p;
						bestD = d;
					}
				}
				if (best is { } chosen) output.Add(chosen);
			}
			return output;
		}

		// profileFoldSuspect: the direction swings more than 90 deg between levels under 500 m apart (one cut's own rings).
		private static bool ProfileFoldSuspect(IReadOnlyList<RadarVwpPoint> prof)
		{
			for (var i = 1; i < prof.Count; i++)
			{
				var a = prof[i - 1];
				var b = prof[i];
				if (b.Height - a.Height >= VadSanityGapM) continue;
				var d = Math.Abs(Math.Atan2(b.U, b.V) - Math.Atan2(a.U, a.V)) / D2R;
				if (d > 180) d = 360 - d;
				if (d > VadSanityDirDeg) return true;
			}
			return false;
		}

		// meanLayer: the height-weighted (trapezoidal) mean wind over [h0, h1], edges interpolated only where the profile
		// brackets them; null when no level lies in the layer. The profile is sorted by height.
		private static (double U, double V)? MeanLayer(IReadOnlyList<RadarVwpPoint> prof, double h0, double h1)
		{
			var inLayer = prof.Where(p => p.Height >= h0 && p.Height <= h1).Select(p => (H: p.Height, p.U, p.V)).ToList();
			if (inLayer.Count == 0) return null;
			static (double H, double U, double V)? Edge(double hEdge, (double H, double U, double V)? below, (double H, double U, double V)? above)
			{
				if (below is not { } lo || above is not { } hi || hi.H <= lo.H) return null;
				var f = (hEdge - lo.H) / (hi.H - lo.H);
				return (hEdge, lo.U + f * (hi.U - lo.U), lo.V + f * (hi.V - lo.V));
			}
			(double H, double U, double V)? below = null, above = null;
			for (var i = 0; i < prof.Count; i++) if (prof[i].Height < h0) below = (prof[i].Height, prof[i].U, prof[i].V);
			for (var i = prof.Count - 1; i >= 0; i--) if (prof[i].Height > h1) above = (prof[i].Height, prof[i].U, prof[i].V);
			var knots = new List<(double H, double U, double V)>(inLayer);
			if (Edge(h0, below, knots[0]) is { } eLo) knots.Insert(0, eLo);
			if (Edge(h1, knots[^1], above) is { } eHi) knots.Add(eHi);
			double iu = 0, iv = 0, dz = 0;
			for (var i = 0; i + 1 < knots.Count; i++)
			{
				var a = knots[i];
				var b = knots[i + 1];
				var d = b.H - a.H;
				if (d <= 0) continue;
				iu += (a.U + b.U) / 2 * d;
				iv += (a.V + b.V) / 2 * d;
				dz += d;
			}
			if (dz <= 0)
			{
				double u = 0, v = 0;
				foreach (var p in inLayer) { u += p.U; v += p.V; }
				return (u / inLayer.Count, v / inLayer.Count);
			}
			return (iu / dz, iv / dz);
		}

		/// <summary>
		/// bunkersFromProfile: the 0-6 km mean wind, deviated 7.5 m/s right of the 0-6 km shear when both shear layers hold a
		/// real level ("Bunkers R"); the mean wind alone when the profile is deep enough to mean but not for that ("Mean
		/// wind"); insufficient below 2.5 km or 5 levels.
		/// </summary>
		public static RadarStormMotionResult BunkersFromProfile(IReadOnlyList<RadarVwpPoint> profile)
		{
			ArgumentNullException.ThrowIfNull(profile);
			if (profile.Count < 2) return Insufficient(0, null);
			var prof = profile.OrderBy(p => p.Height).ToList();
			var top = prof[^1].Height;
			var topM = (int)RadarVelocity.JsRound(top);
			if (top < VwpMeanMinTop || prof.Count < VwpMeanMinPts) return Insufficient(topM, "shallow");

			var mean = MeanLayer(prof, 0, BunkersMeanTop) ?? MeanLayer(prof, 0, top);
			if (mean is not { } m) return Insufficient(topM, null);

			var bot = MeanLayer(prof, 0, BunkersTailTop);
			var tp = MeanLayer(prof, BunkersHeadBot, BunkersHeadTop);
			var gapOk = true;
			double? prevH = null;
			foreach (var p in prof)
			{
				var h = p.Height;
				if (h > BunkersMeanTop) break;
				if (prevH is { } ph && h - ph > VwpMaxGapM) { gapOk = false; break; }
				prevH = h;
			}
			var deep = bot is not null && tp is not null && gapOk && prof.Count >= VwpMinPts && top >= VwpMinTop;
			var why = deep ? null : tp is null ? "noHead" : bot is null ? "noTail" : !gapOk ? "gapTooLarge" : "fewPts";
			double mu = m.U, mv = m.V;
			var source = "Mean wind";
			var tierWhy = why;
			if (deep)
			{
				var (tu, tv) = tp!.Value;
				var (bu, bv) = bot!.Value;
				double shu = tu - bu, shv = tv - bv, shMag = double.Hypot(shu, shv);
				if (shMag > BunkersMinShear)
				{
					mu = m.U + BunkersD * (shv / shMag);
					mv = m.V + BunkersD * (-shu / shMag);
					source = "Bunkers R";
				}
				else
				{
					tierWhy = "weakShear";
				}
			}
			var dirDeg = Math.Atan2(mu, mv) / D2R;
			if (dirDeg < 0) dirDeg += 360;
			return new RadarStormMotionResult(false, double.Hypot(mu, mv), dirDeg, source, prof.Count, topM, deep, tierWhy, 0, 0, []);
		}

		private static RadarStormMotionResult Insufficient(int topM, string? why) =>
			new(true, 0, 0, null, 0, topM, false, why, 0, 0, []);

		// cutTag + rejDetail: one cut's contribution for the diagnostics line, e.g. "2.4d:41p/425-2724m/232r<117@60km:pts180".
		private static string CutTag(double phi, IReadOnlyList<RadarVwpPoint> pts, RadarVadRejects? rej, string? why)
		{
			var head = (double.IsFinite(phi) ? phi.ToString("F1", CultureInfo.InvariantCulture) : "?") + "d:";
			if (why is not null) return head + "DROPPED(" + why + ")" + RejDetail(rej);
			if (pts.Count == 0) return head + "0p" + RejDetail(rej);
			double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
			foreach (var p in pts) { if (p.Height < lo) lo = p.Height; if (p.Height > hi) hi = p.Height; }
			return head + pts.Count + "p/" + Fmt(RadarVelocity.JsRound(lo)) + "-" + Fmt(RadarVelocity.JsRound(hi)) + "m" + RejDetail(rej);
		}

		private static string RejDetail(RadarVadRejects? rej)
		{
			if (rej is null) return "";
			var parts = new (string Name, int Count)[]
				{ ("pts", rej.Pts), ("cov", rej.Cov), ("res", rej.Res), ("sym", rej.Sym), ("spd", rej.Spd), ("sng", rej.Sng) }
				.Where(p => p.Count > 0)
				.OrderByDescending(p => p.Count)
				.Select(p => p.Name + p.Count)
				.ToList();
			return "/" + rej.Rings + "r" + (rej.MaxKm != 0 ? "<" + rej.MaxKm : "") + "@" + rej.LastOkKm
				+ "km:" + (parts.Count > 0 ? string.Join(",", parts) : "-");
		}

		private static string Fmt(double v) => v.ToString(CultureInfo.InvariantCulture);
	}
}
