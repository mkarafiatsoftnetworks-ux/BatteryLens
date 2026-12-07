// dev-setup/limits.mjs: Mike's limits for a worker start, copied from Shop Tools (same cases as its orca-coordinator tests).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { startCheck, pace, LIMITS } from '../../dev-setup/limits.mjs';

test('the computer limits: 4 workers, 3 GB free memory, Claude 5-hour window under 90%', () => {
  const fine = { live: 1, freeGB: 6, claude5h: { used: 40, even: 50, ahead: -10, hoursLeft: 2 } };
  assert.deepEqual(startCheck(fine), { ok: true, reasons: [] });
  assert.match(startCheck({ ...fine, live: 4 }).reasons.join('|'), /4 workers/);
  assert.match(startCheck({ ...fine, freeGB: 2.4 }).reasons.join('|'), /2\.4 GB free/);
  assert.match(startCheck({ ...fine, claude5h: { used: 91, even: 95, ahead: -4, hoursLeft: 0.2 } }).reasons.join('|'), /91%/);
  assert.equal(startCheck({ ...fine, claude5h: { used: 98, hoursLeft: 0 } }).ok, true);   // an ended window holds nothing
});

// Mike, 2026-12-07 11:30: "Make sure we stay within our limit" (Max account at 84%, 24 ahead): every plan.
test('a Claude start waits while the 5-hour window is more than 10 points ahead of even pace, on any plan', () => {
  const fast = { used: 84, even: 60, ahead: 24, hoursLeft: 2 };
  assert.match(startCheck({ plan: 'max', claude5h: fast }).reasons.join(' '), /24 points ahead/);
  assert.equal(startCheck({ plan: 'max', claude5h: fast, agent: 'antigravity' }).ok, true);
});

// Mike, 2026-12-07 11:05: "make sure that we are staying within the weekly limits of every provider".
test('a start waits while its own provider’s week is more than 10 points ahead of even pace', () => {
  const week = { used: 60, even: 40, ahead: 20, hoursLeft: 100 };
  assert.match(startCheck({ claudeWeek: week }).reasons.join(' '), /Claude's week is 20 points ahead/);
  assert.match(startCheck({ agent: 'codex', codex: { weekly: week } }).reasons.join(' '), /Codex's week/);
  assert.match(startCheck({ agent: 'antigravity', gemini: { weekly: week } }).reasons.join(' '), /Gemini's week/);
  assert.equal(startCheck({ agent: 'codex', claudeWeek: week }).ok, true);
});

test('pace: even pace is the share of the window gone; more than 10 ahead is HOLD', () => {
  const now = 1_000_000;
  const p = pace(60, now + 3600, 5 * 3600, now);   // 4 of 5 hours gone: even 80
  assert.equal(p.even, 80);
  assert.equal(p.verdict, 'ok');
  assert.equal(pace(95, now + 4 * 3600, 5 * 3600, now).verdict, 'hold');
  assert.ok(LIMITS.some(l => /every provider/.test(l)));
});
