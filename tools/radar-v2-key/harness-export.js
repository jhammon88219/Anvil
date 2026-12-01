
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
