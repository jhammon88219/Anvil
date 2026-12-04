// Answer key for the radar cutover phase 1: V1's own storm motion (decodeVwp) and its per-cut VAD ring points.
// node vwp.mjs <outDir> <label> <file.V06> [<file.V06> ...]
// Writes <label>.vwp.json: { result: decodeVwp(files), files: [ { name, cuts: [ { elev, phi, pts: [[h,u,v,phi,r]] } ] } ] }.
import fs from 'node:fs';
import path from 'node:path';
import { decodeVwp, harnessVwpCuts } from './js/radar-decode.js';

const [outDir, label, ...files] = process.argv.slice(2);
const buffers = files.map(function (f) { const b = fs.readFileSync(f); return b.buffer.slice(b.byteOffset, b.byteOffset + b.byteLength); });
const result = await decodeVwp(buffers);
delete result.rej;
const perFile = [];
for (const f of files) {
    perFile.push({ name: path.basename(f), cuts: await harnessVwpCuts(new Uint8Array(fs.readFileSync(f))) });
}
fs.writeFileSync(path.join(outDir, label + '.vwp.json'), JSON.stringify({ result: result, files: perFile }));
console.log(label, JSON.stringify(result));
