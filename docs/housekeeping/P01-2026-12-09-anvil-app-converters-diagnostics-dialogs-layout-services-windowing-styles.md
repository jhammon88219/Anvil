# Housekeeping pass P01 - Anvil.App shared folders + Styles.xaml

## 1. Summary
Date(s): 2026-12-09 to 2026-12-10, procedure version: 2026-12-09
Status: closed. Fixes verified by build, tests and DevJohn's F5 (2026-12-10).
- 25 findings: 21 fixed, 3 on purpose, 1 deferred.
- P01-22 is deferred to a cross-slice pass.
- The one behaviour change: failures that used to vanish are now logged (P01-16, P01-17).
- P01-17 also stops a possible crash: if switching to the online map throws, the dialog now stays open instead of
  the app closing.

## 2. Scope
- Slice: two map slices taken together (DevJohn: "Yes, slices 9 + 2").
  - Slice 9: `Anvil.App/Converters` + `Anvil.App/Diagnostics` + `Anvil.App/Dialogs` + `Anvil.App/Layout` +
    `Anvil.App/Services` + `Anvil.App/Windowing`
  - Slice 2: `Anvil.App/Controls (root files)` = `Anvil.App/Controls/Styles.xaml`
- Size: 35 files, 4,843 lines (slice 9: 34 files, 3,256 lines; Styles.xaml 1,587 lines)
- New or changed since this slice's last pass: first pass
- Baseline (pre-flight, clean tree at 2ed883c):
  - Build: 0 errors, 4 warnings repo-wide (MSB3026 file lock, plus CA1416, CS8602 and xUnit1031 in the test
    projects), 0 warnings in the slice
  - Anvil.Tests: 1539/1540 passed
  - NativeMaps.Tests: 433/440 passed, 7 skipped
  - Already failing: `SpcRiskCatalogTests.EmbeddedCatalog_StillMatchesNoaasPublishedSymbology` (network, NOAA 502).
    It passed on the later run.
- Fence files in the slice (read-only): none
- Left out on purpose and why: none. No generated or archived files in these folders.
- Also done in this pass, before the slice sweep (DevJohn: "lets get them all in one go for the first official pass"):
  - The repo-wide comment cleanup (glyphs and diagrams).
  - The fence part of that cleanup, approved with "Yes, lets clean the fence".
  - See part 6, batches 0a and 0b.

## 3. Before numbers (the sweep, section 2)
| Check | Count | Notes |
| --- | --- | --- |
| Build warnings in slice | 0 | |
| Files > 600 lines / methods > 60 lines | 1 / 2 | Styles.xaml (1,587, a resource dictionary). `UiThreadProbe.EmitWindow` (73), `WindowManager.OpenWindow` (61) |
| async void / .Result / un-awaited | 0 / 0 / 0 | The 4 `async void` methods are all event handlers. One can throw past its handler: P01-17 |
| Empty or silent catches | 0 empty, 11 catch-alls | 9 of the 11 log nothing (all commented). P01-16 |
| UI built in code | 0 | `WindowManager` news a `Window`: a hosting shell, allowed |
| Hard-coded colours / sizes | 105 lines | All are theme dictionaries in Styles.xaml or the dialog, or documented DATA colours (converters). No finding |
| TODO / HACK / commented-out code | 4 / 0 / 0 | The 4 TODOs are the "MONITOR MODE (multi: TODO)" seam markers. P01-15 |
| Comment lines with glyphs | 0 | |
| Diagrams in comments | 1 + 8 tables | One drawn timeline (UiThreadProbe) that the repo-wide scan missed, plus 8 column-aligned tables. P01-05 |
| Dead code (zero references) | 7 | `ColorUtil.Solid`, 2 bar-key sizes, 4 type-scale styles. P01-03, P01-04, P01-08 |
| Unhooked event subscriptions | 0 leaks | 5 never unhooked, all with the same lifetime as their source (app, or the dialog's own draft) |
| Near-duplicate blocks | 2 | AM/PM time runs x6 (P01-09). The NavRail twin templates are kept apart on purpose (P01-21) |

## 4. Findings
| ID | Where | Category | What is wrong | Proposed fix | Sev | Effort | Risk | Tags | Outcome |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| P01-01 | `Dialogs/PastCastTimeframeDialog.xaml.cs:66-102` | B. MVVM | `ShowAsync` decides what Load means: it presets the draft from the map, checks "already on the map", and calls `LoadReportsOnly`. That is app logic in code-behind, and untestable, because Anvil.Tests can't reference Anvil.App. | Move the preset and outcome logic into Core (beside `PastCastTimeframeDraft`) and give it tests. The dialog only shows and returns. | 2 | M | med | | fixed (batch 2): `PastCastTimeframeDraft.ForMap` + `LoadInto` in Core, 6 tests in PastCastTimeframeLoadTests |
| P01-02 | `Controls/Styles.xaml:679-683` | J. Comments | The BarKeyToggleStyle comment says glyph and name are sized "via Layout/BarKeyMetrics". Section 2 of the same file says that class is gone. | Rewrite to what is true now. | 2 | XS | low | | fixed (batch 1) |
| P01-03 | `Controls/Styles.xaml:471-553` | J. Comments / D. Dead code | The SIZES section and the BarChromeButtonStyle comment describe two bar clusters that moved to the top menu bar (2026-11-03). `BarKeyGlyphSize` and `BarKeyNameSize` have no users. | Delete the two unused sizes. Cut the comments down to what the keys are now. | 2 | S | low | | fixed (batch 1); the rest of the chain is unused too, see P01-24 |
| P01-04 | `Controls/Styles.xaml:258-279` | D. Dead code | Four type-scale styles have no users: `PageTitleTextStyle`, `TitleTextStyle`, `SubtitleTextStyle`, `BodyLargeStrongTextStyle`. The other roles use the SIZE keys. | Either keep them as the complete scale (on purpose, added to on-purpose.md) or delete them. Keeping is recommended: the scale is a designed set. | 3 | XS | low | | on purpose (added to on-purpose.md, and said in the type-scale comment) |
| P01-05 | Styles.xaml 6-15, 42-45, 222-229, 373-379, 400-406. `PastCastTimeframeDialog.xaml:62-70`. `WindowManager.cs:57-62`. `UiThreadProbe.cs:16-37` | J. Comments | Comments laid out as column-aligned tables that only read in a monospace font. UiThreadProbe's `<code>` block also draws a tick timeline, which is a diagram the repo-wide scan missed. | Rewrite as plain sentences or `-` bullets. Improve the scan to catch a timeline drawn with dashes between words. | 3 | S | low | | fixed (batch 1), all ten places |
| P01-06 | `RampToBrushConverter.cs:9`, `SiteAvailabilityToBrushConverter.cs:15`, `SiteNetworkToBrushConverter.cs:15` | J. Comments | Stale WebView references: "pushed from the WebView's radar-ramps.js", "the same literals as radar-sites.js". The page JS is archived. The same wording appears in Core (`RadarRampInfo`, `RadarOption`, `RadarViewModel`) and in `ProductColorRamp`. | Point at the native code that now owns these colours and ramps. The Core and Controls copies are deferred to those slices. | 3 | S | low | | fixed (batch 1) in the slice; the ramp now names Core's RadarRamps. The site-colour comments claimed the map uses the same literals, which is no longer true, so the claim was removed. Core and Controls copies deferred to their slices |
| P01-07 | `Diagnostics/LaunchTiming.cs:10-14` | J. Comments | The example launch line names marks that no longer exist: browser, navigate, page. The marks today are app, launched, main window, map view and map-ready. | Update the example. | 3 | XS | low | | fixed (batch 1) |
| P01-08 | `Converters/ColorUtil.cs:9-14, 39-41` | D. Dead code | `ColorUtil.Solid` has no users. The summary still names "the deleted Pipeline Console's cell converter". | Delete `Solid` and the history clause. | 3 | XS | low | | fixed (batch 1) |
| P01-09 | `PastCastTimeframeDialog.xaml:127, 132, 142, 389, 395, 510` | C. DRY | The AM/PM time (Time, then AmText in amber, then PmText in lavender) is spelled out six times. | Share the four that stand alone (the two strip chips and the two combo templates) through the existing `PastCastTimeframeDialogStartTime` template, used as a ContentTemplate. The readout's inline copy stays, since a Run sequence can't host a template. No visual change. | 3 | S | low | | fixed (batch 2): the two strip time labels and the hour labels present the clock through the Start template; 3 of 6 inline copies remain (the Start list's own template, the End list and the readout, which add runs) |
| P01-10 | `PastCastTimeframeDialog.xaml.cs:23-24` | C. DRY | `ChipWidth = 96` is "kept equal by hand" to the XAML resource `PastCastTimeframeDialogChipWidth`. | Read the resource once after InitializeComponent, and drop the constant. | 3 | XS | low | | fixed (batch 2) |
| P01-11 | `PastCastTimeframeDialog.xaml.cs:48-51` | G. Logging | A dated debug trace ("Logged (2026-12-08)") calls static `Serilog.Log` from code-behind, not `ILogger<T>`. | DevJohn to say whether the calendar trace is still needed. If yes, log from Core with ILogger. If no, remove it. | 3 | XS | low | changes behaviour (a log line) | fixed (batch 5): DevJohn, not needed; the trace and the draft's DayClicked event removed |
| P01-12 | `ClearSiteUsageDialog.xaml`, `ConfirmResetDialog.xaml`, `SweepReportDialog.xaml` | E. Names | `x:Name`s are not parent-first: `BodyText`, `AllSitesBox`, `SummaryText`, `ReportText`. The other dialogs follow the rule (`LeaveAnvilDialogName`...). | Rename to `ClearSiteUsageDialogBody`, `ClearSiteUsageDialogAllSites`, `ConfirmResetDialogBody`, `SweepReportDialogSummary`, `SweepReportDialogReport`. | 3 | XS | low | rename | fixed (batch 3) |
| P01-13 | `Diagnostics/*.cs`, `Windowing/*.cs` | E. Placement | These declare `namespace Anvil`, while every other App folder in the slice uses `Anvil.<Folder>` (Converters, Layout, Services, Dialogs). | Change to `Anvil.Diagnostics` and `Anvil.Windowing`, and add the usings at the call sites. The compiler checks it. | 3 | S | low | rename | fixed (batch 3): 6 files moved, 13 call sites given the using |
| P01-14 | `Windowing/WindowManager.cs:325` | J. Comments | "Important:Important:" is doubled, a slip from an earlier comment edit in this pass. | Fix the prefix. | 3 | XS | low | | fixed (batch 1); the same slip was in 16 more files repo-wide, 15 fixed, the fence one is P01-25 |
| P01-15 | `Windowing/WindowManager.cs:66-73, 191-197, 264-271, 392-402` | D. Speculative generality | `WindowAnchor` has one value, and the three MONITOR MODE branches all run Single's rule. Both are documented as seams for Multi. | Keep them on purpose, and add a line to on-purpose.md. | 3 | XS | low | | on purpose (added to on-purpose.md) |
| P01-16 | `CredentialStore.cs:23, 36, 49`, `LocationService.cs:61, 98`, `ColorUtil.cs:28`, `SweepReportDialog.xaml.cs:46` | G. Errors | Catch-alls that log nothing. A vault, geolocation or save failure leaves no trace. ColorUtil catches everything where only FormatException can happen. | Narrow ColorUtil to FormatException. Log at Warning in CredentialStore and LocationService: the exception type and the resource name only, never the password. That needs an `ILogger` in their constructors. | 3 | S | med | | fixed (batch 3): ColorUtil narrowed to FormatException; CredentialStore, LocationService, SweepReportDialog log the error type (never a password or a position) |
| P01-17 | `Dialogs/OnlineMapDialog.xaml.cs:28-39` | F. Async | `async void OnUseClick` has try/finally but no catch. If `UseOnlineMapAsync` throws, the exception escapes an async void method and ends the app. Not yet checked whether it can throw. | Check BasemapSetupViewModel. If it can throw, catch and log in the handler and keep the dialog open. | 2 | XS | low | | fixed (batch 2): catch, CrashLog.Write, dialog stays open |
| P01-18 | `Diagnostics/PartMeasureProbe.cs` + 7 call sites in Controls | D. Dead weight | Marked "DEV-ONLY ... Remove with the rest of the freeze-hunt timing" (2026-12-03). It still runs on every first layout of 7 controls. | DevJohn: is the pane-build hunt over? If yes, remove the probe and its calls. That crosses slices, but it is a small change. | 3 | S | low | | fixed (batch 5): DevJohn, the hunt is over; probe file and 8 call sites removed |
| P01-19 | `Controls/Styles.xaml:27-30, 481-495, 510-511, 659-661, 698-702, 1293-1296` | J. Comments | History stories (deleted styles, the removed BarKeyMetrics, the gone side-car sizes, the deleted SectionHeading) instead of why the code is as it is. | Delete them, or keep one line where the history stops a mistake from coming back ("don't re-introduce the measuring"). | 3 | S | low | | fixed (batch 1) |
| P01-20 | `Controls/Styles.xaml:22-25, 1322-1325, 1414-1417` | J. Comments | The NavRailTabStyle one-consumer exception is explained twice. `NavRailJoinedTabStyle`, also used only by TabStrip, isn't covered by it. | One explanation, in the header, naming both. | 3 | XS | low | | fixed (batch 1) |
| P01-21 | `Controls/Styles.xaml:1326-1490` | C. DRY | NavRailTabStyle and NavRailJoinedTabStyle are near-identical templates. A template can't be partly inherited, and the comment keeps them side by side on purpose. | Keep them on purpose, and add a line to on-purpose.md. | 3 | XS | low | | on purpose (added to on-purpose.md) |
| P01-22 | `MapFilesDialog.xaml.cs:43-45`, `PastCastTimeframeDialog.xaml.cs:106-108` | C. DRY | x:Bind helper one-liners (`Shown`, `Not`, `ShownWhen`, `HasText`) are re-spelled per dialog, and probably across Controls too. | Defer to a repo-wide look at a shared static x:Bind helper class (cross-slice). | 3 | M | low | | deferred (cross-slice: a shared x:Bind helper class, a pass of its own) |
| P01-23 | `WindowManager.cs:107-109`, `Styles.xaml:1569`, `EqualCellsPanel.cs:9-11` | D. Tidy | A fully qualified `Microsoft.Extensions.Logging.ILogger` despite the using. A whitespace-only line. A comment wrapped mid-sentence. | Tidy. | 3 | XS | low | | fixed (batch 1) |
| P01-24 | `Controls/Styles.xaml` bar-key chain, `MainWindow.xaml:48-52` | D. Dead code | Found while fixing P01-03: `BarChromeButtonStyle`, `BarIconButtonStyle`, `BarKeyToggleStyle` and `BarKeySide` have no users. Only comments name them, and the keys moved to the top menu bar on 2026-11-03. MainWindow's header says the chain still styles its keys and that BarKeySide "still pins" the bar's height. Neither is true. | DevJohn to say: delete the chain (about 140 lines) and fix MainWindow's comment, or keep it for a planned use. | 3 | S | low | | fixed (batch 4): DevJohn, "Yes, delete it" |
| P01-25 | `Anvil.Core/Services/Radar/Level2RadarService.cs:1196` | J. Comments | The "Important:Important:" slip (P01-14) is also in this fence file. | Fix the prefix: a comment-only change. | 3 | XS | low | FENCE | fixed (batch 5): fence OK from DevJohn, "Thats fine fix it" |

Outcome = fixed (batch n) | skipped (why) | deferred (to where) | on purpose (added to on-purpose.md).

Checked and clean (no finding):
- A. SoC: the layout panels are domain-free, the converters hold no app state, and I/O sits in Services.
- B: ViewModel is set before InitializeComponent in every dialog that binds one.
- F: `CrashLog` and `UiThreadProbe` keep the UI thread off locks (NoPumpLock).
- G: no secrets in the slice. `CredentialStore` never logs the password.
- H: `HexToBrushConverter` caches brushes, and the ramp brush is built per ramp change, not per frame.
- K: the slice is App-only, and Anvil.Tests can't reference App. P01-01 is the one piece worth moving to where it can be tested.

## 5. Decisions
- DevJohn: "All Sev 2 + 3". That covers every proposed fix, including the two renames (P01-12, P01-13).
- I read it as covering what each fix proposed, not the questions. P01-11 and P01-18 asked DevJohn something, so they
  wait for his answer.
- P01-24 and P01-25 came up while fixing, so they are new questions.

## 6. Batches
### Batch 0a - repo-wide comment cleanup (non-fence), done before the slice sweep
- IDs: none (procedure rule, DevJohn's "get them all in one go")
- Files: about 620 .cs / .xaml / .hlsl / .py files across the repo
- What changed: every non-ASCII glyph in a comment replaced (section 3 J of the procedure). Every drawn diagram
  rewritten as plain sentences or `-` bullets. `--` inside XML comments fixed (WMC9999).
- Build: ok (0 errors, 3 warnings, the test-project baseline ones), Tests: Anvil 1540/1540, NativeMaps 433/440 (7 skipped)
- F5: DevJohn, "everything seems fine"
### Batch 0b - fence comment cleanup (approved: "Yes, lets clean the fence")
- IDs: none
- Files: `Level2RadarService.cs`, `RadarCpuWork.cs`, `RadarViewModel.Presentation.cs`, `RadarViewModel.cs`
- What changed: comments only, same rules as 0a
- Build: ok, Tests: as 0a
- F5: not yet run since this batch
### Batch 1 - comments and dead code
- IDs: P01-02, 03, 05, 06, 07, 08, 14, 19, 20, 23
- Files:
  - Styles.xaml
  - UiThreadProbe.cs, LaunchTiming.cs
  - ColorUtil.cs, RampToBrushConverter.cs, SiteAvailabilityToBrushConverter.cs, SiteNetworkToBrushConverter.cs
  - WindowManager.cs, NativeWindowInterop.cs
  - EqualCellsPanel.cs
  - PastCastTimeframeDialog.xaml
  - Plus the "Important:Important:" fix in 15 files outside the slice (Controls/Primitives, Core ViewModels and
    Services, tools/make_radar_ramp_catalog.py)
- What changed:
  - Comments only, apart from removing `ColorUtil.Solid`, `BarKeyGlyphSize` and `BarKeyNameSize`.
  - ColorUtil's catch now catches FormatException only; that counts under P01-16.
### Batch 2 - the Timeframe and online-map dialogs
- IDs: P01-01, 09, 10, 17
- Files:
  - PastCastTimeframeDialog.xaml(.cs)
  - PastCastTimeframeDraft.cs (Core)
  - OnlineMapDialog.xaml.cs
  - new test file Anvil.Tests/PastCastTimeframeLoadTests.cs
- What changed:
  - The open and Load rules moved to Core, and the dialog only shows and returns.
  - `PastCastTimeframeLoad` moved to `Anvil.ViewModels`, and both callers already had that using.
  - The chip width is read from the XAML resource.
  - The clock text is shared through one template.
  - The online-map handler catches and logs any error.
### Batch 3 - names, namespaces, logging
- IDs: P01-12, 13, 16
- Files:
  - ClearSiteUsageDialog, ConfirmResetDialog, SweepReportDialog (xaml + cs)
  - the 6 Diagnostics and Windowing files plus 13 call sites
  - CredentialStore.cs, LocationService.cs
- What changed:
  - The x:Name renames.
  - The `Anvil.Diagnostics` and `Anvil.Windowing` namespaces.
  - An `ILogger<T>` in the two services (resolved by DI, no registration change). They log the error type only.
### Batch 4 - the unused bar-key chain (DevJohn: "Yes, delete it")
- IDs: P01-24
- Files: Styles.xaml, MainWindow.xaml (comment only)
- What changed:
  - Deleted `BarChromeButtonStyle`, `BarIconButtonStyle`, `BarKeyToggleStyle` and `BarKeySide`, with their
    comments. Styles.xaml now has two sections (brushes, styles); the header says so.
  - The NavRail and transport comments no longer point at the chain.
  - MainWindow's header no longer says the chain styles its keys or pins the bar's height.
- Build: ok (0 errors, the same 3 test-project warnings). No XAML or code referred to the keys, so no test
  covers this; F5 is the check.
- Still stale: docs (`ui-bottom-bar.md`, `ui-temporal.md`, `user-location-markers.md`, `text-scaling-audit.md`)
  and Anvil's CLAUDE.md still describe the chain. Left for DevJohn, outside the pass.
### Batch 5 - DevJohn's answers (2026-12-10)
- IDs: P01-11, P01-18, P01-25
- Files:
  - PastCastTimeframeDialog.xaml.cs, PastCastTimeframeDraft.cs (Core)
  - Diagnostics/PartMeasureProbe.cs (deleted) and its 8 call sites in Controls (Primitives, TemporalPanes)
  - Level2RadarService.cs (fence, comment only, approved)
- What changed:
  - The calendar-click log line is gone, and with it the draft's DayClicked event (its only listener).
  - The probe's MeasureOverride overrides, `_measured` fields and two construction timings are gone; a
    `using Anvil.Diagnostics;` left unused was dropped with them.
  - The fence comment's doubled prefix is fixed.
- Build: ok (0 errors, the same 3 test-project warnings). Tests: Anvil 1546/1546.
- F5: not run since this batch. Low risk: logging and timing only, plus one comment.

## 7. Verification
- Build (`dotnet build Anvil.slnx -c Debug`): 0 errors, 3 warnings, the same test-project ones as the baseline.
  0 warnings in the slice.
- Anvil.Tests: 1546 tests, 6 of them new.
  - The first run had 4 failures.
  - 3 were the new tests, which needed the radar in PastCast mode as the real window always has it. Fixed.
  - 1 was `SettingsServiceTests.Persists_AcrossInstances`, which touches nothing changed here and passed on its own
    re-run. It looks flaky under the full parallel run.
  - The re-run of all 12 affected tests passed.
  - After batch 5: a full run passed 1546/1546.
- NativeMaps.Tests: 433/440 passed, 7 skipped (unchanged).
- F5 (DevJohn, 2026-12-10, after batch 4): the bottom bar looks fine; the Timeframe window's time labels look the
  same; Use online map still works; radar still loads.

## 8. After numbers
| Check | Before | After |
| --- | --- | --- |
| Build warnings in slice | 0 | 0 |
| Styles.xaml lines | 1,587 | 1,290 |
| Catch-alls / silent ones | 11 / 9 | 11 / 4 (CrashLog, LaunchTiming, UiThreadProbe x2: all deliberate, commented) |
| Diagrams and column tables in comments | 1 + 8 | 0 |
| Dead code | 7 | 0, plus the bar-key chain found later (P01-24, deleted) |
| x:Bind helpers per dialog | 4 | 4 (P01-22 deferred) |
| Colour literals | 105 | 97 (the rest are on purpose) |
| TODO | 4 | 4 (the MONITOR MODE seams, on purpose) |

## 9. Left over
- P01-22: a shared x:Bind helper class across Controls and Dialogs, in a cross-slice pass.
- P01-06 in other slices: the stale WebView wording in Core (`RadarRampInfo`, `RadarOption`, and `RadarViewModel`,
  a fence file) and in Controls (`ProductColorRamp`, `MapControlsStripNetworkPicker`, `AtlasWindow`).
- `SettingsServiceTests.Persists_AcrossInstances` is flaky under the full run, probably a shared settings file. Worth
  its own look.
- Docs that still describe the deleted bar-key chain: `ui-bottom-bar.md`, `ui-temporal.md`,
  `user-location-markers.md`, `text-scaling-audit.md`, and Anvil's CLAUDE.md.
- PartMeasureProbe's note said to remove it "with the rest of the freeze-hunt timing". The pane-level
  "pane.build" and "section.measure" logs were not looked at here; they belong to the slices that hold them.

## 10. Lessons for the procedure
- Keep two lists apart in every report to DevJohn: what is still part of THIS pass (open findings, waiting
  answers) and what was found on the way that is NOT (a parking list for later passes). Mixing them made it hard to
  tell whether the pass was still on track.
- The diagram scan missed two kinds:
  - a timeline drawn with dashes between words
  - column-aligned tables
  - The scan should flag a comment block where three or more lines have runs of 3 or more spaces inside the text.
- A cleanup script can leave its own slip everywhere at once: "Important:Important:" appeared in 17 files. After any
  scripted comment rewrite, grep for doubled prefixes.
- The key-usage check (style_keys.py) found dead resources that the usual sweep can't see. It also showed that a name
  mentioned only in comments looks used. Strip comments before counting.
- Comment fixes need checking too: a "the same literals as X" claim has to be grepped before it is written.
- `sweep.py` and `style_keys.py` are worth keeping in the skill folder.
