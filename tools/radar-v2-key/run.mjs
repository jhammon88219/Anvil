// Answer key for radar engine V2 phase 3: V1's dealiased velocity, gate for gate, from V1's own JS.
// node run.mjs <outDir> <file.V06> [<seedFrom.V06>]
// Writes <name>[.seeded].vel.bin: int32 N, int32 G, then N*G float64 (NaN = no value), then N*G bytes range-folded,
// and <name>[.seeded].json: { elev, info, vad }.
import fs from 'node:fs';
import path from 'node:path';
import { harnessVelocity } from './js/radar-decode.js';

const [outDir, file, seedFrom] = process.argv.slice(2);
let seed = null;
if (seedFrom) {
    const s = await harnessVelocity(new Uint8Array(fs.readFileSync(seedFrom)), null);
    seed = s.vad;
}
const r = await harnessVelocity(new Uint8Array(fs.readFileSync(file)), seed);
const radials = r.radials || [];
const N = radials.length;
let G = 0;
for (const d of radials) if (d && d.moment_data && d.moment_data.length > G) G = d.moment_data.length;
const head = Buffer.alloc(8);
head.writeInt32LE(N, 0); head.writeInt32LE(G, 4);
const vals = new Float64Array(N * G).fill(NaN);
const rf = new Uint8Array(N * G);
for (let i = 0; i < N; i++) {
    const d = radials[i];
    if (!d || !d.moment_data) continue;
    for (let j = 0; j < d.moment_data.length; j++) {
        const v = d.moment_data[j];
        if (v !== null && v !== undefined) vals[i * G + j] = v;
        if (d.range_folded && d.range_folded[j]) rf[i * G + j] = 1;
    }
}
const name = path.basename(file, '.V06') + (seedFrom ? '.seeded' : '');
fs.writeFileSync(path.join(outDir, name + '.vel.bin'), Buffer.concat([head, Buffer.from(vals.buffer), Buffer.from(rf.buffer)]));
fs.writeFileSync(path.join(outDir, name + '.json'), JSON.stringify({ elev: r.elev, info: r.info, seed, vad: r.vad && r.vad.map(p => ({ h: p.h, u: p.u, v: p.v })) }));
console.log(name, 'N', N, 'G', G, r.info, 'vad', r.vad ? r.vad.length : 0);
