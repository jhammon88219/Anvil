using System;

namespace Anvil.Models
{
	/// <summary>RADAR ENGINE V2: a cut's KDP (specific differential phase, deg/km), gate by gate on its ΦDP radials.</summary>
	public sealed class RadarKdpField
	{
		internal RadarKdpField(RadarSweep phi, double[] values)
		{
			Sweep = phi;
			Values = values;
		}

		/// <summary>The ΦDP sweep the KDP was derived from: its radials and gate geometry.</summary>
		public RadarSweep Sweep { get; }

		/// <summary>KDP in deg/km, radial by radial, <see cref="RadarSweep.Gates"/> to a radial; NaN where there is none.</summary>
		public double[] Values { get; }
	}

	/// <summary>
	/// RADAR ENGINE V2: KDP as V1 derives it (radar-decode.js buildKdp / kdpFromPhi), PORTED LINE FOR LINE so the values
	/// are identical to V1's (the user's bar; RadarV2KdpTests against V1's own JS). Per radial of the surveillance cut:
	/// keep gates with ρHV of at least 0.90 and reflectivity of at least 10 dBZ (matched by range), unwrap ΦDP's 360-degree
	/// fold, a 5-gate median, then the operational two-window scheme (Ryzhkov et al. 2005): a short (1 km) or long (3 km)
	/// moving average and least-squares slope, short from 40 dBZ up, halved; values past 15 deg/km and gates whose 5-gate
	/// mean ρHV is under 0.90 blanked. See docs/radar-products-history.md for why each step is there.
	/// </summary>
	public static class RadarKdp
	{
		private const double RhoMin = 0.90;
		private const double WindowKm = 3.0;
		private const double WindowShortKm = 1.0;
		private const double ShortDbz = 40.0;
		private const int MinValid = 5;
		private const double AbsMax = 15.0;

		/// <summary>
		/// The surveillance cut's KDP, with gates under <paramref name="minDbz"/> (radar.js MIN_DBZ, 10) left out of the
		/// fit. Null when the file has no ΦDP (a legacy single-pol volume).
		/// </summary>
		public static RadarKdpField? Decode(RadarTilt tilt, double minDbz = RadarRamps.MinReflectivity)
		{
			ArgumentNullException.ThrowIfNull(tilt);
			if (tilt.SurveillanceCut is not { } cut || tilt.Sweep(cut, "PHI") is not { } phi)
				return null;
			var refl = tilt.Sweep(cut, "REF");
			var rho = tilt.Sweep(cut, "RHO");
			var g = phi.Gates;
			var values = new double[phi.Radials * g];
			Array.Fill(values, double.NaN);
			for (var r = 0; r < phi.Radials; r++)
			{
				if (!phi.HasData[r]) continue;
				var row = FromPhi(phi, r, refl, rho, minDbz);
				Array.Copy(row, 0, values, r * g, g);
			}
			return new RadarKdpField(phi, values);
		}

		// A moment's value at one gate of one radial: (code - offset) / scale, NaN for codes 0 and 1 (V1's null).
		private static double Value(RadarSweep sweep, int radial, int gate)
		{
			var code = sweep.Codes[radial * sweep.Gates + gate];
			return code >= 2 ? (code - sweep.Offset) / sweep.Scale : double.NaN;
		}

		// rangeIndexOf: the gate of `to` at the same range (km) as gate j of `from`.
		private static int RangeIndexOf(RadarSweep from, RadarSweep to, int j) =>
			(int)RadarVelocity.JsRound((from.FirstGateKm + j * from.GateSpacingKm - to.FirstGateKm) / to.GateSpacingKm);

		// kdpFromPhi for one radial.
		private static double[] FromPhi(RadarSweep phi, int r, RadarSweep? refl, RadarSweep? rho, double minDbz)
		{
			var n = phi.Gates;
			var gateKm = phi.GateSpacingKm;
			var hasRho = rho is not null && rho.HasData[r];
			var hasRefl = refl is not null && refl.HasData[r];
			var ph = new double[n];
			var valid = new bool[n];
			var zh = new double[n];
			Array.Fill(zh, double.NaN);
			double? prev = null;
			double accum = 0;
			for (var j = 0; j < n; j++)
			{
				var v = Value(phi, r, j);
				var ok = !double.IsNaN(v);
				if (ok && hasRho)
				{
					var rj = RangeIndexOf(phi, rho!, j);
					var rv = rj >= 0 && rj < rho!.Gates ? Value(rho, r, rj) : double.NaN;
					if (double.IsNaN(rv) || rv < RhoMin) ok = false;
				}
				if (ok && hasRefl)
				{
					var zj = RangeIndexOf(phi, refl!, j);
					var zv = zj >= 0 && zj < refl!.Gates ? Value(refl, r, zj) : double.NaN;
					if (double.IsNaN(zv) || zv < minDbz) ok = false;
					else zh[j] = zv;
				}
				if (ok)
				{
					if (prev is { } p)
					{
						var d = v - p;
						if (d > 180) accum -= 360; else if (d < -180) accum += 360;
					}
					prev = v;
					ph[j] = v + accum;
					valid[j] = true;
				}
				else
				{
					ph[j] = double.NaN;
				}
			}

			// 5-gate median of the unwrapped ΦDP (valid gates within +-2; fewer than 3 keeps the gate's own value).
			{
				var src = (double[])ph.Clone();
				var win = new double[5];
				for (var j = 0; j < n; j++)
				{
					if (!valid[j]) continue;
					var c = 0;
					for (int k = Math.Max(0, j - 2), e = Math.Min(n - 1, j + 2); k <= e; k++)
					{
						if (!valid[k]) continue;
						var v = src[k];
						var p = c++;
						while (p > 0 && win[p - 1] > v) { win[p] = win[p - 1]; p--; }
						win[p] = v;
					}
					if (c >= 3) ph[j] = (c & 1) == 1 ? win[c >> 1] : 0.5 * (win[(c >> 1) - 1] + win[c >> 1]);
				}
			}

			var wLong = Math.Max(1, (int)RadarVelocity.JsRound(WindowKm / gateKm));
			var wShort = Math.Max(1, (int)RadarVelocity.JsRound(WindowShortKm / gateKm));

			// Mean of the valid gates within +-w, by prefix sums.
			double[] Smooth(int w)
			{
				var ps = new double[n + 1];
				var pc = new double[n + 1];
				for (var j = 0; j < n; j++)
				{
					var ok = valid[j];
					ps[j + 1] = ps[j] + (ok ? ph[j] : 0);
					pc[j + 1] = pc[j] + (ok ? 1 : 0);
				}
				var smoothed = new double[n];
				for (var i = 0; i < n; i++)
				{
					int lo = i - w, hi = i + w;
					if (lo < 0) lo = 0;
					if (hi >= n) hi = n - 1;
					var c = pc[hi + 1] - pc[lo];
					smoothed[i] = c > 0 ? (ps[hi + 1] - ps[lo]) / c : double.NaN;
				}
				return smoothed;
			}
			var phShort = Smooth(wShort);
			var phLong = Smooth(wLong);

			// Least-squares slope of src vs range over the valid gates within +-w of i, halved; null where too few.
			double? SlopeAt(int i, int w, double[] src)
			{
				int lo = i - w, hi = i + w;
				if (lo < 0) lo = 0;
				if (hi >= n) hi = n - 1;
				double sx = 0, sy = 0, sxx = 0, sxy = 0;
				var cnt = 0;
				for (var k = lo; k <= hi; k++)
				{
					if (!valid[k]) continue;
					double x = k * gateKm, y = src[k];
					sx += x; sy += y; sxx += x * x; sxy += x * y; cnt++;
				}
				if (cnt < MinValid) return null;
				var denom = cnt * sxx - sx * sx;
				if (denom == 0) return null;
				return 0.5 * (cnt * sxy - sx * sy) / denom;
			}

			var output = new double[n];
			for (var i = 0; i < n; i++)
			{
				if (!valid[i]) { output[i] = double.NaN; continue; }
				var z = zh[i];
				var useShort = !double.IsNaN(z) && z >= ShortDbz;
				var kdp = useShort ? SlopeAt(i, wShort, phShort) : SlopeAt(i, wLong, phLong);
				if (kdp is null && useShort) kdp = SlopeAt(i, wLong, phLong);
				if (kdp is not { } value) { output[i] = double.NaN; continue; }
				output[i] = value > AbsMax || value < -AbsMax ? double.NaN : value;
			}

			// Blank where the 5-gate mean ρHV is below the minimum.
			if (hasRho)
			{
				var rn = rho!.Gates;
				for (var i = 0; i < n; i++)
				{
					if (double.IsNaN(output[i])) continue;
					var rj = RangeIndexOf(phi, rho, i);
					double s = 0;
					var c = 0;
					for (int k = Math.Max(0, rj - 2), e = Math.Min(rn - 1, rj + 2); k <= e; k++)
					{
						var v = Value(rho, r, k);
						if (double.IsNaN(v)) continue;
						s += v; c++;
					}
					if (c == 0 || s / c < RhoMin) output[i] = double.NaN;
				}
			}
			return output;
		}
	}
}
