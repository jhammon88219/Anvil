# Radar engine V2 answer key

Radar engine V2 (`docs/radar-engine-v2-plan.md`) ports V1's velocity to C# and must give **gate-for-gate the same
result** as V1. The only true answer key is V1's own JavaScript, so this folder runs it under Node.js (a developer
tool only; nothing in Anvil uses Node).

- `make-key.ps1` copies V1's map JavaScript to a work folder, appends `harness-export.js` to the COPY of
  `radar-decode.js` (one function that calls V1's own `velocityDealiased`), and runs `run.mjs` on every corpus file
  (plus two seeded runs). V1's files in the repo are never changed.
- Each run writes `<name>.vel.bin` (V1's dealiased velocity and range-folded flags) and `<name>.json` (its diagnostics
  line and wind profile), and the script prints each file's SHA-256.
- `Anvil.Tests/RadarV2VelocityTests` holds those hashes. To see where a mismatch is, set `ANVIL_V1_VELOCITY_KEYS` to
  the work folder's `out` and run the tests: they then compare gate by gate.
- `srv.mjs` runs V1's `buildSrv` at a fixed storm motion (its value grid) and `kdp.mjs` V1's `kdpFromPhi` (exact
  values), for `RadarV2VelocityTests` and `RadarV2KdpTests`.
- Storm motion (radar cutover phase 1): `vwp.mjs` runs V1's `decodeVwp` on a set of tilt files and records every cut's
  VAD ring points (`<label>.vwp.json`); `bunkers.mjs` runs V1's target-height pick and Bunkers on hand-built profiles
  (one per tier; `RadarV2StormMotionTests` embeds the numbers). To check a whole volume, copy its base `.V06` and its
  `_eNNN` tilts from the app's radar cache into `<work>\vwp\<label>\` before running `make-key.ps1`.
- Pair unfold (VCP 112) is checked on a synthetic dual-PRF file the test builds: set `ANVIL_V1_SYNTHETIC_OUT` to a
  folder, run the tests once to write it, then `make-key.ps1 -Synthetic <that file>`.

Temporary: delete this folder with V1 (the after-port archive), when V1 is no longer the reference.
