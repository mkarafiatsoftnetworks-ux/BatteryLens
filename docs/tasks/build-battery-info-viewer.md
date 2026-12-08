Status: released 1.3.0 2026-12-08
Task: BatteryLens 1.3.0, the "hybrid" redesign of the detail panel with the Saira-based figure font
Next: Mike chooses the next BatteryLens task.

## Brief (Mike, 2026-12-07 and 2026-12-08)
- /impeccable: high information density without clutter; live telemetry up front, advanced diagnostics in a collapsible drawer; tactile, airy, balanced, scannable. Three concepts (recommended Nord, neumorphism, glassmorphism), concept round only.
- "I think i prefer a hybrid between concept A and what we currently have." Then a better font for the key data; Mike picked the Saira mock: "Build E hybrid saira". Then "publish".

## What shipped in 1.3.0 (commit "BatteryLens 1.3.0: ...")
- Live readings row (rate, voltage, power, temperature; two by two below 620 px), "Lost to wear" beside the capacity ruler, Identity and Condition tables with the everyday rows, Advanced diagnostics drawer with the other 14 rows.
- Battery cards with a Good / Fair / Replace badge and rate and voltage; tactile buttons; auto-refresh pill; serial chip.
- Font: BatteryLens Figures, a renamed Saira Semi Condensed with equal-width digits (OFL 1.1 reserves the name "Saira"); the licence ships in the ZIP.
- publish.ps1 refuses to zip a release without WPF's native DLLs (an interrupted publish left Release build state that silently dropped them; the resulting app crashed on start with DllNotFoundException).

## Checks (2026-12-08, this PC, no battery)
- Unit tests 54/54; UI checks 41/41 (developer build, simulated batteries).
- Release ZIP extracted to an empty folder and started: opens, shows "No internal battery found" and 1.3.0.
- Not checked: real battery hardware, Windows 10, 80 % zoom fit of the drawer (needs a short scroll there).

## Parked
- At 80 % zoom the Advanced diagnostics header sits just below the bottom edge, and the Wear value wraps to two lines.
- Labels stay sentence case; the mock used upper-case kickers.

## For the handoff
- 2026-12-08: 1.3.0 released: redesigned detail panel (live readings row, Lost to wear, Advanced diagnostics drawer) and the BatteryLens Figures font.
