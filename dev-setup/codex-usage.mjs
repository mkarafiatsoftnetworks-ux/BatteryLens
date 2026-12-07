#!/usr/bin/env node
// Codex usage meter (Mike, 2026-11-24: "watch the codex usage ... a similar monitor system that claude does for context and
// hourly usage and weekly usage"). Reads what Codex itself records in its session files (~/.codex/sessions/YYYY/MM/DD/
// rollout-*.jsonl, the "token_count" events): the five-hour and weekly rate-limit windows of the plan, and each recent
// session's context (its last request's input tokens against the model's context window). Read-only; no network.
//   node dev-setup/codex-usage.mjs            plain lines for a person or a coordinator
//   node dev-setup/codex-usage.mjs --json     the same as JSON
//   node dev-setup/codex-usage.mjs --hours 6  readings and sessions from the last 6 hours (default 3)
// A reading's time is the time inside its event, never the file's date on disk (2026-12-01: a file dated 04:57 held an event
// from 10:12). A window has a reading only when its event is at most --hours old and its reset is still ahead; otherwise it
// is null and the text says why. Nothing is filled in.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const argv = process.argv.slice(2);
const asJson = argv.includes('--json');
const hi = argv.indexOf('--hours');
const hours = hi >= 0 ? Number(argv[hi + 1]) || 3 : 3;
const codexHome = process.env.CODEX_HOME || path.join(os.homedir(), '.codex');
const root = path.join(codexHome, 'sessions');
// The account Codex is signed in to now (auth.json tokens.account_id; only that field is read, never a token). Mike, 2026-12-07:
// "Can we be sure that this process is remembered and works even if I switch accounts?" A session file written by another
// account does not count: its limit or far-ahead week would hold the new account, and a held provider writes no new reading.
// null (no auth.json, or no id in it): every file counts, as before.
const account = (() => { try { return JSON.parse(fs.readFileSync(path.join(codexHome, 'auth.json'), 'utf8'))?.tokens?.account_id || null; } catch { return null; } })();
const now = Date.now();
const CLOCK_SLACK = 5 * 60000;   // an event a little ahead of this PC's clock still counts; a later one does not

// Every session file in the day folders of today and the two days before (they cover a long night).
function sessionFiles() {
  const out = [];
  for (let d = 0; d < 3; d++) {
    const t = new Date(now - d * 86400000);
    const dir = path.join(root, String(t.getFullYear()), String(t.getMonth() + 1).padStart(2, '0'), String(t.getDate()).padStart(2, '0'));
    let names = [];
    try { names = fs.readdirSync(dir); } catch { continue; }
    for (const n of names) if (/^rollout-.*\.jsonl$/.test(n)) out.push(path.join(dir, n));
  }
  return out;
}

// The time a usage-limit refusal names ("try again at 1:35 PM") as ms: the first such clock time after the refusal; a full
// date is read as written; null when the message names no time it can read.
function untilFrom(msg, at) {
  const m = String(msg || '').match(/try again at (.+?)\.?\s*$/i);
  if (!m) return null;
  const t = m[1].trim().match(/^(\d{1,2}):(\d{2})\s*([AP]M)$/i);
  if (!t) { const d = Date.parse(m[1].replace(/(\d+)(st|nd|rd|th)\b/, '$1')); return Number.isFinite(d) ? d : null; }
  const d = new Date(at);
  d.setHours((Number(t[1]) % 12) + (/p/i.test(t[3]) ? 12 : 0), Number(t[2]), 0, 0);
  if (d.getTime() < at - 60000) d.setDate(d.getDate() + 1);
  return d.getTime();
}

// From the end of one file (these files grow large): its last token_count event, its last one that carries limits, and the
// session's folder from its start. Times are ms, or null when the event's own time cannot be read.
function readEnd(f) {
  const { size, mtimeMs } = fs.statSync(f);
  const fd = fs.openSync(f, 'r');
  const len = Math.min(size, 512 * 1024);
  const buf = Buffer.alloc(len);
  fs.readSync(fd, buf, 0, len, size - len);
  const head = Buffer.alloc(Math.min(size, 8192));
  fs.readSync(fd, head, 0, head.length, 0);
  fs.closeSync(fd);
  const top = head.toString('utf8');
  const out = { file: f, modified: mtimeMs, cwd: (top.match(/"cwd":"([^"]*)"/) || [])[1] || '', account: (top.match(/"creator_account_id":"([^"]*)"/) || [])[1] || null, last: null, limits: null };
  for (const l of buf.toString('utf8').split('\n').reverse()) {
    if (!out.limitHit && l.includes('usage_limit_exceeded')) {   // the refusal "... try again at 1:35 PM." (audit 2026-12-07)
      try {
        const e = JSON.parse(l), at = Date.parse(e.timestamp);
        const until = Number.isFinite(at) ? untilFrom(e?.payload?.error?.message, at) : null;
        if (until) out.limitHit = { at, until };
      } catch { /* a line cut by the read window */ }
    }
    if (!l.includes('"token_count"')) continue;
    let e;
    try { e = JSON.parse(l); } catch { continue; }   // a line cut by the read window
    if (e?.payload?.type !== 'token_count') continue;
    const at = Date.parse(e.timestamp);
    const time = Number.isFinite(at) && at <= now + CLOCK_SLACK ? at : null;
    out.last ||= { at: time, info: e.payload.info };
    if (e.payload.rate_limits && time != null) { out.limits = { at: time, ...e.payload.rate_limits }; break; }
  }
  return out;
}

const clock = s => new Date(s * 1000).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
const age = ms => { const m = Math.max(0, Math.round(ms / 60000)); return m < 60 ? `${m} min` : `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}`; };

const files = sessionFiles().flatMap(f => { try { return [readEnd(f)]; } catch { return []; } })   // a file that went away meanwhile
  .filter(x => !account || !x.account || x.account === account);   // another account's session: not this account's usage
const newest = files.map(x => x.limits).filter(Boolean).sort((a, b) => b.at - a.at)[0] || null;
const recent = !!newest && now - newest.at <= hours * 3600000;
// the newest usage-limit refusal whose named time is still ahead: Codex refuses every request until then
const limitHit = files.map(x => x.limitHit).filter(x => x && x.until > now).sort((a, b) => b.at - a.at)[0] || null;

// One window of the newest record: { reading } or { why } there is none. A record says each window's length; one that says
// another length (a plan with only a weekly window records it first) is not this window.
function windowOf(minutes, place) {
  if (!newest) return { why: 'no usage record' };
  const all = [newest.primary, newest.secondary];
  const w = all.find(x => x && x.window_minutes === minutes) || (all[place] && all[place].window_minutes == null ? all[place] : null);
  if (!w) return { why: 'the newest record has no such window' };
  if (typeof w.used_percent !== 'number' || typeof w.resets_at !== 'number') return { why: 'the newest record has no used percent or no reset time for it' };
  // A reset that has passed is told as such (audit 2026-12-02: "no reading" after Codex's week had reset kept it on hold all
  // day). Still no reading: the new window's use is not known, only that nothing was recorded since.
  if (w.resets_at * 1000 <= now) {
    const why = recent ? `the newest record is from before its reset at ${clock(w.resets_at)}`
      : `reset at ${new Date(w.resets_at * 1000).toLocaleString()} after the newest record; nothing recorded since`;
    return { why, resetAt: w.resets_at };
  }
  if (!recent) return { why: `the newest record is ${age(now - newest.at)} old` };
  return { reading: { usedPercent: w.used_percent, resetsAt: w.resets_at, resetsAtLocal: clock(w.resets_at) } };
}
const five = windowOf(300, 0);
const week = windowOf(10080, 1);

// A session without a readable event yet (just started) counts by its file's date.
const activeAt = x => x.last?.at ?? x.modified;
const sessions = files.filter(x => now - activeAt(x) <= hours * 3600000).sort((a, b) => activeAt(b) - activeAt(a));
const result = {
  readAt: new Date(now).toISOString(),
  account: account ? account.slice(0, 8) : null,
  fiveHour: five.reading || null,
  weekly: week.reading || null,
  limitsFrom: newest ? new Date(newest.at).toISOString() : null,
  limitReached: limitHit ? { at: new Date(limitHit.at).toISOString(), until: new Date(limitHit.until).toISOString() } : null,
  readingAgeMinutes: newest ? Math.max(0, Math.round((now - newest.at) / 60000)) : null,
  noReading: { fiveHour: five.why || null, weekly: week.why || null },
  resetSince: { fiveHour: five.resetAt ? new Date(five.resetAt * 1000).toISOString() : null, weekly: week.resetAt ? new Date(week.resetAt * 1000).toISOString() : null },
  sessions: sessions.map(s => {
    const info = s.last?.info;
    const ctx = info && info.last_token_usage ? info.last_token_usage.input_tokens : null;
    const win = info ? info.model_context_window : null;
    return { folder: s.cwd, lastActive: new Date(activeAt(s)).toISOString(), contextTokens: ctx, contextWindow: win, contextPercent: ctx && win ? Math.round((ctx / win) * 100) : null };
  }),
};

if (!asJson && limitHit) console.log(`Codex usage limit reached at ${new Date(limitHit.at).toLocaleTimeString()}: every request is refused until ${new Date(limitHit.until).toLocaleString()}.`);
if (asJson) {
  console.log(JSON.stringify(result, null, 2));
} else if (!recent) {
  const old = newest ? ` The newest one is ${age(now - newest.at)} old, so there is no reading.` : ' There is no reading.';
  console.log(`Codex usage: no usage record in the last ${hours} h (${files.length} session file(s) found under ${root}).${old}`);
  if (result.resetSince.weekly) console.log(`Codex weekly window:    ${week.why}`);
  if (result.resetSince.fiveHour) console.log(`Codex five-hour window: ${five.why}`);
} else {
  const line = (label, w, resets) => console.log(`${label} ${w.reading ? `${w.reading.usedPercent}% used, resets ${resets(w.reading)}` : `no reading (${w.why})`}`);
  line('Codex five-hour window:', five, r => r.resetsAtLocal);
  line('Codex weekly window:   ', week, r => new Date(r.resetsAt * 1000).toLocaleString());
  console.log(`(as of ${new Date(newest.at).toLocaleTimeString()}, ${age(now - newest.at)} ago, the newest Codex request)`);
  for (const s of result.sessions) {
    const k = n => (n == null ? '?' : Math.round(n / 1000) + 'K');
    console.log(`  ${path.basename(s.folder) || '?'}: context ${k(s.contextTokens)} of ${k(s.contextWindow)}${s.contextPercent != null ? ` (${s.contextPercent}%)` : ''}, last active ${new Date(s.lastActive).toLocaleTimeString()}`);
  }
}
