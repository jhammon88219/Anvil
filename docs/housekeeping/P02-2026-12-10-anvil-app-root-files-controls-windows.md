# Housekeeping pass P02 - Anvil.App root files + Controls/Windows

## 1. Summary
Date(s): 2026-12-10, procedure version: 2026-12-10
Status: batch 1 done (P02-19 colour, P02-24, P02-27: DevJohn's three decisions); build clean, F5 pending.
Waiting for DevJohn to pick the other IDs.
- 29 findings in the slice, plus 5 items parked for other slices (part 4b).
- Two findings may need a short F5 look: P02-16 (error handling) and P02-24 (icon codepoints).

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
| P02-01 | `MainWindow.xaml:173-181` | J. Comments | The pane-rect comment says the rects are "EXACTLY the WebView's rect", points at "map.js paneRects()" and says "WebView boundary: change both". There is no WebView or map.js now, so the "change both" rule sends a reader looking for a file that is gone. | Say what the rects line up with now (the native map host) and drop the JS rule. | 2 | XS | low | | |
| P02-02 | `App.xaml.cs:177-179` | J. Comments | Says our Level II VAD is the storm-motion fallback and "lives in the WebView". There is no WebView, and no C# Level II VAD provider is registered or found. | Say what is true: only Level III NVW is in the chain. Where (or whether) a Level II fallback exists now is a radar question, parked (part 4b). | 2 | XS | low | | |
| P02-03 | `SettingsWindow.xaml.cs:395-417`, `SettingsWindow.xaml:315` | D. Dead code | `PersistSectionExpansion` is a guard plus five tombstone comments; it does nothing. `_sectionsPersisted` only feeds it. The XAML says the pages are x:Name'd "so PersistSectionExpansion can key" them. `Persist` itself is still used by the Dev tab. | Delete the method, its call, the flag and the XAML comment. Keep `Persist` and say it is the Dev tab's. | 3 | XS | low | | |
| P02-04 | `MainWindow.xaml.cs:728, 778` | D. Dead code | `_stormCellService` is assigned in the constructor and never read. | Remove the field and the constructor parameter (DI builds MainWindow, so the compiler and a run check it). | 3 | XS | low | | |
| P02-05 | `AtlasWindow.xaml.cs:105` | D. Dead code | `VisibleWhenBoth` has no users. The other helpers are all used. | Delete it. | 3 | XS | low | | |
| P02-06 | `MainWindow.xaml.cs:13-21` | D. Dead code | Usings with nothing to use them: Windows.Storage.Pickers (its own comment says the picker went), System.IO, System.Globalization, System.ComponentModel, System.Threading.Tasks, Windows.UI.ViewManagement, maybe Windows.Foundation. | Remove them; the build confirms each one. | 3 | XS | low | | |
| P02-07 | `MainWindow.xaml.cs:262-263, 441, 445, 721-722, 767-768, 868, 879-880` | J. Comments | Stale: "the bar keys' rule" (bar keys deleted in P01); ConsoleVisibility called "the floating console" and RailVisibility "named for the old rail"; "NativeMap*.cs partials" turn cache URLs into paths (they don't); "this window is just the composition ROOT" (App is); "the dev map-engine switch's hand-over" (no switch now); "the map tools are the left rail" (a tab now). | Rewrite each to what is true now. | 2 | S | low | | |
| P02-08 | `MainWindow.xaml.cs:38-40, 394-400, 408-410, 468-475, 686-692, 704-705, 893-894, 925-926, 951-952` | J. Comments | History and tombstone comments (what used to be there, a debugging story at 468-475) instead of why the code is as it is. | Delete them, keeping one line where it stops a mistake coming back. | 3 | S | low | | |
| P02-09 | `MainWindow.NativeMap.cs` header + `:155-157`; `MainWindow.FullScreen.cs:17-26, 370` | J. Comments | WebView history ("the page's 'mapReady' message used to fire", the WebView eating events, the old hostKey) and one stale line ("the native host while the WebView is hidden"). | Cut to the current reason. | 3 | XS | low | | |
| P02-10 | `MainWindow.xaml:76, 577, 635` | J. Comments | "floating console" (76), "states.js" (577), and the panes called "480 wide" (635) when TemporalPaneWidth is 388. | Correct all three. | 2 | XS | low | | |
| P02-11 | `MainWindow.xaml:32-54, 166-171, 327-329` | J. Comments | Long history paragraphs. 327-329 also records that `MapViewModel.IsMenuBarVisible` is persisted but unbound (that property is parked, part 4b). | Shorten to the current reason. | 3 | S | low | | |
| P02-12 | `MainWindow.NativeMap.cs:80-93`, `MainWindow.Theme.cs:45` | C. DRY | `if (NativeMapHost.View is {} view) view.MapStyle = ComposeNativeStyle();` is written 3 times, plus a near copy in Theme.cs. | One `RefreshNativeStyle()` helper. | 3 | XS | low | | |
| P02-13 | `MainWindow.xaml.cs:60-61, 112-113, 354-355` | C. DRY | The leftPane / rightPane width expressions are repeated in LayoutRadarStrip, LayoutMapEdges and PlacePaneHeaders. | One helper returning both edges. | 3 | XS | low | | |
| P02-14 | `MainWindow.xaml.cs:160, 388-389` | C. DRY / magic numbers | The fallback `388` copies Styles.xaml `TemporalPaneWidth` by hand; a bare `12` at 388-389. | Read the resource once; name the 12. | 3 | XS | low | | |
| P02-15 | `MainWindow.xaml.cs` (1,024 lines, constructor about 260) | H. Size | Too big to hold in your head. Layout maths and caption/notch regions are separate jobs. | Move-only split: `MainWindow.Layout.cs` (LayoutRadarStrip, LayoutMapEdges, PlacePaneHeaders, x:Bind helpers) and `MainWindow.Caption.cs` (caption band, notch regions, SameRegions). Split the constructor into named Init methods (layout hooks, panel windows, background loops). | 3 | M | low | | |
| P02-16 | `MainWindow.xaml.cs:709` `OnSweepReportRequested`, `AtlasWindow.xaml.cs:229` `OnClearUsageClick` | F. Async | async void handlers with no catch: if the dialog or the clear throws, the app ends. | Catch, `CrashLog.Write`, carry on (P01-17's pattern). | 2 | XS | low | needs-F5 | |
| P02-17 | `MainWindow.NativeMap.cs:98, 146` | E. Placement / magic numbers | The `_mapFileRead` field is declared mid-file; the CONUS fallback view `-95.5, 37, 4` is bare numbers. | Move the field up with the others; name the fallback view. | 3 | XS | low | | |
| P02-18 | `MainWindow.FullScreen.cs:221` | C. DRY | News up a `UISettings` while Theme.cs already holds `_uiSettings`. | Use the existing one. | 3 | XS | low | | |
| P02-19 | `MainWindow.xaml:74, 81` | K. XAML | Leftover `Grid.Row="0" Grid.RowSpan="2"` on a one-row grid (the comment admits it); a colour literal `#FF0A0A0A` on RootGrid. | Remove the leftovers. For the colour: a theme resource, or an on-purpose note if it must stay fixed under the backdrop. DevJohn to say which. | 3 | XS | low | | colour fixed (batch 1, DevJohn: "change it to the appropriate theme color"): #0A0A0A was the map theme's ground, so RootGrid now binds `MainWindow.GroundBrush(ViewModel.SelectedTheme.GroundColor)`, the colour NativeMapHost and the splash use. Same colour on today's themes. The leftover Grid.Row attributes wait for the pick |
| P02-20 | `SettingsWindow.xaml:26-30, 50, 217-218, 256-295` | J. Comments / K. XAML | Stale: "Appearance + Storage so far; the rest still use SettingsExpander" (every page is plates now; only Dev uses expanders). History (50). Two bullets that start with ", " (217-218), left from P01's glyph clean-up. The slot block is mis-indented. | Rewrite the stale line, drop the history, fix the bullets and indent. | 2 | XS | low | | |
| P02-21 | `SettingsWindow.xaml.cs:19, 251, 292, 424, 452-465, 480, 523` | J. Comments / formatting | History (19); fully qualified System.Linq / System.Collections.Generic although the usings exist; the glyph list names retired pages and "was the MAP bar key"; a `—` escape in a comment; a closing brace on the same line as a statement. | Clean all of these. | 3 | XS | low | | |
| P02-22 | `AtlasWindow.xaml.cs` (AgeBrush, NwsLevelBrush, HoleBrush, StatusBrush) | C. DRY | The same 4 data colours (3FB950, D29922, F85149, 6E7681) are spelled out about 4 times, and two helpers build brushes inline instead of using `Literal`. | Named static brushes, used everywhere. Same colours. | 3 | S | low | | |
| P02-23 | `AtlasWindow.xaml:41-42, 112-114, 144-145, 498, 549, 732-741` | J. Comments / K. XAML | The header says the scan-pattern bar is "a star-column Grid built in code-behind"; it is declared in XAML now. "Load on map" (the button reads "On map"). A redundant inner Grid under the root. "radar-sites.js CLASS_GLYPH" (gone). The YOUR USE comment sits above NWS STATUS. A trailing space. | Correct the header, move the YOUR USE comment, drop the extra Grid, point the glyph note at the map key's native source. | 2 | S | low | | |
| P02-24 | `AtlasWindow.xaml.cs:47-48, 85`, `AtlasWindow.xaml:950`, `MesoDiscussionWindow.xaml:148`, `OutlookDiscussionWindow.xaml:233` | J. Comments | "unverified codepoint" / "NOT verified on screen" notes on 4 icons. | DevJohn glances at the icons on F5; then the notes go (or the wrong glyph is fixed). | 3 | XS | low | needs-F5 | fixed (batch 1): DevJohn, "They look fine"; the 5 notes removed. The SettingsWindow glyph list's notes stay with P02-21 |
| P02-25 | `AtlasWindow.xaml.cs:54, 251`, `OutlookDiscussionWindow.xaml:57-58, 116` | formatting | Double blank lines; a mis-indented template. | Fix. | 3 | XS | low | | |
| P02-26 | `App.xaml.cs:16-20`, `App.xaml:12, 14` | J. Comments | A history story ("used to live in MainWindow's constructor"); template placeholder comments ("Other merged dictionaries here"). | Delete. | 3 | XS | low | | |
| P02-27 | `MainWindow.xaml.cs` `ConsoleVisibility`, `RailVisibility` | E. Names | The names describe things that are gone: ConsoleVisibility drives the radar strip, RailVisibility the map-tools tab. | Rename to `RadarStripVisibility` and `MapToolsTabVisibility` (and their x:Bind uses). | 3 | XS | low | rename | fixed (batch 1, DevJohn: "Agreed"): both renamed, their x:Bind uses and CLAUDE.md updated, the two stale comments on them rewritten |
| P02-28 | `MainWindow.xaml.cs:788-792` | B. Separation | `RadarDiagnostics.Init` runs in the window's constructor rather than in App's start-up. | Recommend leaving it: it needs the window's dispatcher. Note only. | 3 | - | - | | |
| P02-29 | `MainWindow.xaml` 4 PaneHeader blocks | C. DRY | Near-identical blocks. | Keep on purpose: each binds its own pane index into its own cell, which a template can't do. Add to on-purpose.md. | 3 | XS | low | | |

### 4b. Parked for other slices (not fixed in P02)
| ID | Where | What | Goes to |
| --- | --- | --- | --- |
| P02-30 | `Vis`/`Hidden`/`HasText`/`VisibleWhen`... in Atlas, Meso, Outlook, MainWindow | The same x:Bind visibility helpers written 4 times. One shared static class would serve all. | Converters slice (or a cross-slice pass) |
| - | `Anvil.Core/ViewModels/Map/MapViewModel.cs:767` `IsMenuBarVisible` | Persisted, but nothing binds it. | Core ViewModels/Map slice |
| - | `RadarViewModel.cs:1893-1899` (fence), `BunkersStormMotion.cs:27` | Same WebView VAD story as P02-02; where the Level II fallback lives now. | Radar engine V2 work (fence) |
| - | `Controls/Primitives/MapControlsStripNetworkPicker.xaml:18` | "radar-sites.js CLASS_GLYPH", the same stale pointer as P02-23. | Controls/Primitives slice |
