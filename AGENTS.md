# BatteryLens: rules for AI agents

The one rulebook for every AI working here (Claude Code, Codex, Antigravity, Orca workers). `CLAUDE.md` imports this file. When two docs disagree, this file wins; fix the other doc.

These rules are Shop Tools' rules (`shop-tools` repo, `AGENTS.md` and `docs/session-rules.md`), adapted for this app (Mike, 2026-12-07: "Have the project Battery Info Viewer follow the same handoff rules and model rules and workflow as this project"). A rule Mike changes in one project is changed in the other the same day.

## What this is

BatteryLens: a small open-source Windows app (C# WPF, .NET 10) that shows every internal battery of a PC, built for repair technicians checking laptops and replacement packs. Released as a portable ZIP; it writes no files or settings. Product: `PRODUCT.md`. Mike (Michael Karafiat) is the owner.

## Start here (every session, before editing)

1. `git status -sb`, `git log -1 --oneline`, then `docs/handoff.md` (where things stand, what is next). A side session reads its own `docs/tasks/<branch>.md` instead.
2. Give Mike a short briefing from the records only: the task in plain words, what is done, the ONE next action, what is needed from him. No code reading, test runs or research until Mike has chosen the task.
3. `docs/session-rules.md` before a stop, a handover, a worker start or a model question.

## One session per folder

- The main project folder is not a work folder. Work happens in an Orca workspace (its own branch from `origin/main`), one session per workspace.
- Each branch keeps `docs/tasks/<branch with / as ->.md`: `Status:`, `Task:`, `Next:` at the top, then the brief and a `## For the handoff` section. `docs/handoff.md` is changed only when work lands on `main`.
- Every new branch starts from `origin/main`.

## How we build a feature (the loop)

1. **Understand.** A new feature: ask Mike 2 or 3 short questions (a pop-up, a concrete scenario and a recommendation in each). Bugs and small tweaks skip this.
2. **Concept, clickable**, for a new screen or a big change: mocks with the real look (`.impeccable/`, `/impeccable`), 2 or 3 variants, published so Mike can click them. Build only what Mike picks; a change he asks for edits the variant he named.
3. **Build, test first.** The test is written and seen failing before the app code changes, wherever a unit test can reach (`dotnet test BatteryLens.sln`). A look-only change records the measured value before and after.
4. **Claude verifies before Mike sees it:** `dotnet test`, then the app run from source with simulated batteries (`dotnet run --project src/BatteryLens.App -- --simulate dual-same-model`), doing the real job (pick a battery, compare, detach and re-attach, unplug the charger). Say what could not be reached (real hardware, Windows 10).
5. **Mike's look is optional, never a gate**, except before a release.
6. **Ship:** commit and push the branch, merge to `main` when the piece is complete. A release (`./build/publish.ps1`, a version bump, a GitHub release) only on Mike's explicit go.

**One piece at a time.** Do not start the next piece until the last one is verified, reported and Mike has chosen what comes next.

## Models, effort and usage (one table, shared with Shop Tools)

- Every worker brief has a `Job: <kind>` line; `node dev-setup/model-routing.mjs` prints the kinds and the models allowed per provider. A start on a model below its job's level is refused. A fix or docs job that names a risky file (build or release scripts, project or version files, code that writes files or the registry or starts processes) is a `risky-fix`.
- Workers start only with `node dev-setup/worker-start.mjs` (a hook stops a bare `orca orchestration worker-start`). It checks model, effort, plain names and Mike's limits, and pastes `docs/orca-worker-rules.md` into the brief. `--model auto` picks the provider by usage and, for a fast job, the fastest model the job's row allows; it never lowers quality ("I dont want to compromise on quality of output", Mike, 2026-12-07).
- Mike's limits are the computer's and the accounts', shared with Shop Tools: `node dev-setup/limits.mjs --agent <claude|codex|antigravity>`. At most 4 workers on this PC; 3 GB free memory; no start on a provider whose week, or Claude's 5-hour window, is more than 10 points ahead of an even pace ("make sure that we are staying within the weekly limits of every provider. The usage should last the full duration of the rated limits"; "Make sure we stay within our limit", Mike, 2026-12-07). Never work around a hold.
- Workers at Medium effort; higher only with a reason the script asks for. Details: `docs/session-rules.md` "Models and effort".

## Records

- **Completed step:** correct the task file's `Status:` and `Next:` at once, before reporting or waiting; commit and push the branch.
- **Context:** from 300K tokens finish the step in hand and start nothing new; 350K is the stop. A session hands over by itself: task file `Status: needs a new session (…)`, an exact `Next:`, a "Context for the next session" section, commit, push, then `node dev-setup/session-successor.mjs start --task-file <file> --task "<plain words>"`.
- Ideas off the current task are noted in the task file under "Parked", never built silently.

## Readability

Replies to Mike: the conclusion and one next action first, plain words, the concrete thing named (the screen, the button, a real battery), evidence kept apart from inference, implemented / tested / released kept apart. Decisions through the pop-up, at most four questions, the recommendation first.

## Never

- Never release, bump the version or publish a GitHub release without Mike's explicit go in this session.
- Never go around a block: a denied call, a permission prompt or a filtered result ends that path. Report the exact message.
- Never edit a check just to make it pass.
- No simulation in release builds (the released app reads real hardware only).
- Never commit secrets, tokens or signing material.

## Design and images

Design work uses the Impeccable skill; image generation uses `node tools/codex-imagegen.mjs` (see `CLAUDE.md`).
