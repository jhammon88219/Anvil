# CLAUDE.md sections about the archived MapLibre page (moved here 2026-12-04)

These are the parts of the repo's CLAUDE.md that described the MapLibre page and radar engine V1's JavaScript,
moved here VERBATIM when the page was archived (see README.md beside this file). Paths in them
(`Anvil.App/Assets/Map/...`) now live under `Archive/RadarEngineV1/Anvil.App/Assets/Map/...`. History, not
instructions: nothing here is built any more. Feature bullets still in CLAUDE.md may also name a page module
(`warnings.js`, `outlook.js` ...); those halves describe this archive too.

## From "Architecture": the Map page and Radar JS sections

### Map page (`Assets/Map`)

- **`map.js`** = orchestrator, a classic script that dynamic-`import()`s per-feature ES modules (`outlook.js`,
  `watches.js`, `warnings.js`, `storm-reports.js`, `radar-sites.js`, `markers.js`, `states.js`, `geo.js`,
  `layers.js`, `theme.js`, `geojson-overlay.js`); each module owns its state + `reAdd(map)`. MapLibre v5.21.1.
- ⚠️ **ONE MapLibre map PER PANE** (`maps[]`, cameras synced); `window.*` shims fan out. `reAddAll(map)` is
  the ONE ordered overlay restore (style switch + new pane). Primary-only: DOM markers + animated camera moves.
- ⚠️ **The pane ARRANGEMENT is written twice** — `MainWindow.xaml` pane-header grid and `map.js paneRects`. Change both.
- The launch map is created by the BOOT at the bottom of `map.js` (style resolved against tile source first).
- **Layer stack:** the grouped overlays (radar+rings/ruler, outlook, watches, warnings, damage, reports) sit in
  ONE band under the state lines, in the USER's order — `layers.js restack()` runs after EVERY `addLayer`
  (`watchStack` wraps it per map), so a module's own `beforeId` only matters for an instant. A new overlay
  that should be orderable = a `GROUPS` entry + `LayerOrder` id + a `LayerId` section.
- **Basemap hide / groups** (`basemap.js` ← `BasemapViewModel`; tools-tier Map key + car flyout): groups =
  protomaps SOURCE-LAYERS (ids mirrored in `Models/Map/BasemapGroups`), ROADS split per FEATURE `kind` (an ANDed filter
  clause in the original filter's own syntax — the styles mix legacy + expression); state is baked into the next style
  via setStyle `transformStyle` (no flash on a theme switch); blank = `--anvil-map-blank`. Hide is session-only; legacy
  `"roads"`/`"names"` ids expand in `Normalize`. No dimmer (removed). ⚠️ The isolation mask paints BLANK while hidden.
  COUNTY NAMES (`county_names`) are NOT in the tiles: `counties.js` draws `county-labels.geojson` (GENERATED,
  `tools/make_county_labels.py`, Census internal points) over every overlay, under the isolation mask; `groupOf` matches its layer id.
  ⭐ **Add a group = a leaf in `BasemapGroups.Tree` + its rule in `basemap.js groupOf`** — the flyout is a tree of
  `BasemapCategory` expanders (box = select-all, DragMoveLayerExpander's rule), built from that list.
- **Basemap tile source** is a SOURCE swap on the same five Protomaps-schema styles (`tileSourceFor` /
  `resolveStyle`; offline = no fetch). ⚠️ **Don't reach for another vendor** — different schema.
  `docs/basemap-tile-source.md`.
- **Virtual hosts** (all `Allow`): `mapassets`, `mapdata` (the ~29 GB `usa_full.pmtiles` folder),
  `spcoutlooks`, `spcwatches`, `warnings`, `stormreports`, `damagesurveys`, `tropical`, `forecast`, `radarlevel2`, `radarcorpus` (Debug).

### Radar JS

- `radar.js` = the LOOP engine + WebGL custom layer (`window.RadarLayer`); satellites `radar-scope.js` (range
  rings), `radar-inspect.js` (cursor readout), `radar-ruler.js` (range ruler), `radar-validate.js` (Debug scorer, lazy).
- **Range ruler** (`radar-ruler.js`, a BOLT-ON: module + csproj line + `setRangeRuler`/`setDistanceUnits` shims +
  `IsRangeRulerOn`): graduated spoke site→ring, BEAD takes range+azimuth, KNOB azimuth only. Radius READ from
  `Scope.getRange()` — never copied. Axis/ticks/labels in every pane, handles + chip primary-only. Tick step and
  length are ZOOM-derived (it listens to the primary map's move/zoom); every dragged lng goes through
  `unwrapLng` (Alaska). Distances format from `AppSettings.DistanceUnits` — ⚠️ the rule is MIRRORED in
  `Models/Map/DistanceUnits.cs`, change both. ANCHOR (`AppSettings.RulerAnchor`, Site|Location): from your
  location the spoke is a RAY to the ring's far crossing, all math in the SITE's frame; the point is pushed by
  `MapViewModel` (Markers → `Radar.SetRulerLocation`), the page never reads markers.js. COLOUR
  (`AppSettings.ScopeColor`, presets `Models/Radar/ScopeColors`, OUTLINE ring AND ruler) = map.js
  `setScopeColor` writing `--anvil-scope-ring`/`--anvil-ruler-ink` INLINE on `:root` — ⚠️ it lands in page CSS, so
  only `ScopeColors.Normalize`'d `#RRGGBB` may reach it.
- **Range rings** (`radar-scope.js`): reflectivity OUTLINE + velocity reach + distance rings; master on/off = tools-tier key
  beside the Ruler (`RangeRings.RingsVisible` → `setRangeRings` first arg). ⚠️ The plain SITE RING (`ShowSiteRing`,
  default on, fixed look, layer `level2-range-site`) is OUTSIDE that master and yields to the styled outline. All their settings are
  Settings → Rings & Ruler (`Composites/RangeRingSettingsTab` → `Controls/RingsSettingsConsoles/*`) over **`Radar.RangeRings`**
  (`RangeRingsViewModel`; per-ring `RingStyleViewModel` × 3, each with its `Defaults` → ONE card `RingsSettingsConsoleRingStyle`
  declared ×3). Which → `setRangeRings`;
  look → ONE JSON `setRangeRingStyle` (`BuildStyleJson`; strokes are `Models/Radar/RingStyle` RECORDS replaced
  whole; line tokens MIRROR `DASHES` in radar-scope.js); outline colour stays `ScopeColor` (ruler shares it). The
  label handle (primary pane, ON the outer ring = reach.refl, drawn as a COPY of the ruler knob; `RingKnobSize` sizes BOTH) posts `rangeRingLabelBearing` on dragend → persisted,
  NOT echoed back. ⚠️ Looks are PATCHED (setPaintProperty, fades), never re-added (a re-added layer blanks); moving
  labels flips them to overlap+ignore-placement while live (a re-placed symbol fades in from 0 → vanished on drag).
  Radii = the DISPLAYED frame's `reach {refl, vel}` (decode → `frames[]` → `syncScope` in `showCurrentAll`), never
  the last decode. Unit divisors live ONCE in `geo.js UNIT_METERS` (ruler + rings).
- The loop / worker pool / decode half of the page is the SEALED engine — see "⛔ Radar engine V1" above.


## From "Theme": the page's theme command

- A switch is ONE command, `IMapService.ApplyThemeAsync(theme, style)` → `window.applyTheme`; `data-theme`
  must land before `applyStyle`→`reAddAll`. Don't split it.

## From "Theme": theme.css rules

- ⚠️ Unchecked invariants: theme id ↔ `theme.css` block (dark = bare `:root`); `GroundColor` ↔
  `--anvil-ground` (written twice); `MapStyleId` exists in `StyleProvider` (`"dataVizlight"`, lowercase L).
- `theme.css`: CSS uses `var()` with no fallback; MapLibre/canvas/SVG go through `theme.js color(name,
  fallback)` and **always pass a fallback** (empty colour throws in MapLibre). Read per build, never into a
  module const. `applyTheme` calls `Markers.refresh()`/`RadarSites.refresh()` (baked colours).

## From "Build + gotchas": page JS content lines

- ⚠️ **A new `Assets/Map` JS file needs its OWN `<Content Update>` line in `Anvil.App.csproj`** — there is no
  glob, and without it the module silently never ships (the page 404s on its dynamic import).

## From "Build + gotchas": WebGL

- **WebGL:** anything sampled must be same-origin; never `raster-resampling:'nearest'` on a transparent raster
  (black square under ANGLE).

## From "Next steps": the dead DOW path in V1's JS (now archived, nothing to delete in the app)

  + DELETE the dead DOW path when it lifts (feature removed 2026-11-11, engine left untouched): radar.js `showDow` (~2022–2060) +
  its comments (~1203), radar-decode.js `decodeDowFrame` (~1924–2000) + DOW mask comments (~1051, ~1897), radar-scope.js ~502.

## From "Composition": the [radar-js] echo

  deliberate (crash handlers, `[radar-js]`, bundled-asset load fails). ⚠️ `[radar-js]` is echoed by a background
  reader (`WebMessageRouter.RadarEcho`) — a Debug.WriteLine on the UI thread cost ~7 ms per line under the debugger.
