# Housekeeping pass P02 - Anvil.App root files + Controls/Windows

## 1. Summary
Date(s): 2026-12-10, procedure version: 2026-12-10
Status: done (both batches passed F5).
The slice was mostly sound, but it carried a lot of history and WebView-era comments, plus one 1,024-line
MainWindow.xaml.cs. Batch 1 (DevJohn's three decisions) passed F5. DevJohn then picked "all remaining", and batch 2
did them:
- MainWindow.xaml.cs is split, move-only, into Layout and Caption partials. Its constructor now calls named Init
  methods.
- Dead code and stale comments are gone; one colour set and one style-refresh helper replace the copies.
- Two async void handlers now log instead of crashing.
27 fixed, 1 on purpose, 1 note only; 4 items parked for other slices.

## 2. Scope
- Slice: two map slices taken together (DevJohn: "Slices 1 + 6").
  - The map was renumbered in this pass's pre-flight (slice_map.py fix, SKILL.md section 11). DevJohn's
    old 1 and 6 are the new 1 and 5, the same folders.
  - Slice 1: `Anvil.App (root files)` = App.xaml(.cs), MainWindow.xaml(.cs), MainWindow.FullScreen.cs,
    MainWindow.NativeMap.cs, MainWindow.Theme.cs
  - Slice 5: `Anvil.App/Controls/Windows` = AtlasWindow, MesoDiscussionWindow, OutlookDiscussionWindow,
    SettingsWindow (xaml + cs each)
- Size: 15 files, 5,821 lines (slice 1: 7 files, 2,730 lines; slice 5: 8 files, 3,091 lines)
- New or changed since this slice's last pass: first pass
- Baseline (pre-flight, HEAD 21d956b; the only uncommitted files are the pass's own map and skill edits):
  - Build (Debug, incremental): 0 errors, 0 warnings
  - Anvil.Tests: 1545/1546 passed
  - NativeMaps.Tests: 433/440 passed, 7 skipped
  - Already failing: `SpcRiskCatalogTests.EmbeddedCatalog_StillMatchesNoaasPublishedSymbology` (network, NOAA),
    the same as P01.
- Fence files in the slice (read-only): none. RadarViewModel.cs was read only, for P02-02.
- Left out on purpose and why: none.

## 3. Before numbers (the sweep, section 2)
| Check | Count | Notes |
| --- | --- | --- |
| Build warnings in slice | 0 | |
| Files > 600 lines / methods > 60 lines | 3 / 1 | MainWindow.xaml.cs (1,024), MainWindow.xaml (758), AtlasWindow.xaml (1,201). The 2 XAML files are declared UI, no finding. The `MainWindow` constructor is about 260 lines. P02-15 |
| async void / .Result / un-awaited | 3 / 0 / 0 | All event handlers. `OnNativeMapViewLoaded` catches; `OnSweepReportRequested` and `OnClearUsageClick` do not. P02-16 |
| Empty or silent catches | 0 | The two catch-alls (FullScreen, NativeMap) log |
| UI built in code | 0 | |
| Hard-coded colours / sizes | 1 XAML literal + data colours | `RootGrid Background="#FF0A0A0A"` (P02-19). The Atlas data colours are repeated (P02-22) |
| TODO / HACK / commented-out code | 0 / 0 / 0 | |
| Comment lines with glyphs | 0 | One `—` escape written into a comment (P02-21) |
| Diagrams in comments | 0 | |
| Dead code (zero references) | 4 | `_stormCellService`, `VisibleWhenBoth`, `PersistSectionExpansion` (empty), about 6 usings. P02-03 to P02-06 |
| Unhooked event subscriptions | 0 leaks | MainWindow's hooks live as long as the window |
| Near-duplicate blocks | 4 | Native-style refresh x4 (P02-12), pane-edge maths x3 (P02-13), x:Bind visibility helpers in 4 windows (parked, P02-30), the 4 PaneHeader blocks (on purpose, P02-29) |

## 4. Findings
| ID | Where | Category | What is wrong | Proposed fix | Sev | Effort | Risk | Tags | Outcome |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| P02-01 | `MainWindow.xaml:173-181` | J. Comments | The pane-rect comment says the rects are "EXACTLY the WebView's rect", points at "map.js paneRects()" and says "WebView boundary: change both". There is no WebView or map.js now, so the "change both" rule sends a reader looking for a file that is gone. | Say what the rects line up with now (the native map host) and drop the JS rule. | 2 | XS | low | | fixed (batch 2): the comment says the rects line up with the native map host; the JS rule is gone |
| P02-02 | `App.xaml.cs:177-179` | J. Comments | Says our Level II VAD is the storm-motion fallback and "lives in the WebView". There is no WebView, and no C# Level II VAD provider is registered or found. | Say what is true: only Level III NVW is in the chain. Where (or whether) a Level II fallback exists now is a radar question, parked (part 4b). | 2 | XS | low | | fixed (batch 2): says only Level III NVW is in the chain and RadarViewModel handles the fallback; where that fallback lives stays parked (part 4b) |
| P02-03 | `SettingsWindow.xaml.cs:395-417`, `SettingsWindow.xaml:315` | D. Dead code | `PersistSectionExpansion` is a guard plus five tombstone comments; it does nothing. `_sectionsPersisted` only feeds it. The XAML says the pages are x:Name'd "so PersistSectionExpansion can key" them. `Persist` itself is still used by the Dev tab. | Delete the method, its call, the flag and the XAML comment. Keep `Persist` and say it is the Dev tab's. | 3 | XS | low | | fixed (batch 2): method, call, flag and XAML comment deleted; `Persist` kept, its comment says only the Dev tab has expanders |
| P02-04 | `MainWindow.xaml.cs:728, 778` | D. Dead code | `_stormCellService` is assigned in the constructor and never read. | Remove the field and the constructor parameter (DI builds MainWindow, so the compiler and a run check it). | 3 | XS | low | | fixed (batch 2): field and constructor parameter removed |
| P02-05 | `AtlasWindow.xaml.cs:105` | D. Dead code | `VisibleWhenBoth` has no users. The other helpers are all used. | Delete it. | 3 | XS | low | | fixed (batch 2): deleted |
| P02-06 | `MainWindow.xaml.cs:13-21` | D. Dead code | Usings with nothing to use them: Windows.Storage.Pickers (its own comment says the picker went), System.IO, System.Globalization, System.ComponentModel, System.Threading.Tasks, Windows.UI.ViewManagement, maybe Windows.Foundation. | Remove them; the build confirms each one. | 3 | XS | low | | fixed (batch 2): the unused usings removed; the build confirms |
| P02-07 | `MainWindow.xaml.cs:262-263, 441, 445, 721-722, 767-768, 868, 879-880` | J. Comments | Stale: "the bar keys' rule" (bar keys deleted in P01); ConsoleVisibility called "the floating console" and RailVisibility "named for the old rail"; "NativeMap*.cs partials" turn cache URLs into paths (they don't); "this window is just the composition ROOT" (App is); "the dev map-engine switch's hand-over" (no switch now); "the map tools are the left rail" (a tab now). | Rewrite each to what is true now. | 2 | S | low | | fixed (batch 2): each rewritten to what is true now |
| P02-08 | `MainWindow.xaml.cs:38-40, 394-400, 408-410, 468-475, 686-692, 704-705, 893-894, 925-926, 951-952` | J. Comments | History and tombstone comments (what used to be there, a debugging story at 468-475) instead of why the code is as it is. | Delete them, keeping one line where it stops a mistake coming back. | 3 | S | low | | fixed (batch 2): deleted |
| P02-09 | `MainWindow.NativeMap.cs` header + `:155-157`; `MainWindow.FullScreen.cs:17-26, 370` | J. Comments | WebView history ("the page's 'mapReady' message used to fire", the WebView eating events, the old hostKey) and one stale line ("the native host while the WebView is hidden"). | Cut to the current reason. | 3 | XS | low | | fixed (batch 2): NativeMap.cs header is now `THE MAP: NativeMaps`; FullScreen.cs comments cut to the current reason |
| P02-10 | `MainWindow.xaml:76, 577, 635` | J. Comments | "floating console" (76), "states.js" (577), and the panes called "480 wide" (635) when TemporalPaneWidth is 388. | Correct all three. | 2 | XS | low | | fixed (batch 2) |
| P02-11 | `MainWindow.xaml:32-54, 166-171, 327-329` | J. Comments | Long history paragraphs. 327-329 also records that `MapViewModel.IsMenuBarVisible` is persisted but unbound (that property is parked, part 4b). | Shorten to the current reason. | 3 | S | low | | fixed (batch 2): shortened; the IsMenuBarVisible note left with its parked item (part 4b) |
| P02-12 | `MainWindow.NativeMap.cs:80-93`, `MainWindow.Theme.cs:45` | C. DRY | `if (NativeMapHost.View is {} view) view.MapStyle = ComposeNativeStyle();` is written 3 times, plus a near copy in Theme.cs. | One `RefreshNativeStyle()` helper. | 3 | XS | low | | fixed (batch 2): `RefreshNativeStyle()` in NativeMap.cs, used by the 3 hooks and Theme.cs |
| P02-13 | `MainWindow.xaml.cs:60-61, 112-113, 354-355` | C. DRY | The leftPane / rightPane width expressions are repeated in LayoutRadarStrip, LayoutMapEdges and PlacePaneHeaders. | One helper returning both edges. | 3 | XS | low | | fixed (batch 2): `ShownLeftPaneWidth` / `ShownRightPaneWidth` in MainWindow.Layout.cs |
| P02-14 | `MainWindow.xaml.cs:160, 388-389` | C. DRY / magic numbers | The fallback `388` copies Styles.xaml `TemporalPaneWidth` by hand; a bare `12` at 388-389. | Read the resource once; name the 12. | 3 | XS | low | | fixed (batch 2): the fallback reads the `TemporalPaneWidth` resource; the 12 is `CompareLabelInset` |
| P02-15 | `MainWindow.xaml.cs` (1,024 lines, constructor about 260) | H. Size | Too big to hold in your head. Layout maths and caption/notch regions are separate jobs. | Move-only split: `MainWindow.Layout.cs` (LayoutRadarStrip, LayoutMapEdges, PlacePaneHeaders, x:Bind helpers) and `MainWindow.Caption.cs` (caption band, notch regions, SameRegions). Split the constructor into named Init methods (layout hooks, panel windows, background loops). | 3 | M | low | | fixed (batch 2): move-only split. MainWindow.xaml.cs 1,024 -> 460 lines, plus MainWindow.Layout.cs (372) and MainWindow.Caption.cs (241). The constructor calls InitLayoutHooks, InitCaption, InitFullScreen, InitNativeMap, RegisterPanelWindows, InitLaunchTiming, FollowPresenterState, StartBackgroundRefresh in the old order; the Closed handler is OnMainWindowClosed |
| P02-16 | `MainWindow.xaml.cs:709` `OnSweepReportRequested`, `AtlasWindow.xaml.cs:229` `OnClearUsageClick` | F. Async | async void handlers with no catch: if the dialog or the clear throws, the app ends. | Catch, `CrashLog.Write`, carry on (P01-17's pattern). | 2 | XS | low | needs-F5 | fixed (batch 2): both catch and `CrashLog.Write`; F5 looked good |
| P02-17 | `MainWindow.NativeMap.cs:98, 146` | E. Placement / magic numbers | The `_mapFileRead` field is declared mid-file; the CONUS fallback view `-95.5, 37, 4` is bare numbers. | Move the field up with the others; name the fallback view. | 3 | XS | low | | fixed (batch 2): field moved up; `FallbackLongitude` / `FallbackLatitude` / `FallbackZoom` |
| P02-18 | `MainWindow.FullScreen.cs:221` | C. DRY | News up a `UISettings` while Theme.cs already holds `_uiSettings`. | Use the existing one. | 3 | XS | low | | fixed (batch 2): uses `_uiSettings` |
| P02-19 | `MainWindow.xaml:74, 81` | K. XAML | Leftover `Grid.Row="0" Grid.RowSpan="2"` on a one-row grid (the comment admits it); a colour literal `#FF0A0A0A` on RootGrid. | Remove the leftovers. For the colour: a theme resource, or an on-purpose note if it must stay fixed under the backdrop. DevJohn to say which. | 3 | XS | low | | colour fixed (batch 1, DevJohn: "change it to the appropriate theme color"): #0A0A0A was the map theme's ground, so RootGrid now binds `MainWindow.GroundBrush(ViewModel.SelectedTheme.GroundColor)`, the colour NativeMapHost and the splash use. Same colour on today's themes. The leftover Grid.Row attributes wait for the pick; batch 2 removed the leftover `Grid.Row` / `Grid.RowSpan` |
| P02-20 | `SettingsWindow.xaml:26-30, 50, 217-218, 256-295` | J. Comments / K. XAML | Stale: "Appearance + Storage so far; the rest still use SettingsExpander" (every page is plates now; only Dev uses expanders). History (50). Two bullets that start with ", " (217-218), left from P01's glyph clean-up. The slot block is mis-indented. | Rewrite the stale line, drop the history, fix the bullets and indent. | 2 | XS | low | | fixed (batch 2) |
| P02-21 | `SettingsWindow.xaml.cs:19, 251, 292, 424, 452-465, 480, 523` | J. Comments / formatting | History (19); fully qualified System.Linq / System.Collections.Generic although the usings exist; the glyph list names retired pages and "was the MAP bar key"; a `—` escape in a comment; a closing brace on the same line as a statement. | Clean all of these. | 3 | XS | low | | fixed (batch 2): the glyph list rewritten for today's 8 pages (Dev confirmed as E912) |
| P02-22 | `AtlasWindow.xaml.cs` (AgeBrush, NwsLevelBrush, HoleBrush, StatusBrush) | C. DRY | The same 4 data colours (3FB950, D29922, F85149, 6E7681) are spelled out about 4 times, and two helpers build brushes inline instead of using `Literal`. | Named static brushes, used everywhere. Same colours. | 3 | S | low | | fixed (batch 2): four named `Color` values (DataGreen / DataAmber / DataRed / DataGrey) and a `DataBrush` helper; each call still makes its own brush (shared static brushes were not used: a brush belongs to one thread, and the Atlas is its own OS window). StatusBrush goes through its converter, so it had no copy |
| P02-23 | `AtlasWindow.xaml:41-42, 112-114, 144-145, 498, 549, 732-741` | J. Comments / K. XAML | The header says the scan-pattern bar is "a star-column Grid built in code-behind"; it is declared in XAML now. "Load on map" (the button reads "On map"). A redundant inner Grid under the root. "radar-sites.js CLASS_GLYPH" (gone). The YOUR USE comment sits above NWS STATUS. A trailing space. | Correct the header, move the YOUR USE comment, drop the extra Grid, point the glyph note at the map key's native source. | 2 | S | low | | fixed (batch 2): header and Load-button wording corrected, the YOUR USE comment moved onto its plate, the inner Grid removed (its children moved up, indentation only), the glyph note points at the map key, the trailing space gone |
| P02-24 | `AtlasWindow.xaml.cs:47-48, 85`, `AtlasWindow.xaml:950`, `MesoDiscussionWindow.xaml:148`, `OutlookDiscussionWindow.xaml:233` | J. Comments | "unverified codepoint" / "NOT verified on screen" notes on 4 icons. | DevJohn glances at the icons on F5; then the notes go (or the wrong glyph is fixed). | 3 | XS | low | needs-F5 | fixed (batch 1): DevJohn, "They look fine"; the 5 notes removed. The SettingsWindow glyph list's notes stay with P02-21 |
| P02-25 | `AtlasWindow.xaml.cs:54, 251`, `OutlookDiscussionWindow.xaml:57-58, 116` | formatting | Double blank lines; a mis-indented template. | Fix. | 3 | XS | low | | fixed (batch 2) |
| P02-26 | `App.xaml.cs:16-20`, `App.xaml:12, 14` | J. Comments | A history story ("used to live in MainWindow's constructor"); template placeholder comments ("Other merged dictionaries here"). | Delete. | 3 | XS | low | | fixed (batch 2): deleted |
| P02-27 | `MainWindow.xaml.cs` `ConsoleVisibility`, `RailVisibility` | E. Names | The names describe things that are gone: ConsoleVisibility drives the radar strip, RailVisibility the map-tools tab. | Rename to `RadarStripVisibility` and `MapToolsTabVisibility` (and their x:Bind uses). | 3 | XS | low | rename | fixed (batch 1, DevJohn: "Agreed"): both renamed, their x:Bind uses and CLAUDE.md updated, the two stale comments on them rewritten |
| P02-28 | `MainWindow.xaml.cs:788-792` | B. Separation | `RadarDiagnostics.Init` runs in the window's constructor rather than in App's start-up. | Recommend leaving it: it needs the window's dispatcher. Note only. | 3 | - | - | | note only: left as is (it needs the window's dispatcher) |
| P02-29 | `MainWindow.xaml` 4 PaneHeader blocks | C. DRY | Near-identical blocks. | Keep on purpose: each binds its own pane index into its own cell, which a template can't do. Add to on-purpose.md. | 3 | XS | low | | on purpose (added to on-purpose.md) |

### 4b. Parked for other slices (not fixed in P02)
| ID | Where | What | Goes to |
| --- | --- | --- | --- |
| P02-30 | `Vis`/`Hidden`/`HasText`/`VisibleWhen`... in Atlas, Meso, Outlook, MainWindow | The same x:Bind visibility helpers written 4 times. One shared static class would serve all. | Converters slice (or a cross-slice pass) |
| - | `Anvil.Core/ViewModels/Map/MapViewModel.cs:767` `IsMenuBarVisible` | Persisted, but nothing binds it. | Core ViewModels/Map slice |
| - | `RadarViewModel.cs:1893-1899` (fence), `BunkersStormMotion.cs:27` | Same WebView VAD story as P02-02; where the Level II fallback lives now. | Radar engine V2 work (fence) |
| - | `Controls/Primitives/MapControlsStripNetworkPicker.xaml:18` | "radar-sites.js CLASS_GLYPH", the same stale pointer as P02-23. | Controls/Primitives slice |

## 5. Decisions
- 2026-12-10, before batch 1:
  - P02-19: "Yes change it to the appropriate theme color."
  - P02-24: "They look fine"
  - P02-27: "Agreed" (both renames).
- 2026-12-10, after batch 1's F5: "F5 run looks good. ... I choose all remaining". Every remaining finding is in batch 2.
- No other renames or behaviour changes. The method names that P02-15's split adds are new, not renames.

## 6. Batches
### Batch 1 - DevJohn's three decisions
- IDs: P02-19 (colour), P02-24, P02-27
- Files: MainWindow.xaml(.cs), AtlasWindow.xaml(.cs), MesoDiscussionWindow.xaml, OutlookDiscussionWindow.xaml, CLAUDE.md
- What changed:
  - RootGrid binds the theme's ground colour.
  - Two helpers renamed.
  - The five "not verified" icon notes removed.
- Build: ok 0/0, Tests: 1545/1546 (the known NOAA network test)
- Commit message title: P02 batch 1: theme ground for the main window, two clearer names, icon notes removed (committed
  f9d8cff)

### Batch 2 - all remaining findings
- IDs: P02-01 to P02-18, P02-19 (leftover attributes), P02-20 to P02-23, P02-25, P02-26, P02-29
- Files:
  - App.xaml(.cs)
  - MainWindow.xaml(.cs), MainWindow.FullScreen.cs, MainWindow.NativeMap.cs, MainWindow.Theme.cs
  - new MainWindow.Layout.cs and MainWindow.Caption.cs
  - SettingsWindow.xaml(.cs), AtlasWindow.xaml(.cs), OutlookDiscussionWindow.xaml
  - on-purpose.md
- What changed:
  - MainWindow.xaml.cs split, move-only, into Layout and Caption partials, with named Init methods in the constructor.
  - Dead code and stale or history comments removed.
  - One helper each for the native style refresh, the pane edges and the Atlas data colours.
  - Two async void handlers log instead of crashing.
  - Indentation and XAML tidied.
- Build: ok 0/0, Tests: Anvil 1546/1546 (the NOAA test passed this run), NativeMaps 433/440, 7 skipped
- Commit message title: P02 batch 2: split MainWindow, clear dead code and stale comments in the main and panel windows

## 7. Verification
- Build warnings in slice: 0 -> 0. The 3 test-project warnings (AppearanceSettingsTests.cs:34 CS8602,
  NoPumpLockTests.cs:64 CA1416, :72 xUnit1031) were already there; they are in untouched test files and show only
  when the test project recompiles.
- Tests: Anvil 1546/1546, NativeMaps 433/440 (7 skipped), new tests: none
- F5 / Ctrl+F5 checks:

| Check | What should happen | Result (DevJohn) |
| --- | --- | --- |
| Batch 1: F5, theme ground, tools tab, radar strip, the four icons | Same as before; icons look right | "F5 run looks good" |
| Batch 2: F5, start-up and layout (P02-15) | Map, radar strip, map-tools tab and pane headers in the same places as before; open and close the side panes | "F5 looks good" |
| Batch 2: caption (P02-15) | Drag the window by its caption band; minimise, maximise / restore, close all work | "F5 looks good" |
| Batch 2: full screen (P02-18) | Enter and leave full screen; animations as before | "F5 looks good" |
| Batch 2: theme switch (P02-12) | Switching theme restyles the map at once | "F5 looks good" |
| Batch 2: Settings (P02-03, 20, 21) | Every page opens; Dev's expanders open and close; the header and rail look the same | "F5 looks good" |
| Batch 2: Atlas (P02-16, 22, 23) | Rows, status and age colours as before; Your use > Clear... asks first | "F5 looks good" |
| Batch 2: Outlook discussion (P02-25) | Risk cards look the same | "F5 looks good" |

## 8. After numbers
| Check | Count | Notes |
| --- | --- | --- |
| Build warnings in slice | 0 | no change |
| Files > 600 lines / methods > 60 lines | 2 / 1 | was 3 / 1. MainWindow.xaml.cs is 460 lines now (Layout.cs 372, Caption.cs 241). The constructor is about 107 lines, down from about 260: 17 injected parameters, their field assignments and comments, then a list of named Init calls. Not worth splitting further. The 2 big files left are XAML: MainWindow.xaml (727) and AtlasWindow.xaml (1,198), declared UI |
| async void / .Result / un-awaited | 3 / 0 / 0 | all 3 now catch and log |
| Empty or silent catches | 0 | |
| UI built in code | 0 | |
| Hard-coded colours / sizes | data colours only | the XAML literal is gone; each Atlas data colour is named once |
| TODO / HACK / commented-out code | 0 / 0 / 0 | |
| Comment lines with glyphs | 0 | was 0 plus one escape |
| Diagrams in comments | 0 | |
| Dead code (zero references) | 0 | was 4 |
| Unhooked event subscriptions | 0 leaks | |
| Near-duplicate blocks | 2 | P02-30 parked, P02-29 on purpose |

## 9. Left over
- Deferred: the 4 parked items in part 4b (P02-30, IsMenuBarVisible, the Level II VAD fallback behind the radar
  fence, the network picker's stale pointer).
- Bugs found: none.
- CLAUDE.md lines changed: the two renamed helpers (batch 1).
- on-purpose.md:
  - added the PaneHeader blocks line (P02-29)
  - removed the stale "scan-pattern bar's star Grid rebuilt in code-behind" line, since nothing builds it in code now

## 10. Lessons for the procedure
- A "built in code" line in on-purpose.md can outlive the code. The sweep should re-check those lines against a grep
  for UI built in code, and drop the ones that no longer match. Not applied to SKILL.md yet; DevJohn to say.
- Shared static brushes look like the obvious DRY fix for data colours, but a WinUI brush belongs to one thread, and
  each panel is its own OS window. Name the colours, not the brushes.
