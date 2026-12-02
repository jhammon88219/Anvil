
// ===== APPENDED BY THE V2 ANSWER-KEY HARNESS (scratch copy only; the repo's radar-decode.js is untouched) =====
// Runs V1's own velocity path (velocityDealiased: dealias + pair unfold + the cut's VAD seed profile) on one tilt file.
export async function harnessVelocity(bytes, seedProfile) {
    const dec = await loadDecoder();
    const radar = new dec.Level2Radar(dec.Buffer.from(bytes));
    _sharedDealiased = null;
    _decodeSeedProfile = seedProfile || null;
    _decodeVadProfile = null;
    _dealiasInfo = '';
    const sd = velocityDealiased(radar);
    return { radials: sd.radials, elev: sd.elev, vad: _decodeVadProfile, info: _dealiasInfo };
}

// Runs V1's own KDP (kdpFromPhi on the surveillance cut's ΦDP, reflectivity and ρHV), exactly as buildKdp feeds it,
// and returns the per-radial KDP values (null = none) before they are drawn.
export async function harnessKdp(bytes) {
    const dec = await loadDecoder();
    const radar = new dec.Level2Radar(dec.Buffer.from(bytes));
    radar.setElevation(Math.min.apply(null, radar.listElevations()));
    const phiR = momentRadials(radar, 'phi');
    const reflR = momentRadials(radar, 'reflect');
    const rhoR = momentRadials(radar, 'rho');
    return phiR.map(function (p, i) {
        if (!p || !p.moment_data) return null;
        return kdpFromPhi(p, reflR && reflR[i], rhoR && rhoR[i], 10);
    });
}

// V1's own VAD ring points (vadPointsForCut) for every velocity cut of one tilt file, in listElevations order, with the
// cut's median angle: the storm motion's per-cut inputs, before the fold check and the merge.
export async function harnessVwpCuts(bytes) {
    const dec = await loadDecoder();
    const radar = new dec.Level2Radar(dec.Buffer.from(bytes));
    const out = [];
    const elevs = radar.listElevations() || [];
    for (let k = 0; k < elevs.length; k++) {
        radar.setElevation(elevs[k]);
        const vr = momentRadials(radar, 'velocity');
        let hasVel = false;
        for (let i = 0; i < vr.length; i++) { if (vr[i] && vr[i].moment_data) { hasVel = true; break; } }
        if (!hasVel) continue;
        const phi = medianElevationAngle(radar, vr.length);
        if (isFinite(phi) && phi > VWP_MAX_PHI) continue;
        const pts = vadPointsForCut(radar);
        out.push({ elev: elevs[k], phi: phi, pts: pts.map(function (p) { return [p.h, p.u, p.v, p.phi, p.r]; }) });
    }
    return out;
}

// V1's own target-height pick + Bunkers on a hand-built profile of {h, u, v, phi} points (decodeVwp's last two steps).
export function harnessBunkers(points) {
    const merged = points.slice().sort(function (a, b) { return a.h - b.h; });
    return bunkersFromProfile(selectTargetHeights(merged));
}

// Runs V1's own SRV builder (buildSrv) at a given storm motion and returns its value grid (Int16, 0.1 m/s; the
// Inspector's grid), which is built from the very array buildSrv draws.
export async function harnessSrv(bytes, seedProfile, speedMs, dirDeg) {
    const dec = await loadDecoder();
    const radar = new dec.Level2Radar(dec.Buffer.from(bytes));
    _sharedDealiased = null;
    _decodeSeedProfile = seedProfile || null;
    _decodeVadProfile = null;
    _dealiasInfo = '';
    _stormMotion = { speedMs: speedMs, dirDeg: dirDeg };
    return buildSrv(radar, 0, 0, 10, true).grid;
}
