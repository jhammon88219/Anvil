#!/usr/bin/env python3
"""
dealias_check.py - regression-check the app's velocity DEALIASING against Py-ART, no JS runtime needed.

The app's dealiaser (`radar-decode.js` `dealiasSweep`, "v2") uses Py-ART's region-based labelling and
edges, then (since 2026-10-14) ONE weighted least-squares solve for the region folds instead of Py-ART's
greedy merge. This script re-implements that SAME algorithm in Python (a faithful mirror of the JS, with
no scipy/Cython) and, on the same AWS volume the app uses, diffs it against Py-ART's own
`dealias_region_based`. Agreement is no longer exact by design: the greedy merge's answer depends on
merge order, and the solve differs from it exactly where that order mattered (see docs/velocity-dealias.md).
Use it to confirm a change to the JS dealiaser BEFORE shipping (this machine has no Node/deno/bun).

It reports, for the lowest velocity tilt:
  * the dealiased value range (m/s) from the mirror vs Py-ART,
  * whole-sweep agreement (fraction of gates within one Nyquist == same fold choice),
  * the value at the COUPLET CORE (Py-ART's peak-inbound gate) from both -- the number that matters
    for a violent tornado (v1 capped it near Nyquist; v2 recovers it).

If you edit the JS `dealiasSweep`, mirror the edit in `dealias_v2()` below and re-run: the couplet
core should stay within a few mph of Py-ART and agreement should stay > ~99%.

Setup (one-time): python -m pip install arm_pyart      (see README.md)
Usage (TIME IS UTC):  python dealias_check.py SITE YYYY MM DD HH MM
Examples:
    python dealias_check.py KTLX 2013 05 20 20 12    # Moore EF5 couplet  (Py-ART core ~ -135 mph)
    python dealias_check.py KTLX 1999 05 03 23 46    # Bridge Creek F5    (Py-ART core ~ -100 mph, legacy)
    python dealias_check.py KLVX 2026 07 21 20 44    # far-range gap-skip regression (EDGE_SKIP): expect 100%

Does NOT touch the C# app.
"""
import sys, gzip, tempfile, os, datetime, urllib.request
import xml.etree.ElementTree as ET
import numpy as np

BUCKET = "https://unidata-nexrad-level2.s3.amazonaws.com/"
S3NS = "{http://s3.amazonaws.com/doc/2006-03-01/}"

# Temporal first-guess seed (mirror of radar-decode.js): integer global fold shifts searched when anchoring
# to the expected radial velocity, ordered so S=0 wins ties (conservative - prefer no shift).
SEED_SHIFT_ORDER = [0, -1, 1, -2, 2, -3, 3]


def list_keys(site, day):
    prefix = "%04d/%02d/%02d/%s/" % (day.year, day.month, day.day, site)
    with urllib.request.urlopen("%s?list-type=2&max-keys=1000&prefix=%s" % (BUCKET, prefix), timeout=60) as r:
        root = ET.fromstring(r.read())
    return [el.text for el in root.iter(S3NS + "Key")
            if not (el.text[:-3] if el.text.endswith(".gz") else el.text).endswith("_MDM")]


def key_time(k):
    return datetime.datetime.strptime(k.rsplit("/", 1)[-1][4:19], "%Y%m%d_%H%M%S")


def nearest(keys, t):
    return min(keys, key=lambda k: abs((key_time(k) - t).total_seconds()))


def download(key):
    with urllib.request.urlopen(BUCKET + key, timeout=300) as r:
        d = r.read()
    return gzip.decompress(d) if key.endswith(".gz") else d


# --- Python mirror of the JS `dealiasSweep` (v2, Py-ART region-based). Keep in sync with -----------
# --- Anvil.App/Assets/Map/js/radar-decode.js if you change the algorithm. --------------------
def _find_regions(raw, nyq, splits=3):
    """Bin the Nyquist interval into `splits` bands; label connected comps within each band."""
    N, G = raw.shape
    interval = 2.0 * nyq / splits
    finite = raw[np.isfinite(raw)]
    mx = finite.max() if finite.size else nyq
    mn = finite.min() if finite.size else -nyq
    add_s = int(np.ceil((mx - nyq) / interval)) if mx > nyq else 0
    add_e = int(np.ceil(-(mn + nyq) / interval)) if mn < -nyq else 0
    limits = np.linspace(-nyq - add_s * interval, nyq + add_e * interval, splits + 1 + add_s + add_e)
    label = np.full((N, G), -1, np.int32)
    cnt = []
    for b in range(len(limits) - 1):
        lmin, lmax = limits[b], limits[b + 1]
        for r0 in range(N):
            for j0 in range(G):
                if label[r0, j0] != -1:
                    continue
                v = raw[r0, j0]
                if not (np.isfinite(v) and lmin <= v < lmax):
                    continue
                rid = len(cnt); cnt.append(0)
                st = [(r0, j0)]; label[r0, j0] = rid
                while st:
                    r, j = st.pop(); cnt[rid] += 1
                    for rr, jj in ((r, j - 1), (r, j + 1), ((r - 1) % N, j), ((r + 1) % N, j)):
                        if jj < 0 or jj >= G:
                            continue
                        if label[rr, jj] != -1:
                            continue
                        vv = raw[rr, jj]
                        if np.isfinite(vv) and lmin <= vv < lmax:
                            label[rr, jj] = rid; st.append((rr, jj))
    return label, cnt


# EDGE_SKIP mirrors Py-ART's skip_along_ray/skip_between_rays (default 100): bridge gaps of up to this
# many masked gates when connecting regions, so sparse FAR-RANGE regions join the main body instead of
# floating free and landing on the wrong absolute fold after centering. Measured KLVX 2026-07-21:
# skip=0 gave 87% agreement (uniform -1 fold beyond ~120 km); skip=100 gives 100%. Keep in sync with the
# JS EDGE_SKIP in radar-decode.js.
EDGE_SKIP = 100


def _edges_of(label, raw, nyq2):
    N, G = raw.shape
    adj = {}
    def add(a, b, va, vb):
        if a == b:
            return
        key = (a, b) if a < b else (b, a)
        e = adj.get(key)
        if e is None:
            e = [0, 0.0]; adj[key] = e
        e[0] += 1
        e[1] += ((va - vb) if a < b else (vb - va)) / nyq2
    for r in range(N):
        for j in range(G):
            la = label[r, j]
            if la < 0:
                continue
            va = raw[r, j]
            # along ray: next labelled gate to the right, skipping up to EDGE_SKIP masked gates
            jj, s = j + 1, 0
            while jj < G and label[r, jj] < 0 and s < EDGE_SKIP:
                jj += 1; s += 1
            if jj < G and label[r, jj] >= 0 and label[r, jj] != la:
                add(la, label[r, jj], va, raw[r, jj])
            # across rays: next labelled gate downward (+wrap), skipping up to EDGE_SKIP masked rays
            rr, s = (r + 1) % N, 0
            while rr != r and label[rr, j] < 0 and s < EDGE_SKIP:
                rr = (rr + 1) % N; s += 1
            if rr != r and label[rr, j] >= 0 and label[rr, j] != la:
                add(la, label[rr, j], va, raw[rr, j])
    return adj


# Step 3 solve constants - mirror radar-decode.js DEALIAS_WMIN / DEALIAS_UNC / DEALIAS_CG_TOL / DEALIAS_CG_MAXIT.
DEALIAS_WMIN = 0.1
DEALIAS_UNC = 0.25
DEALIAS_CG_TOL = 1e-6
DEALIAS_CG_MAXIT = 5000


def _pcg(nreg, a, b, w, t, deg, fixed, x0):
    """Jacobi-preconditioned CG on the weighted Laplacian min sum w (x_b - x_a - t)^2; `fixed` regions held at x0."""
    rhs = np.bincount(b, w * t, nreg) - np.bincount(a, w * t, nreg)
    xf = np.where(fixed, x0, 0.0)
    rhs += np.bincount(a, w * xf[b], nreg) + np.bincount(b, w * xf[a], nreg)
    rhs[fixed] = 0.0

    def lap(p):
        y = deg * p - np.bincount(a, w * p[b], nreg) - np.bincount(b, w * p[a], nreg)
        y[fixed] = 0.0
        return y

    dinv = np.where(~fixed & (deg > 0), 1.0 / np.where(deg > 0, deg, 1.0), 0.0)
    x = np.where(fixed, 0.0, x0)
    r = rhs - lap(x)
    z = dinv * r
    p = z.copy()
    rz = float(r @ z)
    stop = DEALIAS_CG_TOL * (np.sqrt(rhs @ rhs) or 1.0)
    it = 0
    while it < DEALIAS_CG_MAXIT and np.sqrt(r @ r) > stop:
        Ap = lap(p)
        alpha = rz / float(p @ Ap)
        x += alpha * p
        r -= alpha * Ap
        z = dinv * r
        rz2 = float(r @ z)
        p = z + (rz2 / rz) * p
        rz = rz2
        it += 1
    return np.where(fixed, x0, x)


def solve_folds(nreg, cnt, adj):
    """Mirror of the JS step 3: ONE weighted least-squares solve for every region's fold count (no merge order).

    Edge (a<b): target x_b - x_a = round(d), d = mean diff in folds; weight = gate count tapered from 1 at a whole
    fold to DEALIAS_WMIN at a half fold. Largest region per connected component held at 0 (lowest id on a tie);
    regions solved more than DEALIAS_UNC from a whole number are re-solved once against the settled rest.
    Replaced the greedy heaviest-first merge 2026-10-14 (its answer depended on the merge order)."""
    cnt = np.asarray(cnt, float)
    if not adj:
        return np.zeros(nreg, np.int64)
    k_ = np.array(list(adj.keys()), np.int64)
    v_ = np.array(list(adj.values()), float)
    a, b = k_[:, 0], k_[:, 1]
    d = v_[:, 1] / v_[:, 0]
    t = np.floor(d + 0.5)                    # JS Math.round (half up), not numpy's half-to-even
    w = v_[:, 0] * (1.0 - (1.0 - DEALIAS_WMIN) * np.minimum(1.0, 2.0 * np.abs(d - t)))
    deg = np.bincount(a, w, nreg) + np.bincount(b, w, nreg)
    parent = list(range(nreg))

    def root(x):
        while parent[x] != x:
            parent[x] = parent[parent[x]]; x = parent[x]
        return x
    for p, q in zip(a.tolist(), b.tolist()):
        rp, rq = root(p), root(q)
        if rp != rq:
            parent[max(rp, rq)] = min(rp, rq)
    pin_of = {}
    for i in range(nreg):
        c = root(i)
        if c not in pin_of or cnt[i] > cnt[pin_of[c]]:
            pin_of[c] = i
    pinned = np.zeros(nreg, bool)
    pinned[list(pin_of.values())] = True
    x1 = _pcg(nreg, a, b, w, t, deg, pinned, np.zeros(nreg))
    k = np.floor(x1 + 0.5)
    settled = np.abs(x1 - k) <= DEALIAS_UNC
    if not settled.all():
        k = np.floor(_pcg(nreg, a, b, w, t, deg, settled, k) + 0.5)
    return k.astype(np.int64)


def dealias_v2(raw, nyq, splits=3, seed_vr=None):
    """Mirror of the JS dealiasSweep: segment -> edges -> one weighted least-squares fold solve -> center.

    seed_vr: optional (N,G) grid of EXPECTED radial velocity (a temporal wind-profile first guess). When
    given, step 4 anchors to it (integer global fold shift minimizing L1 mismatch) instead of the "mean
    fold ~= 0" default. None -> byte-identical to the pre-seed behavior. Mirror of radar-decode.js step 4."""
    N, G = raw.shape
    nyq2 = 2.0 * nyq
    label, cnt = _find_regions(raw, nyq, splits)
    nreg = len(cnt)
    if nreg < 2:
        return raw.copy(), nreg
    adj = _edges_of(label, raw, nyq2)
    unwrap = solve_folds(nreg, cnt, adj)

    total = sum(cnt)
    if seed_vr is not None:
        # SEEDED anchor - mirror of the JS seeded branch: pick the integer global fold shift S that minimizes
        # the L1 mismatch between the unfolded field and the expected radial velocity.
        lbl = np.where(label >= 0, label, 0)
        d0 = raw + unwrap[lbl] * nyq2 - seed_vr
        mask = (label >= 0) & np.isfinite(seed_vr) & np.isfinite(raw)
        d0 = d0[mask]
        best_s, best_cost = 0, float("inf")
        if d0.size:
            for S in SEED_SHIFT_ORDER:
                cost = float(np.abs(d0 + S * nyq2).sum())
                if cost < best_cost:
                    best_cost, best_s = cost, S
        unwrap = unwrap + best_s
    else:
        # DEFAULT (no seed): shift so the gate-weighted mean fold is ~0.
        off = int(round(sum(cnt[r] * unwrap[r] for r in range(nreg)) / total)) if total else 0
        unwrap -= off

    out = np.full((N, G), np.nan)
    for r in range(N):
        for j in range(G):
            l = label[r, j]
            if l < 0:
                continue
            v = raw[r, j]
            if np.isfinite(v):
                out[r, j] = v + unwrap[l] * nyq2
    return out, nreg


def _wrap(v, nyq):
    """Alias a true velocity into [-nyq, nyq) — the folding the radar hardware does."""
    return ((v + nyq) % (2.0 * nyq)) - nyq


def selftest():
    """Offline synthetic checks for the temporal seed (no network / Py-ART). Proves (A) the seed fixes a
    mean-wind bias the 'mean fold ~= 0' default gets wrong, and (B) it leaves an already-correct (zero-mean)
    field unchanged — i.e. no regression where the default was right."""
    nyq = 25.0
    N, G = 360, 120
    rng = np.arange(G)
    fails = 0

    # --- (A) strong mean wind: a range ramp that crosses several Nyquist intervals, offset far from 0 so
    #         the mean-fold anchor lands on the wrong absolute fold; the seed (truth) recovers it. ---
    truthA = np.empty((N, G))
    for r in range(N):
        truthA[r, :] = 40.0 + 1.6 * rng          # ~40..232 m/s: mean ~136, spans >4 Nyquist intervals
    rawA = _wrap(truthA, nyq)
    outA_noseed, nregA = dealias_v2(rawA, nyq)
    outA_seed, _ = dealias_v2(rawA, nyq, seed_vr=truthA)
    err_noseed = np.nanmax(np.abs(outA_noseed - truthA))
    err_seed = np.nanmax(np.abs(outA_seed - truthA))
    ok_A = (err_seed < 1e-6) and (err_noseed > nyq)   # seed exact; default provably off by >=1 fold
    print("A mean-wind bias: regions=%d  default max-err=%.1f  seeded max-err=%.3f  ->  %s"
          % (nregA, err_noseed, err_seed, "PASS" if ok_A else "FAIL"))
    fails += not ok_A

    # --- (B) zero-mean field: the default already anchors correctly; the seed must not change the result. ---
    truthB = np.empty((N, G))
    for r in range(N):
        truthB[r, :] = -60.0 + 1.0 * rng          # -60..+59: symmetric-ish, mean ~0
    rawB = _wrap(truthB, nyq)
    outB_noseed, _ = dealias_v2(rawB, nyq)
    outB_seed, _ = dealias_v2(rawB, nyq, seed_vr=truthB)
    same = np.array_equal(np.nan_to_num(outB_noseed, nan=-999), np.nan_to_num(outB_seed, nan=-999))
    err_B = np.nanmax(np.abs(outB_seed - truthB))
    ok_B = same and err_B < 1e-6
    print("B zero-mean (no regression): seeded==default=%s  seeded max-err=%.3f  ->  %s"
          % (same, err_B, "PASS" if ok_B else "FAIL"))
    fails += not ok_B

    # --- (C) noisy seed robustness: seed = truth + N(0, 4 m/s) still picks the right global fold (it only
    #         has to resolve an INTEGER shift, so a smooth +/-few-m/s error can't flip it). ---
    rs = np.random.RandomState(1234)
    seedC = truthA + rs.normal(0.0, 4.0, truthA.shape)
    outC_seed, _ = dealias_v2(rawA, nyq, seed_vr=seedC)
    err_C = np.nanmax(np.abs(outC_seed - truthA))
    ok_C = err_C < 1e-6
    print("C noisy seed (+/-4 m/s): recovered truth max-err=%.3f  ->  %s" % (err_C, "PASS" if ok_C else "FAIL"))
    fails += not ok_C

    print("\n%s" % ("ALL PASS" if fails == 0 else ("%d CHECK(S) FAILED" % fails)))
    sys.exit(1 if fails else 0)


def main():
    if len(sys.argv) == 2 and sys.argv[1] == "--selftest":
        selftest()
        return
    if len(sys.argv) != 7:
        print(__doc__)
        sys.exit(1)
    site = sys.argv[1].upper()
    t = datetime.datetime(*[int(x) for x in sys.argv[2:7]])
    key = nearest(list_keys(site, t.date()), t)
    print("Volume:", key.rsplit("/", 1)[-1])
    import pyart
    data = download(key)
    tmp = tempfile.NamedTemporaryFile(suffix=".ar2v", delete=False); tmp.write(data); tmp.close()
    try:
        radar = pyart.io.read_nexrad_archive(tmp.name)
    finally:
        os.unlink(tmp.name)
    vd = radar.fields["velocity"]["data"]
    vs = next(s for s in range(radar.nsweeps) if np.ma.count(vd[radar.get_slice(s)]) > 0)
    sl = radar.get_slice(vs)
    nyq = float(radar.instrument_parameters["nyquist_velocity"]["data"][sl][0])
    raw = np.ma.filled(vd[sl].astype(float), np.nan)
    print("velocity sweep %d  Nyquist %.2f m/s (%.0f mph)" % (vs, nyq, nyq * 2.237))

    mine, nreg = dealias_v2(raw, nyq)
    truth = np.ma.filled(pyart.correct.dealias_region_based(radar, nyquist_vel=nyq)["data"][sl].astype(float), np.nan)
    fin = np.isfinite(mine) & np.isfinite(truth)
    agree = float(np.mean(np.abs(mine[fin] - truth[fin]) < nyq))
    print("app-mirror  regions=%d  range %.0f..%.0f m/s" % (nreg, np.nanmin(mine), np.nanmax(mine)))
    print("Py-ART      range %.0f..%.0f m/s" % (np.nanmin(truth), np.nanmax(truth)))
    print("agreement (same fold, |diff| < Nyquist): %.2f%% of %d gates" % (100 * agree, fin.sum()))

    gx = radar.gate_x["data"][sl] / 1000.0; gy = radar.gate_y["data"][sl] / 1000.0
    rng = np.hypot(gx, gy); box = (rng > 5) & (rng < 60)
    tb = np.ma.masked_where(~box | ~np.isfinite(truth), truth)
    ci = np.unravel_index(np.ma.argmin(tb), tb.shape)
    print("couplet core @ %.0f km:  Py-ART %+.0f mph | app-mirror %+.0f mph | raw %+.0f m/s"
          % (rng[ci], truth[ci] * 2.237, mine[ci] * 2.237, raw[ci]))


if __name__ == "__main__":
    main()
