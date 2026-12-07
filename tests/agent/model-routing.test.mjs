// dev-setup/model-routing.mjs: the model for each worker comes from the kind of job and its files, the provider from usage.
// Copied from Shop Tools (Mike, 2026-12-07: BatteryLens follows "the same handoff rules and model rules and workflow");
// the file cases are BatteryLens's own: a risky file is a build or release file, or code that writes files or the registry.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { JOBS, jobOf, riskyFiles, routeErrors, pickRoute, modelTable } from '../../dev-setup/model-routing.mjs';

/** A made-up repo with files of each kind. */
function repo(t) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'routing-'));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  const put = (f, text) => { fs.mkdirSync(path.dirname(path.join(dir, f)), { recursive: true }); fs.writeFileSync(path.join(dir, f), text); };
  put('src/App/Export.cs', 'class E { void S(string p) { File.WriteAllText(p, "x"); } }');
  put('src/App/Startup.cs', 'class S { void R() { using var k = Registry.CurrentUser.OpenSubKey("x"); } }');
  put('src/App/Controls/BatteryCell.cs', 'class BatteryCell { double Fill(double a, double b) => a / b; }');
  put('build/publish.ps1', 'dotnet publish');
  return dir;
}

test('the brief names its kind of job on a "Job:" line; an unknown or missing one is no job', () => {
  assert.equal(jobOf('Job: risky-fix\nModel row: …'), 'risky-fix');
  assert.equal(jobOf('Model row: x\n  job:  Checks  (run the tests)'), 'checks');
  assert.equal(jobOf('Job: sheet-fix'), null);   // Shop Tools' kind does not exist here
  assert.equal(jobOf('no job line'), null);
  for (const j of Object.keys(JOBS)) assert.ok(JOBS[j].what && JOBS[j].models.claude, j);
});

test('a file the brief names is risky by its place (build, project, CI) or by code that writes files or the registry', t => {
  const dir = repo(t);
  const brief = 'Files: src/App/Export.cs, src/App/Controls/BatteryCell.cs, `src/App/Startup.cs`, build/publish.ps1 and src/App/App.csproj';
  assert.deepEqual(riskyFiles(brief, dir).sort(), ['build/publish.ps1', 'src/App/App.csproj', 'src/App/Export.cs', 'src/App/Startup.cs']);
  assert.deepEqual(riskyFiles('Only src/App/Controls/BatteryCell.cs', dir), []);
});

test('a fix that touches a risky file is a risky fix: refused on a light model, passes on a careful one', t => {
  const dir = repo(t);
  const rel = 'Job: fix\nOwned files: build/publish.ps1, src/App/Controls/BatteryCell.cs';
  const e1 = routeErrors({ brief: rel, agent: 'antigravity', model: 'gemini-4-hydrogen-medium', repoDir: dir });
  assert.match(e1.join(' '), /publish\.ps1/);
  assert.match(e1.join(' '), /gemini-4-neon/);
  const exp = 'Job: fix\nFiles: src/App/Export.cs';
  assert.match(routeErrors({ brief: exp, agent: 'claude', model: 'claude-sonnet-5-5', repoDir: dir }).join(' '), /claude-opus-5-5/);
  assert.deepEqual(routeErrors({ brief: exp, agent: 'claude', model: 'claude-opus-5-5', repoDir: dir }), []);
  assert.deepEqual(routeErrors({ brief: rel, agent: 'codex', model: 'gpt-6.2-astra', repoDir: dir }), []);
});

test('a careful job needs a careful model; a specified job takes its light model or a stronger one', t => {
  const dir = repo(t);
  assert.match(routeErrors({ brief: 'Job: judgment', agent: 'antigravity', model: 'gemini-4-hydrogen-medium', repoDir: dir }).join(' '), /judgment/);
  assert.deepEqual(routeErrors({ brief: 'Job: judgment', agent: 'antigravity', model: 'gemini-4-neon-medium', repoDir: dir }), []);
  assert.deepEqual(routeErrors({ brief: 'Job: fix\nFiles: src/App/Controls/BatteryCell.cs', agent: 'claude', model: 'claude-sonnet-5-5', repoDir: dir }), []);
  assert.deepEqual(routeErrors({ brief: 'Job: fix', agent: 'claude', model: 'claude-opus-5-5', repoDir: dir }), []);   // stronger is fine
  assert.match(routeErrors({ brief: 'Job: docs', agent: 'codex', model: 'gpt-6-luna', repoDir: dir }).join(' '), /^$/);
  assert.match(routeErrors({ brief: 'Job: checks', agent: 'codex', model: 'gpt-6-luna', repoDir: dir }).join(' '), /checks/);   // Luna never runs terminal work
});

test('running the app on screen is a Claude job: other providers are refused', t => {
  const dir = repo(t);
  assert.match(routeErrors({ brief: 'Job: app-walk', agent: 'codex', model: 'gpt-6.1-terra', repoDir: dir }).join(' '), /claude/);
  assert.deepEqual(routeErrors({ brief: 'Job: app-walk', agent: 'claude', model: 'claude-sonnet-5-5', repoDir: dir }), []);
});

test('a brief without a Job line is refused, with the list of kinds', t => {
  const e = routeErrors({ brief: 'Model row: Sonnet', agent: 'claude', model: 'claude-sonnet-5-5', repoDir: repo(t) });
  assert.match(e.join(' '), /Job:/);
  assert.match(e.join(' '), /risky-fix/);
});

test('the provider is picked by usage within the level: a held provider is skipped, the least-used one wins', () => {
  const usage = {
    claude: { weekly: { ahead: 20 }, fiveHour: { ahead: 5 } },
    codex: { weekly: { ahead: -20 }, fiveHour: { ahead: -5 }, limitReached: { until: '2099-01-01T00:00:00Z' } },
    gemini: { weekly: { ahead: 0 }, fiveHour: { ahead: 0 } },
  };
  const ok = () => ({ ok: true, reasons: [] });
  const startFor = agent => (agent === 'codex' ? { ok: false, reasons: ['Codex refuses every request until 1:35 PM'] } : ok());
  const r = pickRoute({ job: 'risky-fix', usage, startFor });
  assert.equal(r.agent, 'antigravity');           // Codex held; Antigravity 0 ahead beats Claude 20 ahead
  assert.equal(r.model, 'gemini-4-neon-medium');  // never Hydrogen for a sheet fix
  assert.match(r.why, /Codex refuses/);
  const walk = pickRoute({ job: 'app-walk', usage, startFor });
  assert.equal(walk.agent, 'claude');             // only Claude has the signed-in browser
  const none = pickRoute({ job: 'app-walk', usage, startFor: () => ({ ok: false, reasons: ['4 workers already running'] }) });
  assert.equal(none.agent, null);
  assert.match(none.why, /4 workers/);
});

// Mike, 2026-12-07 ~11:10: "Speed is also of importance. That things that could be done fast are routed to the correct
// models." A fast job (fix, checks, look, docs) goes, among the providers at or under even pace, to the fastest allowed
// model (Sonnet, Hydrogen, Terra, Luna before Sol or Neon); pace still comes first: a provider ahead of pace is used only
// when none is at or under it. A careful job (sheet-fix, judgment, review, research) keeps the least-ahead choice.
const FAST = ['fix', 'checks', 'look', 'docs'];
test('a fast job goes to the fastest allowed model among the providers at or under even pace', () => {
  const ok = () => ({ ok: true, reasons: [] });
  const u = (c, x, g) => ({ claude: { weekly: { ahead: c } }, codex: { weekly: { ahead: x } }, gemini: { weekly: { ahead: g } } });
  const look = pickRoute({ job: 'look', usage: u(-5, -2, -20), startFor: ok });
  assert.equal(look.agent, 'claude');                       // Sonnet beats Neon, all three at or under pace
  assert.equal(look.model, 'claude-sonnet-5-5');
  assert.match(look.why, /fast job/);
  const checks = pickRoute({ job: 'checks', usage: u(5, -10, -3), startFor: ok });
  assert.equal(checks.agent, 'codex');                      // Terra and Hydrogen equally fast: the less used of the two
  assert.equal(checks.model, 'gpt-6.1-terra');
  const fix = pickRoute({ job: 'fix', usage: u(-1, -30, -2), startFor: ok });
  assert.equal(fix.agent, 'antigravity');                   // Hydrogen (fast, the less used of the two fast ones) before Sol, though Codex is the least used
  assert.equal(fix.model, 'gemini-4-hydrogen-medium');
  const paceFirst = pickRoute({ job: 'look', usage: u(5, 3, -10), startFor: ok });
  assert.equal(paceFirst.agent, 'antigravity');             // the only one at or under pace, though Neon is slower
  // real dry run 2026-12-07 12:10: Claude's 5-hour window +14 (HOLD on its line, not held on Max) and Antigravity +4: a look
  // job went to Sonnet on Claude. More than 10 ahead is its own band, so the provider only a little ahead wins
  const farAhead = pickRoute({ job: 'look', usage: u(14, 20, 4), startFor: ok });
  assert.equal(farAhead.agent, 'antigravity');
  const careful = pickRoute({ job: 'judgment', usage: u(-5, -20, -10), startFor: ok });
  assert.equal(careful.agent, 'codex');                     // careful jobs: least ahead, speed not weighed
  // Mike, 2026-12-07 ~11:15: "But just to be clear I dont want to compromise on quality of output." A careful job never
  // gets a faster model: every pick is the first model of its own row, whatever the usage
  for (const job of ['risky-fix', 'judgment', 'review', 'research'])
    for (const usage of [u(-5, -20, -10), u(-30, 0, 0), u(0, 0, -30)]) {
      const r = pickRoute({ job, usage, startFor: ok });
      assert.ok(!/sonnet|hydrogen|terra|luna/.test(r.model), `${job} got ${r.model}`);
      assert.equal(r.model.replace(/-medium$/, ''), JOBS[job].models[r.agent][0]);
    }
  // and a fast job only picks among its own row's models
  for (const job of FAST) for (const usage of [u(-5, -20, -10), u(5, 3, -10)]) {
    const r = pickRoute({ job, usage, startFor: ok });
    assert.equal(r.model.replace(/-medium$/, ''), JOBS[job].models[r.agent][0]);
  }
});

test('the printed table comes from the same data, so the rules page and the check cannot drift', () => {
  const t = modelTable();
  for (const j of Object.keys(JOBS)) assert.ok(t.includes(j), j);
  assert.match(t, /claude-opus-5-5/);
  assert.match(t, /gemini-4-hydrogen/);
});
