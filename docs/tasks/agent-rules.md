Status: merged ab05b77 2026-12-07
Task: BatteryLens follows Shop Tools' handoff, model and workflow rules, with the scripts that enforce them
Next: Mike's go to merge into main (no app code changes); after the merge, every new session and worker here reads AGENTS.md.

## Brief (Mike, 2026-12-07, pop-up: "Rules + the scripts", built after the Claude 5-hour reset)
"Have the project Battery Info Viewer 'Build battery info viewer' follow the same handoff rules and model rules and workflow as this project."

## What is on the branch
- `AGENTS.md` (the rulebook), `CLAUDE.md` (imports it; keeps the Impeccable and image-tool sections that were only untracked in the main folder), `.claude/settings.json` (image-tool permission and the hook that stops a bare `orca orchestration worker-start`), `tools/codex-imagegen.mjs` (was untracked too).
- `docs/session-rules.md`, `docs/orca-worker-rules.md`, `docs/handoff.md`, this file.
- `dev-setup/`: `limits.mjs` (Mike's start limits and usage pace, copied word for word from Shop Tools 6a1f5829; counts live workers across every project on this PC), `claude-usage.mjs`, `codex-usage.mjs` (as is), `model-routing.mjs` (sheet-fix became risky-fix, dev-walk became app-walk), `worker-start.mjs`, `session-successor.mjs`.
- `tests/agent/`: the Shop Tools tests for these scripts, pointed at BatteryLens's cases; `node --test "tests/agent/*.test.mjs"`.

## For the handoff
- 2026-12-07: BatteryLens got Shop Tools' rules and worker scripts (branch `agent-rules`): every worker start checks the model against its job and Mike's usage limits, shared with Shop Tools.
