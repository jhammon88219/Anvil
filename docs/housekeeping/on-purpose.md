# Known on-purpose (don't flag)

Things that look like smells but were decided. A pass reads this before its sweep; add a line (with the date and the
pass that ruled it) whenever DevJohn rules "keep it".

- Manual property setters in VMs that compare by tolerance or reference (commented in place).
- `Debug.WriteLine` in crash handlers and bundled-asset load failures.
- `RadarConsolePlate` + `RadarConsoleSiteTab` unreferenced: kept until the new strip look is OK'd.
- Bolt-ons kept apart on purpose so they can be backed out: `EDGE-HATCH`, `FULL-SCREEN (bolt-on)`.
- Empty `Task.CompletedTask` map commands in `MapService`: waiting for the archive prune (a separate task, not a pass).
- `RadarDiagnostics` as its own JSONL system, separate from Serilog.
- Type-scale STYLES with no TextBlock using them yet (`PageTitleTextStyle`, `TitleTextStyle`, `SubtitleTextStyle`,
  `BodyLargeStrongTextStyle`): the scale is one designed set and stays complete (2026-12-09, P01-04).
- `WindowAnchor` with only `Center`, and the three "MONITOR MODE (multi: TODO)" branches that run Single's rule:
  the documented seams for Multi-monitor mode (2026-12-09, P01-15).
- `NavRailTabStyle` and `NavRailJoinedTabStyle` as two near-identical templates side by side: a ControlTemplate can't be
  partly inherited (2026-12-09, P01-21).
- Fixed DATA colours in converters and the theme dictionaries' literals in Styles.xaml and dialog Resources: that is
  where colour literals belong (2026-12-09, P01 sweep).
- MainWindow.xaml's four `PaneHeader` blocks as near-copies: each binds its own pane index into its own cell, which
  one shared template can't do (2026-12-10, P02-29).
