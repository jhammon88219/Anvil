// Answer key for the radar cutover phase 1: V1's own target-height pick + Bunkers on hand-built profiles, one per tier.
// node bunkers.mjs   (prints one JSON line per case; RadarV2StormMotionTests embeds the numbers)
import { harnessBunkers } from './js/radar-decode.js';

// A profile every `step` m from `from` to `to`, wind turning and strengthening with height; phi alternates so the
// lowest-angle tie-break is exercised where two cuts land on the same height.
function profile(from, to, step, turnDeg, baseSpeed, shearPerKm, phis) {
    const pts = [];
    for (let h = from, i = 0; h <= to; h += step, i++) {
        const sp = baseSpeed + shearPerKm * h / 1000;
        const dir = (200 + turnDeg * h / 6000) * Math.PI / 180;
        for (const phi of phis) pts.push({ h: h + (phi - phis[0]) * 3, u: sp * Math.sin(dir), v: sp * Math.cos(dir), phi: phi });
    }
    return pts;
}

const cases = {
    bunkers: profile(100, 6200, 90, 70, 5, 4, [0.5, 1.3]),
    meanNoHead: profile(100, 4200, 120, 40, 6, 3, [0.9]),
    gap: profile(100, 1500, 100, 30, 6, 3, [0.5]).concat(profile(3500, 6100, 100, 30, 6, 3, [6.4])),
    weakShear: profile(100, 6200, 100, 0, 12, 0, [1.8]),
    shallow: profile(100, 1800, 100, 30, 6, 3, [0.5]),
    few: profile(2600, 3000, 200, 30, 6, 3, [0.5]),
};
for (const name of Object.keys(cases)) {
    const r = harnessBunkers(cases[name]);
    delete r.rej;
    console.log(name, JSON.stringify(r));
}
