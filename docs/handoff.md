# Handoff

Where BatteryLens stands and what is next. Short: history goes in Git. Changed only when work lands on `main`.

Verified at: the 1.3.0 commit (main, 2026-12-08, "BatteryLens 1.3.0: clearer detail panel, live readings row, Advanced diagnostics drawer")

## Current state
- Released: 1.3.0 (portable ZIP from `./build/publish.ps1`): redesigned detail panel (live readings row, Lost to wear, Advanced diagnostics drawer) and the BatteryLens Figures font. Branch `build-battery-info-viewer`, task file `docs/tasks/build-battery-info-viewer.md` (parked: the drawer needs a short scroll at 80 % zoom).
- Agent rules (merged 2026-12-07): `agent-rules` added `AGENTS.md`, `docs/session-rules.md`, `docs/orca-worker-rules.md`, this file, task files, and the worker scripts in `dev-setup/` (from Shop Tools, Mike 2026-12-07).
- Workspace `ribbonworm` (branch `mkarafiatsoftnetworks-ux/windows-code`): uncommitted edits to `README.md` and `build/publish.ps1`, no commits yet; owner session unknown. 1.3.0 also changed both files, so that branch must rebase on `main` first.

## Next
- Mike chooses the next BatteryLens task.
