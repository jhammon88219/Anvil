# Archive: radar engine V1 and the MapLibre page (archived 2026-12-04)

Anvil used to draw its map in a hidden WebView2 page (MapLibre GL JS), and radar engine V1 decoded and drew radar in
that page's JavaScript. The NativeMaps port and the radar cutover (`docs/radar-cutover-plan.md`) replaced both: the map
is NativeMaps, and radar engine V2 (C#, `Anvil.Core/Models/RadarV2`) decodes, draws and reports. The user's call was to
remove the whole page, with no switch back. Nothing in this folder is built or shipped; it is kept for reference and so
the V2 test keys can be regenerated.

Every file here sits at the SAME relative path it had in the repo, so `Archive/RadarEngineV1/Anvil.App/...` was
`Anvil.App/...`. To bring one back, move it to the matching path (the user does git; check the git tag the user made).

## What moved here

| From | What it was |
| --- | --- |
| `Anvil.App/Assets/Map/map.html`, `js/`, `styles/`, `vendor/`, `fonts/`, `sprites/`, `style*.json`, `README.md` | The MapLibre page: every map layer, V1's radar JS (`radar.js`, `radar-worker.js`, `radar-decode.js`, `radar-products.js`, `radar-ramps.js`, `radar-validate.js`), the decoder in `vendor/` |
| `Anvil.App/WebMessageRouter.cs` | The page's messages into C# |
| `Anvil.App/WebViewEnvironment.cs` | The shared WebView2 environment |
| `Anvil.App/Dialogs/ValidationReportDialog.xaml(.cs)` | The Dev tab's Validate card result |
| `Anvil.Core/ViewModels/Radar/RadarValidationViewModel.cs` | The Validate card (dealias scoring over the corpus, run in the page) |
| `Anvil.Core/Services/Radar/RadarCorpusProvider.cs`, `IRadarCorpusProvider.cs`, `Models/Radar/RadarCorpusEntry.cs` | The corpus list the Validate card fed to the page |
| `Anvil.Tests/RadarValidationScoringTests.cs` | Its tests |
| `tools/radar-v2-key/` | Runs V1's archived JS under Node.js to make the answer keys `RadarV2VelocityTests`, `RadarV2KdpTests` and `RadarV2StormMotionTests` check against. `make-key.ps1` was pointed at this folder, so it still runs from here |

Deleted outright (not here): `RadarReportShadow` and its tests in `RadarV2ReportsTests` (the phase 2 shadow comparer;
nothing used it after phase 5), and `IMapService` / `MapService`'s three validation calls.

## What stays in the repo and is still used

- **Still fenced (radar engine V1's C# half, the sealed rule in CLAUDE.md still applies):** `Level2RadarService` and
  `Level2Format` (download, cache, unpack), `RadarLoopEngine`, `RadarViewModel`'s loop / frame / live-poll / storm-motion
  code, `ScanPlan`, `LivePollPlanner`, the other listed Core types, and the `TiltCheck` tool. V2 feeds this loop through
  its public methods (`MainWindow.NativeMapRadarReports.cs`).
- `Anvil.App/Assets/Radar/radar-ramp-tables.js`: V2's colour tables, read at run time (`RadarRamps`).
- `Anvil.App/Assets/RadarCorpus/`: the .V06 volumes; the V2 tests read them from the repo.
- `Anvil.App/Assets/Map/state-boundaries.geojson`, `conus-boundary.geojson`, `county-labels.geojson`: read by the native map.

## Follow-ups (not done in the archive)

1. **Prune the script commands.** `MapService` still holds an inert `NoMapPage`, so every `window.*` call it formats does
   nothing. The `IMapService` methods that only ran page scripts (and their test fakes) can go; the mirrors
   (`Markers`, `Outlook`, `Scope`, `Radar`, `ModelField`) stay.
2. **The Pipeline Console is dead.** `PipelineConsoleViewModel` polled the page's `pipelineSnapshot()`, which now
   always reads `null`. Remove it as a unit (grep "PIPELINE CONSOLE") or rebuild it on V2's state.
3. **The loop-holding blur is gone.** The frosting behind the loop gate was page CSS (`setMapBlur`). A native version
   needs a blur in NativeMaps or a XAML effect over the map; until then only the gate's dim shows.
4. **The radar-site accent halo is gone.** It was page-only CSS on the site keys; the native site keys
   (`MainWindow.NativeMapSiteKeys.cs`) can take one if wanted.
5. **Stale comments.** A few comments in fenced files still name the page or `WebMessageRouter` (for example
   `RadarViewModel` near line 53, `RadarPerfCounters.NoteDiagEcho`). They are left alone until engine work is approved.
6. **CLAUDE.md's page sections** (the `Assets/Map` JS modules, MapLibre gotchas) describe this archive; trim them when
   convenient.

## The git tag

The user makes the tag (for example `radar-engine-v1-final`) on the last commit that still had the page, so the whole
working V1 can be checked out in one step.
