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

- **Still fenced (the C# half, renamed radar engine V2 on 2026-12-07 since V2 runs on it; the sealed rule in CLAUDE.md applies):** `Level2RadarService` and
  `Level2Format` (download, cache, unpack), `RadarLoopEngine`, `RadarViewModel`'s loop / frame / live-poll / storm-motion
  code, `ScanPlan`, `LivePollPlanner`, the other listed Core types, and the `TiltCheck` tool. V2 feeds this loop through
  its public methods (`MainWindow.NativeMapRadarReports.cs`).
- `Anvil.App/Assets/Radar/radar-ramp-tables.js`: V2's colour tables, read at run time (`RadarRamps`).
- `Anvil.App/Assets/RadarCorpus/`: the .V06 volumes; the V2 tests read them from the repo.
- `Anvil.App/Assets/Map/state-boundaries.geojson`, `conus-boundary.geojson`, `county-labels.geojson`: read by the native map.

## Removed after the archive (2026-12-04, second pass)

- **MapService's script calls.** `IMapView`, `NoMapPage`, `Attach`, and the script formatting (`Call`, `FormatArg`) are
  deleted; so are `GetCameraAsync`, `JumpToAsync` (the old engine switch), `DescribeStormReportsAsync` (a page
  read-back) and `GetPipelineSnapshotAsync`. Every remaining `IMapService` command either updates a mirror or is an
  empty `Task.CompletedTask`.
- **The Pipeline Console** (deleted: `PipelineConsoleViewModel`, `PipelineConsoleWindow`, `PipelineCellStateToBrushConverter`,
  the Dev tab switch, the "pipeline" window registration). What it showed, for a rebuild on engine V2:
  - its own wide window, opened from the Dev tab, observe-only (no seek, no render change);
  - ONE row per radar product, all seven at once whatever the panes show: a mini-scrubber with a cell per loop frame,
    each cell Unbuilt / Queued / In flight / No data / Built, filling live ("Duo fills, Trio completes": Ref + Vel
    per frame, SRV held until the storm motion resolves, dual-pol dark until the idle second wave);
  - per row, time to FIRST paint and time to the WHOLE loop from the site click ("…" waiting, "—" never, "no data" when
    built everywhere with no data, such as CC on a pre-dual-pol volume);
  - one shared playhead mirroring the main viewer's frame;
  - a storm-motion block: computing / resolved / insufficient (with the reason and top height) / idle; when resolved,
    bearing, kt and mph, the source and tier (both when they differ), and cuts, levels or cells as the basis;
  - a flags line: the active product, velocity prefetch and full prefetch on/off, and the wanted product set.
  On V2 the same facts live in `RadarDecodeStaging` (wanted, prefetch, trio settled), `RadarBuildProgress` and
  `RadarStormMotion`, so a rebuild reads those instead of polling a page.

## Follow-ups (not done in the archive)

1. **Drop the empty IMapService commands.** About fifty commands now do nothing. Removing them means editing ~120 call
   sites in the view models (and the overlay base classes' abstract push methods), and ~50 more in the FENCED
   `RadarViewModel` / `RadarLoopEngine`, which needs the fence yes.
2. **Rebuild the Pipeline Console on V2** if wanted (its features are listed above).
3. **The loop-holding blur is back (2026-12-06).** It was page CSS (`setMapBlur`); now the loop gate's own background
   is an in-app acrylic (`LoopHoldingGate.xaml`) that blurs the native map behind it.
4. **The radar-site accent halo is gone.** It was page-only CSS on the site keys; the native site keys
   (`MainWindow.NativeMapSiteKeys.cs`) can take one if wanted.
5. **Stale comments.** A few comments in fenced files still name the page or `WebMessageRouter` (for example
   `RadarViewModel` near line 53, `RadarPerfCounters.NoteDiagEcho`). They are left alone until engine work is approved.
6. CLAUDE.md's page sections moved to `CLAUDE-page-sections.md` beside this file. Feature bullets still in CLAUDE.md
   name page modules in places (`warnings.js` ...); those halves are history too.

The archive is committed but marked `linguist-vendored` in `.gitattributes`, so it stays out of GitHub's language stats.

## The git tag

The user makes the tag (for example `radar-engine-v1-final`) on the last commit that still had the page, so the whole
working V1 can be checked out in one step.
