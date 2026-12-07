# Rules for an Orca worker

For every worker, on any provider. `node dev-setup/worker-start.mjs` pastes this file into every brief. Adapted from Shop Tools' `docs/orca-worker-rules.md` (Mike, 2026-12-07). `AGENTS.md` and `docs/session-rules.md` win when they differ.

## Reading
- `AGENTS.md` is already in a Claude or Codex session: do not open it again. Another agent reads it once.
- Read the files and lines the brief names; `PRODUCT.md` before UI work. Find code with `git grep`.
- A continued piece starts from its task file's `Next:` line and does not repeat what that file records.

## Limits
- One outcome, about 10 app files and about 100 steps. Near step 80, or at the context warning: commit, push, `Status: needs a new session (…)`, an exact `Next:`, and report paused.
- No release: no `build/publish.ps1` for a release, no version bump, no GitHub release. No edit to `docs/handoff.md`.
- **A block, a denial or a filtered result ends that path:** no reworded, split, masked or re-routed second try. The report quotes the exact message and what was tried.
- A question the brief does not answer: `ask`, then end the turn.
- **Screenshots cost the most context:** check values and state by reading them (test output, the app's text, a measurement); a screenshot only where the look itself is the check.

## Checks
- A build or a fix: the test first, seen failing, then the code. Never change a check just to make it pass.
- At the end: `dotnet test BatteryLens.sln` (Debug: the tests use simulated batteries) and the brief's own checks. Docs only: none beyond what the brief names.
- A failing test the brief did not name: leave it, report its name and line. A failure stays in the report after a later pass.

## Record and report
- A worker that changes files keeps `docs/tasks/<branch with / as ->.md`: `Status:`, `Task:`, `Next:`, then the brief word for word. Commit and push after each finished step.
- At the end: `Status: needs a review` only for a risky change (build or release scripts, project or version files, code that writes files or the registry or starts processes); otherwise `Status: ready to merge`.
- Unfinished work stays `failed` in Orca, and the subject starts with the reason: `PAUSED (step or context limit)`, `USAGE LIMIT`, `BLOCKED`, `CHECK FAILED`, `CAUSE NOT FOUND`, `NOT BUILT`. Then what is saved and the next step.
- `worker_done`: the outcome, branch and commit, failing and passing counts, every block met, what is not verified, questions for Mike, the model and effort.

## Review brief

```
Review of <change in plain words>. REVIEW ONLY: no code, no fix.
Job: review. THE DIFF: git diff <base>..<head>. Nothing else is in scope.
WHAT THE CHANGE MUST DO: <1 to 3 numbered lines>
SORT EVERY FINDING AS
  NEW: this diff causes it. NOT FIXED: a goal above is not met. OLD: main has it too (name the file and line).
Only serious NEW and NOT FIXED findings block: Critical or High, or anything that could show a wrong battery value,
break a release, or write files or settings the app promises not to write.
After a fix: review only the fix and what it affects. No third round.
REPORT (under 250 words): "merge" or "do not merge" first, then the findings by group with file and line.
```
