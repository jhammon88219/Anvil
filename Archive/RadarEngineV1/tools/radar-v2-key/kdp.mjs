// Answer key for radar engine V2 phase 5: V1's KDP values (kdpFromPhi), from V1's own JS.
// node kdp.mjs <outDir> <file.V06>
// Writes <name>.kdp.bin: int32 N, int32 G, then N*G float64 (NaN = no value), little-endian.
import fs from 'node:fs';
import path from 'node:path';
import { harnessKdp } from './js/radar-decode.js';

const [outDir, file] = process.argv.slice(2);
const rows = await harnessKdp(new Uint8Array(fs.readFileSync(file)));
const N = rows.length;
let G = 0;
for (const r of rows) if (r && r.length > G) G = r.length;
const head = Buffer.alloc(8);
head.writeInt32LE(N, 0); head.writeInt32LE(G, 4);
const vals = new Float64Array(N * G).fill(NaN);
let count = 0;
for (let i = 0; i < N; i++) {
    const r = rows[i];
    if (!r) continue;
    for (let j = 0; j < r.length; j++) if (r[j] !== null && r[j] !== undefined) { vals[i * G + j] = r[j]; count++; }
}
const name = path.basename(file, '.V06');
fs.writeFileSync(path.join(outDir, name + '.kdp.bin'), Buffer.concat([head, Buffer.from(vals.buffer)]));
console.log(name, 'kdp N', N, 'G', G, 'values', count);
