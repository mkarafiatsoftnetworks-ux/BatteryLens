// node --test tests/claude-usage.test.mjs   Claude usage per account (Mike, 2026-12-04: "Can we fix it so that claude can
// see the usage on this account and tell between accounts?"). He switched the Claude account in Orca that morning; every
// session is an Orca chat, which runs no status line, so the only usage file was the old account's, three days old.
// dev-setup/claude-usage.mjs reads each account on this PC and asks Anthropic's usage address with that account's token.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { configDirs, readAccount, parseUsage, freshEntry } from '../../dev-setup/claude-usage.mjs';
import { claudeFromAccounts, usageLine } from '../../dev-setup/limits.mjs';

test('every Claude account on this PC: the home folder and each Orca profile, the current one marked', () => {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'cu-'));
  const prof = path.join(home, 'AppData', 'Roaming', 'orca', 'claude-profiles', 'p1', 'home');
  fs.mkdirSync(prof, { recursive: true });
  fs.mkdirSync(path.join(home, '.claude'));
  const dirs = configDirs(home, prof);
  assert.deepEqual(dirs.map(d => [path.basename(path.dirname(d.dir)) === 'p1' ? 'profile' : 'home', d.current]), [['home', false], ['profile', true]]);
  assert.equal(dirs[0].claudeJson, path.join(home, '.claude.json'));   // the default folder keeps it beside, a profile inside
  assert.equal(dirs[1].claudeJson, path.join(prof, '.claude.json'));
  assert.equal(configDirs(home, null)[0].current, true);                 // no CLAUDE_CONFIG_DIR: the home folder is current
});

test('an account is named by a short id and its plan, never by its email', () => {
  const a = readAccount({ oauthAccount: { accountUuid: 'b44750d8-1111-2222', emailAddress: 'x@y.z', organizationType: 'claude_pro' } },
    { claudeAiOauth: { accessToken: 't', expiresAt: 2000 } }, 1000);
  assert.deepEqual({ id: a.id, short: a.short, plan: a.plan, token: a.token, expired: a.expired }, { id: 'b44750d8-1111-2222', short: 'b44750d8', plan: 'pro', token: 't', expired: false });
  assert.doesNotMatch(JSON.stringify({ ...a, token: null }), /x@y\.z/);
  assert.equal(readAccount({ oauthAccount: { accountUuid: 'a' } }, { claudeAiOauth: { accessToken: 't', expiresAt: 500 } }, 1000).expired, true);
  assert.equal(readAccount({}, {}, 1000), null);
});

test('the usage reply becomes the windows the coordinator uses (percent, reset in unix seconds)', () => {
  const r = parseUsage({ five_hour: { utilization: 38, resets_at: '2026-12-04T19:30:00.372750+00:00' }, seven_day: { utilization: 5, resets_at: '2026-12-09T20:00:00+00:00' }, seven_day_opus: null });
  assert.deepEqual(r, { five_hour: { used_percentage: 38, resets_at: Date.parse('2026-12-04T19:30:00.372Z') / 1000 }, seven_day: { used_percentage: 5, resets_at: Date.parse('2026-12-09T20:00:00Z') / 1000 } });
  assert.equal(parseUsage({ error: 'x' }), null);
});

test('a kept reading is reused for 5 minutes, then asked again', () => {
  const now = Date.parse('2026-12-04T15:00:00Z');
  assert.ok(freshEntry({ readAt: now - 4 * 60000, five_hour: {} }, now));
  assert.equal(freshEntry({ readAt: now - 6 * 60000, five_hour: {} }, now), false);
  assert.equal(freshEntry(null, now), false);
});

test('the coordinator paces the current account and lists the others, each by id and plan', () => {
  const nowMs = Date.parse('2026-12-04T15:00:00Z');
  const accounts = [
    { short: '77c0e698', plan: 'max', current: false, readAt: nowMs - 60000, reading: { five_hour: { used_percentage: 0, resets_at: nowMs / 1000 + 3600 }, seven_day: { used_percentage: 100, resets_at: Date.parse('2026-12-06T12:00:00Z') / 1000 } } },
    { short: 'b44750d8', plan: 'pro', current: true, readAt: nowMs - 60000, reading: { five_hour: { used_percentage: 38, resets_at: Date.parse('2026-12-04T19:30:00Z') / 1000 }, seven_day: { used_percentage: 5, resets_at: Date.parse('2026-12-09T20:00:00Z') / 1000 } } },
  ];
  const r = claudeFromAccounts(accounts, nowMs);
  assert.equal(r.claude.fiveHour.used, 38);
  assert.equal(r.claude.weekly.used, 5);
  assert.match(usageLine('Claude', r.claude), /^- Claude \(account b44750d8, pro; from Anthropic\): week 5% used/);
  assert.equal(r.others.length, 1);
  assert.match(r.others[0], /other account 77c0e698 \(max\), not in use: week 100% used/);
  // the current account has no reading (expired token, no network): null, so the status-line file is the fallback
  assert.equal(claudeFromAccounts([{ ...accounts[1], reading: null, why: 'token expired' }], nowMs).claude, null);
});

// Real run 2026-12-04: the old account (week at 100%) had no running 5-hour window; Anthropic sent resets_at null and the
// line read "resets Invalid Date".
test('a window with no reset time keeps its percent and has no reset', () => {
  const r = parseUsage({ five_hour: { utilization: 0, resets_at: null }, seven_day: { utilization: 100, resets_at: '2026-12-06T12:00:00Z' } });
  assert.deepEqual(r.five_hour, { used_percentage: 0, resets_at: null });
});

test('the plan of the account in use is read from local files only (no network)', async () => {
  const { currentPlan } = await import('../../dev-setup/claude-usage.mjs');
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'cp-'));
  const prof = path.join(home, 'AppData', 'Roaming', 'orca', 'claude-profiles', 'p1', 'home');
  fs.mkdirSync(prof, { recursive: true });
  fs.writeFileSync(path.join(prof, '.claude.json'), JSON.stringify({ oauthAccount: { accountUuid: 'b4', organizationType: 'claude_pro' } }));
  fs.writeFileSync(path.join(home, '.claude.json'), JSON.stringify({ oauthAccount: { accountUuid: '77', organizationType: 'claude_max' } }));
  assert.equal(currentPlan(home, prof), 'pro');
  assert.equal(currentPlan(home, null), 'max');
  assert.equal(currentPlan(fs.mkdtempSync(path.join(os.tmpdir(), 'cp0-')), null), null);
});
