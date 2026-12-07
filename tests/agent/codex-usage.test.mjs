// dev-setup/codex-usage.mjs and the pace dev-setup/orca-coordinator.mjs makes from it. Every session file here is made up and
// lives in a temporary folder the meter is pointed at through CODEX_HOME; no real Codex file is read.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import * as coordinator from '../../dev-setup/limits.mjs';

const METER = fileURLToPath(new URL('../../dev-setup/codex-usage.mjs', import.meta.url));
const MIN = 60_000;
const HOUR = 60 * MIN;
const sec = ms => Math.round(ms / 1000);

/** A temporary CODEX_HOME; add(name, …) writes one session file in its day folder, with the date on disk diskAgo ms back. */
function home(t) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'codex-usage-'));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  const add = (name, { events = [], dayAgo = 0, diskAgo = 0, before = '', account = null }) => {
    const d = new Date(Date.now() - dayAgo * 24 * HOUR);
    const folder = path.join(dir, 'sessions', String(d.getFullYear()), String(d.getMonth() + 1).padStart(2, '0'), String(d.getDate()).padStart(2, '0'));
    fs.mkdirSync(folder, { recursive: true });
    const f = path.join(folder, `rollout-${name}.jsonl`);
    const lines = [JSON.stringify({ type: 'session_meta', payload: { ...(account ? { creator_account_id: account } : {}), cwd: `/made-up/${name}` } }), ...events.map(e => JSON.stringify(e))];
    fs.writeFileSync(f, before + lines.join('\n') + '\n');
    const at = new Date(Date.now() - diskAgo);
    fs.utimesSync(f, at, at);
  };
  // signIn(id): the account Codex is signed in to now, as its auth.json names it (made up; no token in it)
  const signIn = id => fs.writeFileSync(path.join(dir, 'auth.json'), JSON.stringify({ tokens: { account_id: id } }));
  return { dir, add, signIn };
}

/** One made-up usage event; a window is [used percent, ms until its reset]. A window left out is null in the record. */
function event(ago, { five = null, week = null, limits } = {}) {
  const win = (w, minutes) => w && { used_percent: w[0], window_minutes: minutes, resets_at: sec(Date.now() + w[1]) };
  return {
    timestamp: new Date(Date.now() - ago).toISOString(),
    payload: {
      type: 'token_count',
      info: { last_token_usage: { input_tokens: 1000 }, model_context_window: 100000 },
      rate_limits: limits === undefined ? { primary: win(five, 300), secondary: win(week, 10080) } : limits,
    },
  };
}

function meter(dir, ...args) {
  const r = spawnSync(process.execPath, [METER, ...args], { encoding: 'utf8', env: { ...process.env, CODEX_HOME: dir }, windowsHide: true });
  assert.equal(r.status, 0, r.stderr);
  return r.stdout;
}
const json = dir => JSON.parse(meter(dir, '--json'));

/** What the coordinator's start script makes of these files (its own function, the one its report uses). */
function codexPace(dir) {
  const old = process.env.CODEX_HOME;
  process.env.CODEX_HOME = dir;
  try {
    return coordinator.codexUsage();
  } finally {
    if (old === undefined) delete process.env.CODEX_HOME;
    else process.env.CODEX_HOME = old;
  }
}

test('a file dated 5 hours ago on disk with a usage event from 10 minutes ago is read, with its age', t => {
  const h = home(t);
  h.add('a', { diskAgo: 5 * HOUR, events: [event(10 * MIN, { five: [23, 2 * HOUR], week: [40, 72 * HOUR] })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour?.usedPercent, 23);
  assert.equal(j.weekly?.usedPercent, 40);
  assert.equal(j.readingAgeMinutes, 10);
  assert.equal(j.sessions.length, 1);
  assert.match(meter(h.dir), /five-hour window: 23% used[\s\S]*10 min ago/);
});

test('the newest event wins, not the newest date on disk, also from the folder of yesterday', t => {
  const h = home(t);
  h.add('touched', { diskAgo: 0, events: [event(2 * HOUR, { five: [11, HOUR], week: [12, 72 * HOUR] })] });
  h.add('night', { dayAgo: 1, diskAgo: HOUR, events: [event(5 * MIN, { five: [61, HOUR], week: [62, 72 * HOUR] })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour?.usedPercent, 61);
  assert.equal(j.weekly?.usedPercent, 62);
});

test('an event without limits after one with limits: the older one is the reading, with its own age', t => {
  const h = home(t);
  h.add('a', { events: [event(30 * MIN, { five: [35, HOUR], week: [36, 72 * HOUR] }), event(MIN, { limits: null })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour?.usedPercent, 35);
  assert.equal(j.readingAgeMinutes, 30);
});

test('a reading from before the five-hour reset is no five-hour reading; the weekly one stays', t => {
  const h = home(t);
  h.add('a', { events: [event(2 * HOUR, { five: [23, -HOUR], week: [40, 72 * HOUR] })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour, null);
  assert.equal(j.weekly?.usedPercent, 40);
  const out = meter(h.dir);
  assert.match(out, /five-hour window: no reading .*reset/);
  assert.match(out, /weekly window: +40% used/);
  assert.doesNotMatch(out, /23%|\b0%/);
});

test('a reading older than the hours asked for is not current, however late its resets are, and its age is said', t => {
  const h = home(t);
  h.add('a', { diskAgo: 0, events: [event(26 * HOUR, { five: [5, HOUR], week: [6, 72 * HOUR] })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour, null);
  assert.equal(j.weekly, null);
  const out = meter(h.dir);
  assert.match(out, /no reading/);
  assert.match(out, /26 h/);
  assert.doesNotMatch(out, /% used/);
});

for (const [name, opts] of [
  ['no five-hour window', { week: [40, 72 * HOUR] }],
  ['no weekly window', { five: [23, 2 * HOUR] }],
  ['neither window', {}],
]) {
  test(`a record with ${name}: says no reading, never 0%`, t => {
    const h = home(t);
    h.add('a', { events: [event(MIN, opts)] });
    const out = meter(h.dir);
    if (!opts.five) assert.match(out, /five-hour window: no reading/);
    if (!opts.week) assert.match(out, /weekly window: +no reading/);
    assert.doesNotMatch(out, /\b0%|undefined|null|NaN|Invalid/);
  });
}

test('a window without a used percent or a reset time is no reading', t => {
  const h = home(t);
  const reset = sec(Date.now() + HOUR);
  h.add('a', { events: [event(MIN, { limits: { primary: { window_minutes: 300, resets_at: reset }, secondary: { used_percent: 4, window_minutes: 10080 } } })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour, null);
  assert.equal(j.weekly, null);
});

test('a weekly window recorded in the first place is never shown as the five-hour one', t => {
  const h = home(t);
  h.add('a', { events: [event(MIN, { limits: { primary: { used_percent: 44, window_minutes: 10080, resets_at: sec(Date.now() + 72 * HOUR) }, secondary: null } })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour, null);
  assert.equal(j.weekly?.usedPercent, 44);
});

test('an event without a readable time, or from the future, is never a current reading', t => {
  const h = home(t);
  h.add('bad', { events: [{ ...event(0, { five: [7, HOUR], week: [8, 72 * HOUR] }), timestamp: 'soon' }] });
  h.add('future', { events: [event(-2 * HOUR, { five: [9, HOUR], week: [9, 72 * HOUR] })] });
  const j = json(h.dir);
  assert.equal(j.fiveHour, null);
  assert.equal(j.weekly, null);
});

test('only the end of a large file is read', t => {
  const h = home(t);
  h.add('big', { before: 'x'.repeat(3 * 1024 * 1024) + '\n', diskAgo: 5 * HOUR, events: [event(MIN, { five: [31, HOUR], week: [32, 72 * HOUR] })] });
  assert.equal(json(h.dir).fiveHour?.usedPercent, 31);
});

test('no session files at all: no usage record', t => {
  const h = home(t);
  const j = json(h.dir);
  assert.equal(j.fiveHour, null);
  assert.equal(j.weekly, null);
  assert.match(meter(h.dir), /no usage record/);
});

test('the pace the coordinator shows: a current reading has one, with the same numbers as before', t => {
  const h = home(t);
  h.add('a', { events: [event(MIN, { five: [10, HOUR], week: [95, 72 * HOUR] })] });
  const u = codexPace(h.dir);
  assert.deepEqual([u.fiveHour.used, u.fiveHour.even, u.fiveHour.ahead, u.fiveHour.verdict], [10, 80, -70, 'ok']);
  assert.equal(u.weekly.verdict, 'hold');
});

for (const [name, events] of [
  ['both resets passed', () => [event(2 * HOUR, { five: [1, -HOUR], week: [1, -HOUR] })]],
  ['read 26 hours ago', () => [event(26 * HOUR, { five: [1, HOUR], week: [1, HOUR] })]],
  ['no windows in the record', () => [event(MIN, {})]],
  ['no record', () => []],
]) {
  test(`the pace the coordinator shows is never OK from an old or missing reading: ${name}`, t => {
    const h = home(t);
    h.add('a', { events: events() });
    const u = codexPace(h.dir);
    assert.equal(u.fiveHour, null);
    assert.equal(u.weekly, null);
  });
}

// Audit 2026-12-02 afternoon: Codex's week (88% on 12-01) reset at 10:24 on 12-02, but with no Codex session since, the meter
// said only "no reading" and the coordinator kept Codex on hold all day. A reset that has passed is a fact the record holds.
test('an old record whose weekly reset has passed says when the week reset; still no reading, and the coordinator line does not hold', t => {
  const h = home(t);
  h.add('a', { events: [event(23 * HOUR, { five: [15, -18 * HOUR], week: [88, -2 * HOUR] })] });
  const j = json(h.dir);
  assert.equal(j.weekly, null);
  assert.equal(j.fiveHour, null);
  assert.ok(j.resetSince?.weekly, 'resetSince.weekly is missing');
  assert.match(j.noReading.weekly, /reset at .*nothing recorded since/);
  const out = meter(h.dir);
  assert.match(out, /weekly window: +reset at .*nothing recorded since/);
  assert.doesNotMatch(out, /88%|\b0%/);
  const u = codexPace(h.dir);
  assert.equal(u.weekly, null);
  assert.match(coordinator.usageLine('Codex', u), /week reset at .*: does not hold work/);
});

// Mike, 2026-12-02: "find a way so that Orchestrator consistently know their usage". Antigravity had no meter; `agy usage`
// prints each group's share LEFT and its reset time.
test('Antigravity usage from agy usage: the Gemini group, remaining turned into used, with its pace; a 1970 reset is no reading', () => {
  const now = Date.parse('2026-12-02T18:00:00Z') / 1000;
  const text = 'Gemini Models\tWeekly Limit Remaining\t50%\t2026-12-08T06:04:10Z\nGemini Models\tFive Hour Limit Remaining\t100%\t2026-12-03T00:38:46Z\n' +
    'Claude and GPT models\tWeekly Limit Remaining\t100%\t1970-01-01T00:00:00Z\n';
  const u = coordinator.parseAgyUsage(text, now);
  assert.equal(u.weekly.used, 50);
  assert.equal(u.fiveHour.used, 0);
  assert.match(coordinator.usageLine('Gemini', u), /week 50% used, even pace \d+%.*: (OK|SLOW|HOLD); 5 h 0% used/);
  assert.equal(coordinator.parseAgyUsage('Gemini Models\tWeekly Limit Remaining\t100%\t1970-01-01T00:00:00Z\n', now), null);
  assert.equal(coordinator.parseAgyUsage('', now), null);
});

// Mike, 2026-12-02 about 16:10 (pop-up): "Antigravity can keep running until 95%". 95% used is the hold, and the start
// check refuses an Antigravity start there. Mike, 2026-12-07: "make sure that we are staying within the weekly limits of
// every provider": Gemini's WEEK more than 10 points ahead of even pace is now HOLD too; its 5-hour window stays SLOW.
test('Antigravity: the week ahead of pace holds, the 5-hour window ahead of pace is SLOW; 95% used holds', () => {
  const now = Date.parse('2026-12-02T18:00:00Z') / 1000;
  const line = (left) => `Gemini Models\tWeekly Limit Remaining\t${left}%\t2026-12-08T06:04:10Z\n`;
  const five = (left) => `Gemini Models\tFive Hour Limit Remaining\t${left}%\t2026-12-02T21:00:00Z\n`;
  assert.equal(coordinator.parseAgyUsage(line(80), now).weekly.verdict, 'ok');     // 20% used at about 22% of the week
  assert.equal(coordinator.parseAgyUsage(line(70), now).weekly.verdict, 'slow');   // 30%: up to 10 ahead
  assert.equal(coordinator.parseAgyUsage(line(50), now).weekly.verdict, 'hold');   // 50%: 29 ahead
  assert.equal(coordinator.parseAgyUsage(five(30), now).fiveHour.verdict, 'slow'); // 70% at 40% of the window: SLOW only
  assert.equal(coordinator.parseAgyUsage(five(5), now).fiveHour.verdict, 'hold');  // 95%
  const g = coordinator.parseAgyUsage(line(4), now);
  assert.match(coordinator.startCheck({ live: 1, freeGB: 6, agent: 'antigravity', gemini: g }).reasons.join('|'), /Gemini week at 96% \(limit 95%/);
  assert.match(coordinator.startCheck({ live: 1, freeGB: 6, agent: 'antigravity', gemini: coordinator.parseAgyUsage(line(50), now) }).reasons.join('|'), /Gemini's week is 29 points ahead/);
  assert.equal(coordinator.startCheck({ live: 1, freeGB: 6, agent: 'antigravity', gemini: coordinator.parseAgyUsage(line(80), now) }).ok, true);
  assert.equal(coordinator.startCheck({ live: 1, freeGB: 6, agent: 'antigravity', gemini: coordinator.parseAgyUsage(five(30), now) }).ok, true);
  assert.equal(coordinator.startCheck({ live: 1, freeGB: 6, agent: 'claude', gemini: g }).ok, true);   // Gemini's limit holds only Antigravity
});

test('an old record whose weekly reset is still ahead stays no reading in the coordinator line', t => {
  const h = home(t);
  h.add('a', { events: [event(23 * HOUR, { five: [15, -18 * HOUR], week: [88, 20 * HOUR] })] });
  const j = json(h.dir);
  assert.equal(j.resetSince?.weekly ?? null, null);
  assert.match(coordinator.usageLine('Codex', codexPace(h.dir)), /week no reading/);
});

// Audit 2026-12-07: both Codex workers stopped at 10:05 on "You've hit your usage limit ... try again at 1:35 PM" while the
// meter (5 h 21% at 09:56) then said only "no reading": the refusal record has no windows, and nothing read the error.
function limitHit(ago, until) {
  return { timestamp: new Date(Date.now() - ago).toISOString(), payload: { type: 'task_complete',
    error: { message: `You’ve hit your usage limit. Upgrade to Pro (https://chatgpt.com/explore/pro), visit https://chatgpt.com/settings/usage to purchase more credits or try again at ${until}.`, codex_error_info: 'usage_limit_exceeded' } } };
}
const clockIn = ms => new Date(Date.now() + ms).toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });
test('a usage-limit refusal is read as the limit reached until the time Codex names', t => {
  const h = home(t);
  h.add('a', { events: [event(30 * MIN, { five: [21, 3 * HOUR], week: [19, 72 * HOUR] }), limitHit(5 * MIN, clockIn(2 * HOUR))] });
  const j = json(h.dir);
  assert.ok(j.limitReached, 'limitReached is set');
  assert.ok(Math.abs(Date.parse(j.limitReached.until) - (Date.now() + 2 * HOUR)) < 2 * MIN);
  assert.match(meter(h.dir), /usage limit reached/i);
  const u = codexPace(h.dir);
  assert.ok(u.limitReached);
  assert.match(coordinator.usageLine('Codex', u), /LIMIT REACHED.*HOLD/);
  const s = coordinator.startCheck({ agent: 'codex', codex: u });
  assert.equal(s.ok, false);
  assert.match(s.reasons.join(' '), /Codex/);
  assert.equal(coordinator.startCheck({ agent: 'claude', codex: u }).ok, true);   // only Codex starts wait
});
test('a usage-limit refusal whose time has passed holds nothing', t => {
  const h = home(t);
  h.add('a', { events: [limitHit(3 * HOUR, clockIn(-HOUR))] });
  assert.equal(json(h.dir).limitReached, null);
});

// Mike, 2026-12-07: "Can we be sure that this process is remembered and works even if I switch accounts?" Each Codex session
// file names the account that wrote it (session_meta creator_account_id) and auth.json the account signed in now. Before
// this, an old account's "limit reached" or far-ahead week held the new account, and a held provider writes no new
// reading, so the hold could never clear by itself.
test('after a switch of Codex account, the old account’s readings and limit do not count', t => {
  const h = home(t);
  h.add('old', { account: 'acct-old', events: [event(20 * MIN, { five: [80, 2 * HOUR], week: [85, 72 * HOUR] }), limitHit(10 * MIN, clockIn(2 * HOUR))] });
  h.signIn('acct-old');
  assert.ok(json(h.dir).limitReached, 'the signed-in account still sees its own limit');
  h.signIn('acct-new');
  let j = json(h.dir);
  assert.equal(j.limitReached, null);
  assert.equal(j.weekly, null);
  assert.match(j.noReading.weekly, /no usage record/);
  assert.equal(coordinator.startCheck({ agent: 'codex', codex: codexPace(h.dir) }).ok, true);
  h.add('new', { account: 'acct-new', events: [event(5 * MIN, { five: [10, 3 * HOUR], week: [7, 100 * HOUR] })] });
  j = json(h.dir);
  assert.equal(j.weekly?.usedPercent, 7);
  assert.equal(j.account, 'acct-new'.slice(0, 8));
  // a session file of the old format (no account named) still counts, and with no auth.json everything counts as before
  fs.rmSync(path.join(h.dir, 'auth.json'));
  assert.ok(json(h.dir).limitReached);
});
