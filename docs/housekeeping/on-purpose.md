# Known on-purpose (don't flag)

Things that look like smells but were decided. A pass reads this before its sweep; add a line (with the date and the
pass that ruled it) whenever DevJohn rules "keep it".

- Manual property setters in VMs that compare by tolerance or reference (commented in place).
- `Debug.WriteLine` in crash handlers and bundled-asset load failures.
- `RadarConsolePlate` + `RadarConsoleSiteTab` unreferenced: kept until the new strip look is OK'd.
- The scan-pattern bar's star Grid rebuilt in code-behind (computed geometry).
- Bolt-ons kept apart on purpose so they can be backed out: `EDGE-HATCH`, `FULL-SCREEN (bolt-on)`.
- Empty `Task.CompletedTask` map commands in `MapService`: waiting for the archive prune (a separate task, not a pass).
- `RadarDiagnostics` as its own JSONL system, separate from Serilog.
