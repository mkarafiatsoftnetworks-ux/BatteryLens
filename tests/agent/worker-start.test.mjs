// node --test tests/worker-start.test.mjs   One command starts every Orca worker the same way (audit 2026-12-02):
// model and effort named, its own child workspace, plain names, Mike's limits checked, and the worker rules carried in
// the brief itself (12 of 23 briefs since 2026-12-01 16:55 named the rule file; the rest reached the worker without it).
import test from 'node:test';
import assert from 'node:assert/strict';
import { checkArgs, briefWithRules, startArgs, receiptNotes } from '../../dev-setup/worker-start.mjs';

const good = { brief: 'b.md', title: 'Orders: Where from starts unpicked', name: 'Orders where-from fix', model: 'claude-sonnet-5-5', effort: 'medium', agent: 'claude' };

test('a complete start passes the argument check', () => {
  assert.deepEqual(checkArgs(good), []);
});

test('a start without model, effort, brief or plain names is refused, each with its reason', () => {
  const errs = checkArgs({ ...good, model: null, effort: null, brief: null, title: 'st0098', name: 'laws-4-9' }).join('|');
  assert.match(errs, /--model/);
  assert.match(errs, /--effort/);
  assert.match(errs, /--brief/);
  assert.match(errs, /--title "st0098" is not plain words/);
  assert.match(errs, /--name "laws-4-9" is not plain words/);
});

test('the worker always gets its own child workspace; another folder only to retry a stopped worker there', () => {
  assert.match(checkArgs({ ...good, worktree: 'current' }).join('|'), /new-child/);
  assert.match(checkArgs({ ...good, worktree: 'path:C:/x/fix-y' }).join('|'), /--retry-of/);
  assert.deepEqual(checkArgs({ ...good, worktree: 'path:C:/x/fix-y', retryOf: 'ctx_1', task: 'task_1' }), []);
  assert.match(checkArgs({ ...good, retryOf: 'ctx_1' }).join('|'), /--task/);
});

test('the worker rules are pasted into the brief once, with the commit they come from', () => {
  const rules = '# Rules for an Orca worker\n\n- one rule';
  const out = briefWithRules('Task: fix the thing.', rules, 'abc1234');
  assert.match(out, /^Task: fix the thing\./);
  assert.match(out, /docs\/orca-worker-rules\.md at abc1234/);
  assert.match(out, /- one rule/);
  assert.equal(briefWithRules(out, rules, 'abc1234'), out);   // already carries them: not twice
});

test('the orca command names everything the rules require', () => {
  const a = startArgs(good, 'C:/tmp/spec.md');
  const at = (f) => a[a.indexOf(f) + 1];
  assert.deepEqual(a.slice(0, 2), ['orchestration', 'worker-start']);
  assert.equal(at('--environment'), 'local');
  assert.equal(at('--spec-file'), 'C:/tmp/spec.md');
  assert.equal(at('--worktree'), 'new-child');
  assert.equal(at('--model'), 'claude-sonnet-5-5');
  assert.equal(at('--effort'), 'medium');
  assert.equal(at('--agent'), 'claude');
  assert.equal(at('--display-name'), good.name);
  assert.equal(at('--task-title'), good.title);
  assert.ok(a.includes('--json'));
  const r = startArgs({ ...good, worktree: 'path:C:/x/y', retryOf: 'ctx_1', task: 'task_1' }, 's.md');
  assert.equal(r[r.indexOf('--retry-of') + 1], 'ctx_1');
  assert.equal(r[r.indexOf('--task') + 1], 'task_1');
  assert.ok(!r.includes('--spec-file') && !r.includes('--display-name'));   // a retry keeps its task's spec and folder
});

test('the receipt is read for how the worker opened and whether it must be released', () => {
  assert.match(receiptNotes('dispatchId=ctx_a taskId=t mode=structured keptOpen=true').join('|'), /opened as a chat/);
  assert.match(receiptNotes('{"mode":"structured","keptOpen":true}').join('|'), /release it/);
  assert.deepEqual(receiptNotes('dispatchId=ctx_a mode=terminal'), []);
});

// The coordinator's habit is the bare command; a project hook (PreToolUse) stops it and names this script.
import { guardReason } from '../../dev-setup/worker-start.mjs';
import fs from 'node:fs';
test('a bare worker-start in a shell command is stopped with the command to use; quoting one is not', () => {
  assert.match(guardReason('cd /d/shop-tools && orca orchestration worker-start --spec-file b.md --worktree new-child'), /worker-start\.mjs/);
  assert.match(guardReason('orca.exe orchestration worker-start --task t1 --retry-of ctx_1'), /--retry-of/);
  assert.equal(guardReason('grep -n "orchestration worker-start" log.jsonl'), null);
  assert.equal(guardReason('node dev-setup/worker-start.mjs --brief b.md --title "A b" --name "C d" --model m --effort medium'), null);
  assert.equal(guardReason('orca orchestration worker-list --run r'), null);
  const s = JSON.parse(fs.readFileSync(new URL('../../.claude/settings.json', import.meta.url), 'utf8'));
  const pre = (s.hooks?.PreToolUse || []).filter(h => /Bash/.test(h.matcher) && /PowerShell/.test(h.matcher)).flatMap(h => h.hooks).map(h => h.command);
  assert.ok(pre.some(c => /worker-start\.mjs" guard/.test(c)), 'no PreToolUse hook runs worker-start.mjs guard');
});

// Security review of 3e7d43b8 (2026-12-02): three ways the start command or its guard could be got round.
test('a here-document body is skipped, but a bare worker-start after it is still stopped', () => {
  assert.equal(guardReason("cat > note.md <<'X'\norca orchestration worker-start --spec-file b.md\nX"), null);
  assert.match(guardReason("cat > note.md <<'X'\nsome text\nX\norca orchestration worker-start --spec-file b.md"), /worker-start\.mjs/);
  assert.match(guardReason("cat <<EOF > b.md && orca orchestration worker-start --spec-file b.md\ntext\nEOF"), /worker-start\.mjs/);
});

test('a retry must name the stopped worker\'s own folder', () => {
  for (const worktree of [undefined, 'current', 'new-child'])
    assert.match(checkArgs({ ...good, retryOf: 'ctx_1', task: 'task_1', worktree }).join('|'), /--worktree path:/);
});

import { startVerdict } from '../../dev-setup/worker-start.mjs';
test('the start check fails closed: no reading of the running workers is a hold, not an OK', () => {
  assert.deepEqual(startVerdict({ start: { ok: true, reasons: [] }, workers: [], problems: [] }), { ok: true, reasons: [] });
  assert.equal(startVerdict({ start: { ok: true, reasons: [] }, workers: [], problems: ['worker list failed: timeout'] }).ok, false);
  assert.equal(startVerdict({ start: { ok: true, reasons: [] }, problems: [] }).ok, false);   // no worker list at all
  assert.equal(startVerdict(null).ok, false);
  assert.equal(startVerdict({ start: { ok: false, reasons: ['4 workers'] }, workers: [] }).reasons[0], '4 workers');
});

// Probe session, 2026-12-02: the guard also stopped `--help`, which starts nothing.
test('asking orca for worker-start help is not stopped', () => {
  assert.equal(guardReason('orca orchestration worker-start --help'), null);
  assert.match(guardReason('orca orchestration worker-start --help && orca orchestration worker-start --spec-file b.md'), /worker-start\.mjs/);
});

// Mike, 2026-12-02 (pop-up): "Use the research table but use the default efforts and switch to the research table recommend
// when it really needs it". Each agent takes only its own models; above Medium only with a reason (--why-higher).
test('each agent takes only its own models; an Antigravity name carries the same effort; above Medium needs --why-higher', () => {
  const ok = o => assert.deepEqual(checkArgs({ ...good, ...o }), []);
  const no = (o, re) => assert.match(checkArgs({ ...good, ...o }).join('|'), re);
  ok({ agent: 'codex', model: 'gpt-6.2-sol' });
  ok({ agent: 'codex', model: 'gpt-6.2-astra' });
  ok({ agent: 'codex', model: 'gpt-6.1-terra' });
  ok({ agent: 'codex', model: 'gpt-6-luna' });
  ok({ agent: 'antigravity', model: 'gemini-4-neon-medium' });
  ok({ agent: 'antigravity', model: 'gemini-4-hydrogen-medium' });
  ok({ agent: 'antigravity', model: 'gemini-4-carbon-medium' });
  no({ agent: 'codex', model: 'claude-opus-5-5' }, /not a codex model/);
  no({ agent: 'antigravity', model: 'gemini-4-neon' }, /not an antigravity model/);
  no({ agent: 'antigravity', model: 'gemini-4-neon-high' }, /effort/);              // name and --effort disagree
  no({ agent: 'claude', model: 'gpt-6.2-sol' }, /not a claude model/);
  no({ agent: 'codex', model: 'gpt-6.2-astra', effort: 'high' }, /--why-higher/);
  ok({ agent: 'codex', model: 'gpt-6.2-astra', effort: 'high', whyHigher: 'review of the sheet write path' });
  no({ agent: 'antigravity', model: 'gemini-4-neon-xhigh', effort: 'xhigh' }, /--why-higher/);
  ok({ agent: 'antigravity', model: 'gemini-4-neon-xhigh', effort: 'xhigh', whyHigher: 'review of the lock change' });
  no({ agent: 'antigravity', model: 'gemini-4-carbon-xhigh', effort: 'xhigh', whyHigher: 'x' }, /not an antigravity model/);
  no({ agent: 'claude', model: 'claude-opus-5-5', effort: 'high', whyHigher: 'x' }, /Claude worker/);   // no Claude worker above Medium
});

// Audit 2026-12-02 afternoon: a help read with its errors joined to the output (2>&1) and piped on was stopped as a start.
test('a worker-start --help with 2>&1 and a pipe starts nothing and is let through; a real start after it is still stopped', () => {
  assert.equal(guardReason('orca orchestration worker-start --help 2>&1 | grep -i -E "model|agent" | head -12'), null);
  assert.equal(guardReason('orca orchestration worker-start --help 2>/dev/null'), null);
  assert.match(guardReason('orca orchestration worker-start --help 2>&1 && orca orchestration worker-start --spec-file b.md'), /worker-start\.mjs/);
  assert.match(guardReason('orca orchestration worker-start --help 2>&1 --spec-file b.md'), /worker-start\.mjs/);
});

// Mike, 2026-12-04 (pop-up "Sonnet; Opus with a reason"): on the Pro account a Claude worker is Sonnet by default, an Opus
// start names its reason with --why-opus, and Fable workers are refused. A Max account keeps today's choice.
test('on a Pro account: Sonnet by default, Opus only with --why-opus, no Fable workers', async () => {
  const { modelErrors } = await import('../../dev-setup/worker-start.mjs');
  assert.deepEqual(modelErrors({ model: 'claude-sonnet-5-5', effort: 'medium', plan: 'pro' }), []);
  assert.match(modelErrors({ model: 'claude-opus-5-5', effort: 'medium', plan: 'pro' }).join(' '), /--why-opus/);
  assert.deepEqual(modelErrors({ model: 'claude-opus-5-5', effort: 'medium', plan: 'pro', whyOpus: 'sheet write-path bug fix' }), []);
  assert.match(modelErrors({ model: 'claude-fable-5-2', effort: 'medium', plan: 'pro' }).join(' '), /Fable workers are refused on the Pro account/);
  assert.deepEqual(modelErrors({ model: 'claude-opus-5-5', effort: 'medium', plan: 'max' }), []);
  assert.deepEqual(modelErrors({ model: 'gpt-6.2-astra', effort: 'medium', agent: 'codex', plan: 'pro' }), []);
});

// Mike, 2026-12-07 (pop-up "Model system": "Build it"): the model must fit the brief's job and files (dev-setup/model-routing.mjs).
// build/publish.ps1 is BatteryLens's release script, so these run against the repo's own file.
test('a new start whose brief needs a careful model is refused on a lighter one, and passes on the right one', () => {
  const brief = 'Job: fix\nOwned files: build/publish.ps1';
  const hyd = { ...good, agent: 'antigravity', model: 'gemini-4-hydrogen-medium', briefText: brief };
  assert.match(checkArgs(hyd).join('|'), /publish\.ps1.*gemini-4-neon-medium/);
  assert.deepEqual(checkArgs({ ...hyd, model: 'gemini-4-neon-medium' }), []);
  assert.match(checkArgs({ ...good, briefText: 'no job line' }).join('|'), /Job:/);
});

test('a retry that changes the model names its job too: --brief (the resume brief) or --job', () => {
  const retry = { ...good, brief: undefined, retryOf: 'ctx_1', task: 'task_1', worktree: 'path:C:/x/rows' };
  assert.match(checkArgs(retry).join('|'), /--job/);
  assert.match(checkArgs({ ...retry, agent: 'antigravity', model: 'gemini-4-hydrogen-medium', job: 'judgment' }).join('|'), /judgment/);
  assert.deepEqual(checkArgs({ ...retry, job: 'fix' }), []);
});
