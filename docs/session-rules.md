# Session rules: models, usage, workers, handovers

Binding for every session and worker in BatteryLens. Adapted from Shop Tools' `docs/session-rules.md` (Mike, 2026-12-07: "the same handoff rules and model rules and workflow"); Mike's words and dates are kept with each rule.

## Models and effort

One table for every session and worker. The table as data is `dev-setup/model-routing.mjs` (`node dev-setup/model-routing.mjs` prints it); `dev-setup/worker-start.mjs` refuses a model below its job's level.

| Work (`Job:` kind) | Claude | Codex | Antigravity |
| --- | --- | --- | --- |
| `risky-fix`: build or release scripts, project or version files, code that writes files or the registry or starts processes | Opus 5.5 | Astra | Neon |
| `judgment`: a feature piece, a UI build from a concept, a concept, finding a cause, a read-only audit | Opus 5.5 | Astra | Neon |
| `review`: a second review of a risky change before it merges | Opus 5.5 | Astra | Neon |
| `research`: research and a written explanation | Opus 5.5 | Sol | Neon |
| `fix`: a fully specified fix a test proves | Sonnet 5.5 | Sol | Hydrogen |
| `checks`: running existing checks and reporting counts | Sonnet 5.5 | Terra | Hydrogen |
| `look`: judging screenshots or recordings of the app | Sonnet 5.5 | Terra | Neon |
| `docs`: docs and simple edits | Sonnet 5.5 | Luna (never terminal work) | Hydrogen |
| `app-walk`: running the built app on this PC and checking it on screen | Sonnet 5.5 | (not allowed) | (not allowed) |

- **Effort:** every worker at Medium (Mike, 2026-11-24: "only use medium for opus, high is allowed but only on the orchestrator/coordinator"). Codex and Antigravity higher only when the job really needs it, with `--why-higher` (Mike, 2026-12-02: "increasing the default effort uses more usage, burns more tokens, and takes longer").
- **The main session:** Opus 5.5 at Medium. Fable 5.2 only for a cause Opus could not find, a pre-release security review, or a long-lived design decision after Opus drafted it. Claude never switches model or effort by itself; it names the fitting level in one line.
- **Speed (Mike, 2026-12-07: "Speed is also of importance. That things that could be done fast are routed to the correct models"; "But just to be clear I dont want to compromise on quality of output"):** `--model auto` sends a fix, checks, look or docs job to the fastest model of that job's own row among the providers in the best pace band; careful jobs ignore speed; never a model below the job's level or a lower effort.
- **Claude Pro account (Mike, 2026-12-04):** at most 2 Claude workers, Claude starts stop at 70% of the 5-hour window, Sonnet workers, Opus only with `--why-opus`, no Fable workers. The scripts read the plan of the account in use.

## Usage pacing (limits of this computer and of the accounts, shared with Shop Tools)

`node dev-setup/limits.mjs --agent <claude|codex|antigravity>` prints every provider's usage against an even pace (the share of the window gone) and the start verdict. `worker-start.mjs` runs it before every start and refuses on HOLD.

- **At most 4 workers at once on this computer**, counted across every project's Orca runs (Mike, 2026-11-23: "3 to 4 at once"). A worker starts only with 3 GB of free memory.
- **Every provider's week lasts to its reset (Mike, 2026-12-07: "make sure that we are staying within the weekly limits of every provider. The usage should last the full duration of the rated limits"):** no start on a provider whose week is more than 10 points ahead of even pace; the start goes to a provider that is not.
- **Claude's 5-hour window (Mike, 2026-12-07, at 84%: "Make sure we stay within our limit"):** Claude starts stop at 90% used (70% on Pro) and wait while the window is more than 10 points ahead of even pace, on every plan.
- **Codex** holds at 90% of its week and while it refuses requests; **Antigravity** holds at 95% of its week or 5-hour window.
- **After an account switch:** Claude is read per account from Anthropic; Codex counts only sessions of the account `~/.codex/auth.json` names now; Antigravity is read live (`agy usage`).
- Never work around a hold (Mike, 2026-11-24). `SHOP_PACE_OK=1` lifts a pace hold for one start only when Mike allows that start by name.

## Orca workers

- Start: `node dev-setup/worker-start.mjs --brief <file> --title "<plain words>" --name "<plain words>" --model <id or auto> --effort medium [--agent codex|antigravity]`; a stopped worker continues in its own folder with `--retry-of <ctx_…> --task <task_…> --worktree path:<folder> --job <kind>`. Plain names say what changes on which screen ("Compare view: differing fields marked"), never an ID.
- Every brief: `Job: <kind>`, the base commit, Mike's decision, the owned files, the checks, what is out of scope. The rules a worker needs are in `docs/orca-worker-rules.md`, pasted into the brief by the script.
- A finished worker is released (`orca orchestration worker-release`), its result reported to Mike in plain words (what changed for the user, branch, checks failed before / passed after, what is unverified).
- A second reviewer only for a risky change (the `risky-fix` kind); everything else merges on its tests and a read of the diff. A review judges the change: only NEW and NOT FIXED findings block. Two rounds, then the branch is cut into parts.

## Stop, resume, hand over

- **Completed step:** the task file's `Status:` and `Next:` are corrected at once, then commit and push the branch.
- **Planned stop:** the task file gets an exact `Next:` and a "Context for the next session" section; commit, push; a short recap to Mike (done, saved where, next action, open questions).
- **Context:** from 300K tokens finish the step in hand and start nothing new; 350K is the stop. A side session switches by itself (Mike, 2026-12-02): `Status: needs a new session (…)`, exact `Next:`, the context section, commit, push, then `node dev-setup/session-successor.mjs start --task-file docs/tasks/<file>.md --task "<plain words>"`. The new chat's first step is the `take-over` command its prompt gives.
- **Switching computers:** a dirty folder or another branch: stop and report. Fast-forward only when clean and strictly behind.
