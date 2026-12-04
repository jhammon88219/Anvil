// Answer key for radar engine V2 phase 4: V1's SRV value grid (buildSrv), from V1's own JS.
// node srv.mjs <outDir> <file.V06> <speedMs> <dirDeg>
// Writes <name>.srv.bin: int32 N, int32 G, then N*G int16 (round(SRV x 10); -32768 = no value), little-endian.
import fs from 'node:fs';
import path from 'node:path';
import { harnessSrv } from './js/radar-decode.js';

const [outDir, file, speed, dir] = process.argv.slice(2);
const grid = await harnessSrv(new Uint8Array(fs.readFileSync(file)), null, Number(speed), Number(dir));
const N = grid.az.length, G = grid.nGates;
const head = Buffer.alloc(8);
head.writeInt32LE(N, 0); head.writeInt32LE(G, 4);
const name = path.basename(file, '.V06');
fs.writeFileSync(path.join(outDir, name + '.srv.bin'), Buffer.concat([head, Buffer.from(grid.values.buffer, grid.values.byteOffset, grid.values.byteLength)]));
console.log(name, 'srv N', N, 'G', G, 'motion', speed, dir);
