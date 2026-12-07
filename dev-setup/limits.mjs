#!/usr/bin/env node
// Mike's limits for starting a worker, and every provider's usage pace. Copied word for word from Shop Tools
// (shop-tools dev-setup/orca-coordinator.mjs, 2026-12-07 commit 6a1f5829) so BatteryLens workers obey the same limits:
// they are limits of this computer and of the accounts, shared by every project. A limit Mike changes is changed in both.
//   node dev-setup/limits.mjs --agent claude|codex|antigravity   usage lines, the limits and START CHECK: OK or HOLD
//   node dev-setup/limits.mjs --json                             the same as JSON (dev-setup/worker-start.mjs reads it)
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { currentPlan } from './claude-usage.mjs';

const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

// --- Mike's limits for starting a worker: their one home (audit 2026-12-02; they were echo lines in each coordinator's
// scratchpad prestart.sh). `--prestart` prints them and checks them before every worker start, on any provider.
export const LIMITS = [
  'At most 4 workers at once on this computer (Mike, 2026-11-23: "3 to 4 at once", never more than 10).',
  'On a Claude Pro account (the check names the account in use): at most 2 Claude workers at once, the other places go to Codex or Antigravity; Claude starts stop at 70% of the 5-hour window so the coordinator keeps 30%, and wait while that window is more than 10 points ahead of an even pace so it lasts to its reset; Claude workers are Sonnet, Opus only with --why-opus, no Fable workers; the coordinator stays Opus Medium. A Max account keeps 90% and Opus as before (Mike, 2026-12-04, pop-up).',
  'Claude workers start only while Claude\'s 5-hour window is under 90% used (Mike, 2026-12-01: "You can use up to 90% usage on claude") and, on every plan, only while that window is not more than 10 points ahead of an even pace (Mike, 2026-12-07 11:30, Max account at 84%: "Make sure we stay within our limit"); a reading from an ended window ("resets in 0 h") does not hold work (Mike, 2026-12-02).',
  'Every provider\'s week lasts to its reset: a start on Claude, Codex or Antigravity waits while that provider\'s WEEK is more than 10 points ahead of an even pace, and goes to a provider that is not (Mike, 2026-12-07: "make sure that we are staying within the weekly limits of every provider. The usage should last the full duration of the rated limits"; this replaces "Claude\'s weekly HOLD by pace does not block", 2026-11-25). Saving measures never lower a model or effort (Mike, 2026-12-02 09:07).',
  'Codex is held at 90% of its week; never work around any provider\'s limit (Mike, 2026-11-24).',
  'Antigravity (Gemini) keeps running until 95% of its week or 5-hour window; its 5-hour window ahead of pace is SLOW, not HOLD (Mike, 2026-12-02: "Antigravity can keep running until 95%"); its week follows the weekly pace rule above (Mike, 2026-12-07).',
  'A worker starts only with 3 GB of free physical memory (Mike, 2026-12-01: "when a worker doesnt have a certain amount of ram dedicated to it, it doesnt do its task"); run node dev-setup/orphans.mjs --apply first and tell Mike when memory holds work.',
  'A free place goes to: 1 a fix or check a review asked for, 2 a review, 3 release work, 4 a new build, 5 a concept (Mike, 2026-12-01).',
];
const MAX_WORKERS = 4, CLAUDE_5H_MAX = 90, MIN_FREE_GB = 3, GEMINI_MAX = 95, CODEX_WEEK_MAX = 90, WEEK_AHEAD_MAX = 10;
// Mike, 2026-12-04 (pop-up), Claude Pro account in Orca: 2 Claude workers at once, Claude starts stop at 70% of the 5-hour window
const PRO = { claudeWorkers: 2, claude5hMax: 70 };

/** Whether one more worker may start: {ok, reasons}. live = workers running; freeGB = free physical memory (null: no reading);
 *  claude5h / claudeWeek = pace() of Claude's 5-hour window and week; agent = the new worker's agent (claude by default). */
export function startCheck({ live = 0, liveClaude = 0, freeGB = null, claude5h = null, claudeWeek = null, agent = 'claude', gemini = null, plan = null, codex = null }) {
  const reasons = [];
  // Mike, 2026-12-07 ~11:05: "make sure that we are staying within the weekly limits of every provider. The usage should last
  // the full duration of the rated limits": a provider whose week runs more than 10 points ahead of even pace starts nothing new
  const prov = /^codex/i.test(agent) ? 'codex' : /^(antigravity|agy|gemini)/i.test(agent) ? 'gemini' : 'claude';
  const NAME = { claude: 'Claude', codex: 'Codex', gemini: 'Gemini' }[prov];
  const OTHERS = { claude: 'Codex or Antigravity', codex: 'Claude or Antigravity', gemini: 'Claude or Codex' }[prov];
  const week = { claude: claudeWeek, codex: codex?.weekly, gemini: gemini?.weekly }[prov];
  if (week && week.hoursLeft > 0 && week.ahead > WEEK_AHEAD_MAX && process.env.SHOP_PACE_OK !== '1') reasons.push(`${NAME}'s week is ${week.ahead} points ahead of an even pace (${week.used}% used, ${week.even}% of the week gone, Mike 2026-12-07): at this rate it runs out before its reset in ${week.hoursLeft} h; start this one on ${OTHERS}, or wait`);
  if (prov === 'codex' && week && week.hoursLeft > 0 && week.used >= CODEX_WEEK_MAX) reasons.push(`Codex week at ${week.used}% (limit ${CODEX_WEEK_MAX}%, Mike 2026-11-24), resets in ${week.hoursLeft} h`);
  // audit 2026-12-07: two Codex workers stopped at 10:05 on "You've hit your usage limit ... try again at 1:35 PM"
  if (/^codex/i.test(agent) && codex?.limitReached) reasons.push(`Codex refuses every request until ${new Date(codex.limitReached.until).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })} (usage limit reached): start this one on Claude or Antigravity`);
  const pro = plan === 'pro', fiveMax = pro && process.env.SHOP_PACE_OK !== '1' ? PRO.claude5hMax : CLAUDE_5H_MAX, onPro = pro ? ' on the Pro account, Mike 2026-12-04' : '';
  if (agent === 'claude' && pro && liveClaude >= PRO.claudeWorkers) reasons.push(`${liveClaude} Claude workers already running (limit ${PRO.claudeWorkers}${onPro}): start this one on Codex or Antigravity, or wait`);
  if (/^(antigravity|agy|gemini)/i.test(agent)) for (const [lbl, p] of [['week', gemini?.weekly], ['5-hour window', gemini?.fiveHour]])
    if (p && p.hoursLeft > 0 && p.used >= GEMINI_MAX) reasons.push(`Gemini ${lbl} at ${p.used}% (limit ${GEMINI_MAX}%, Mike 2026-12-02), resets in ${p.hoursLeft} h`);
  if (live >= MAX_WORKERS) reasons.push(`${live} workers already running (limit ${MAX_WORKERS})`);
  // Mike, 2026-12-04 10:30: "on this pro account it lasts the full duration": on Pro a Claude start waits while the 5-hour window runs ahead of even pace
  // SHOP_PACE_OK=1 for ONE start Mike allowed in the chat past this pace hold (Mike, 2026-12-04 17:25: "allow the claude worker"); it also lifts the Pro 70% cap to the 90% line for that start
  // Mike, 2026-12-07 11:30 (Max account at 84%, 24 ahead, the check still said OK): "Make sure we stay within our limit": every plan
  if (agent === 'claude' && claude5h && claude5h.hoursLeft > 0 && claude5h.ahead > 10 && process.env.SHOP_PACE_OK !== '1') reasons.push(`Claude's 5-hour window is ${claude5h.ahead} points ahead of an even pace (${claude5h.used}% used, ${claude5h.even}% of the window gone${onPro}): at this rate it runs out before its reset in ${claude5h.hoursLeft} h; start this one on Codex or Antigravity, or wait`);
  if (freeGB != null && freeGB < MIN_FREE_GB) reasons.push(`${freeGB} GB free physical memory (limit ${MIN_FREE_GB} GB): run node dev-setup/orphans.mjs --apply and tell Mike`);
  if (agent === 'claude' && claude5h && claude5h.hoursLeft > 0 && claude5h.used >= fiveMax) reasons.push(`Claude's 5-hour window is at ${claude5h.used}% (limit ${fiveMax}%${onPro}), resets in ${claude5h.hoursLeft} h`);
  return { ok: reasons.length === 0, reasons };
}


/** Free physical memory in GB, the browser checks running, and whether the screen is locked (Windows). Nulls where unknown. */
export function memory() {
  const out = { freeGB: Math.round(os.freemem() / 1073741824 * 10) / 10, checks: null, locked: null };
  try {
    if (process.platform === 'win32') {
      const ps = "$c=@(Get-CimInstance Win32_Process -Filter \"Name='node.exe'\" | ?{$_.CommandLine -match 'check\\.mjs'}).Count; $l=[bool](Get-Process LogonUI -EA SilentlyContinue); \"$c $l\"";
      const r = spawnSync('powershell.exe', ['-NoProfile', '-Command', ps], { encoding: 'utf8', timeout: 15000, windowsHide: true });
      const [c, l] = (r.stdout || '').trim().split(/\s+/);
      if (c !== undefined && c !== '') { out.checks = Number(c); out.locked = l === 'True'; }
    } else {
      const r = spawnSync('ps', ['-eo', 'args'], { encoding: 'utf8', timeout: 5000, windowsHide: true });
      if (r.stdout) out.checks = r.stdout.split('\n').filter(l => /node .*check\.mjs/.test(l)).length;
    }
  } catch { /* the free memory figure still counts */ }
  return out;
}


/**
 * Pace of one usage window (Mike, 2026-11-24: "distribute work amongst workers in a way that ensures we will always have
 * usage available within the limits of every provider"). used = percent used; resetsAt = unix seconds; windowSec = its
 * length. Even pace = the share of the window already gone. ahead = used − even (points); > 0 means the budget runs out
 * before the reset at this rate. Verdicts: 'ok' (at or under pace), 'slow' (up to 10 points ahead: prefer other providers
 * and smaller models), 'hold' (more than 10 ahead, or 90 %+ used: start nothing new on it).
 */
export function pace(used, resetsAt, windowSec, nowSec = Date.now() / 1000, { holdAt = 90, paceHolds = true } = {}) {
  if (used == null || !resetsAt) return null;
  const left = Math.max(0, resetsAt - nowSec);
  const even = Math.round(Math.min(100, Math.max(0, (1 - left / windowSec) * 100)));
  const ahead = Math.round(used - even);
  const verdict = used >= holdAt || (paceHolds && ahead > 10) ? 'hold' : ahead > 0 ? 'slow' : 'ok';
  return { used: Math.round(used), even, ahead, verdict, hoursLeft: Math.round(left / 360) / 10 };
}

/** Codex's windows from dev-setup/codex-usage.mjs, each with its pace; a window the meter has no current reading for is null. */
export function codexUsage() {
  const c = spawnSync(process.execPath, [path.join(repo, 'dev-setup', 'codex-usage.mjs'), '--json'], { encoding: 'utf8', timeout: 20000, windowsHide: true });
  try {
    const j = JSON.parse(c.stdout);
    return { fiveHour: pace(j.fiveHour?.usedPercent, j.fiveHour?.resetsAt, 5 * 3600), weekly: pace(j.weekly?.usedPercent, j.weekly?.resetsAt, 7 * 86400), readAt: j.readAt,
      resetSince: { fiveHour: j.resetSince?.fiveHour || null, weekly: j.resetSince?.weekly || null }, limitReached: j.limitReached || null };
  } catch { return null; }
}

/**
 * The reading to trust for one usage window ({used_percentage, resets_at}). Every Claude session writes its own
 * last-known limits to the same heartbeat file, so a waiting session can put back an old, lower figure (2026-12-01:
 * 96% became 87% three minutes later). Inside one window the highest figure wins; a reading from an older window is
 * ignored; a later window starts fresh. Reset times within 5 minutes of each other are the same window.
 */
export function highestReading(kept, now) {
  const ok = r => r && r.used_percentage != null && r.resets_at;
  if (!ok(now)) return ok(kept) ? kept : null;
  if (!ok(kept)) return now;
  const later = now.resets_at - kept.resets_at;
  if (later > 300) return now;
  if (later < -300) return kept;
  return now.used_percentage >= kept.used_percentage ? now : kept;
}

/** Antigravity's Gemini windows from `agy usage` text (share LEFT and reset time per line); null when nothing is read.
 *  Mike, 2026-12-02: "find a way so that Orchestrator consistently know their usage". A 1970 reset means no window. */
export function parseAgyUsage(text, nowSec = Date.now() / 1000) {
  const win = kind => {
    const m = String(text || '').match(new RegExp(`^Gemini Models\\t${kind} Limit Remaining\\t(\\d+)%\\t(\\S+)`, 'm'));
    const reset = m && Date.parse(m[2]) / 1000;
    return m && reset > nowSec ? { left: Number(m[1]), reset } : null;
  };
  const w = win('Weekly'), f = win('Five Hour');
  if (!w && !f) return null;
  // Mike, 2026-12-02 (pop-up): "Antigravity can keep running until 95%": its 5-hour window ahead of pace is SLOW, never HOLD;
  // Mike, 2026-12-07: "staying within the weekly limits of every provider": its week more than 10 ahead of even pace holds
  return { weekly: w && pace(100 - w.left, w.reset, 7 * 86400, nowSec, { holdAt: GEMINI_MAX }),
    fiveHour: f && pace(100 - f.left, f.reset, 5 * 3600, nowSec, { holdAt: GEMINI_MAX, paceHolds: false }) };
}

function geminiUsage() {
  const r = spawnSync(process.platform === 'win32' ? 'agy.exe' : 'agy', ['usage'], { encoding: 'utf8', timeout: 30000, windowsHide: true });
  return parseAgyUsage(r.stdout);
}

/** One provider's line under "Usage pace". A window whose reset passed after its last record does not hold work (audit
 *  2026-12-02: Codex sat on hold all day after its week had reset, because the meter only said "no reading"). */
export function usageLine(name, u) {
  if (!u) return `- ${name}: no reading`;
  if (u.limitReached) return `- ${name}: LIMIT REACHED at ${new Date(u.limitReached.at).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })}, every request refused until ${new Date(u.limitReached.until).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })}: HOLD, start nothing on it and move its stopped workers`;
  if (u.stale) return `- ${name}${u.account ? ` (account ${u.account})` : ''}: no current reading (${u.stale}): does not hold work or set saving mode`;
  const at = iso => new Date(iso).toLocaleString([], { weekday: 'short', hour: '2-digit', minute: '2-digit' });
  const w = (lbl, p, reset) => p && p.hoursLeft === 0 ? `${lbl} window ended (old reading ${p.used}%): does not hold work, the next reading is current`
    : p ? `${lbl} ${p.used}% used, even pace ${p.even}% (${p.ahead > 0 ? '+' : ''}${p.ahead}), resets in ${p.hoursLeft} h: ${p.verdict.toUpperCase()}`
    : reset ? `${lbl} reset at ${at(reset)} after its last record, nothing used since is recorded: does not hold work`
    : `${lbl} no reading`;
  const label = u.account ? ` (account ${u.account}; from ${u.source || '?'})` : '';
  return `- ${name}${label}: ${w('week', u.weekly, u.resetSince?.weekly)}; ${w('5 h', u.fiveHour, u.resetSince?.fiveHour)}`;
}

/**
 * Claude's windows from the status line's heartbeat (claude-hud), with the highest figure per window kept per account.
 * 2026-12-04: Mike switched the Claude account in Orca; the heartbeat was last written 2026-12-01 16:57 by the old account
 * (Orca chats run no status line, so nothing refreshed it) and the check kept printing SAVING MODE from it. A reading older
 * than 3 hours, or written before this account signed in, is not current. hb = heartbeat.json; kept = the kept file;
 * account = this account's config folder; signedInAt = when its credentials were written (ms).
 */
export const CLAUDE_READING_MAX_AGE_H = 3;
export function claudeUsage({ hb, kept, account, signedInAt = null, nowMs = Date.now() }) {
  const at = hb && hb.at ? Number(hb.at) : null;
  const when = at ? new Date(at).toLocaleString([], { weekday: 'short', hour: 'numeric', minute: '2-digit' }) : null;
  const mine = kept && kept.account === account ? kept : {};
  const stale = !at ? 'the status line has written no reading'
    : signedInAt && at < signedInAt ? `written ${when}, before this account signed in`
    : nowMs - at > CLAUDE_READING_MAX_AGE_H * 3600000 ? `written ${when}, ${Math.round((nowMs - at) / 3600000)} h old; only a terminal's status line writes it, Orca chats do not`
    : null;
  if (stale) return { keep: { account, ...(mine.five_hour ? { five_hour: mine.five_hour } : {}), ...(mine.seven_day ? { seven_day: mine.seven_day } : {}) },
    claude: { fiveHour: null, weekly: null, readAt: when, stale } };
  const seen = hb.stdin?.rate_limits || {};
  const rl = { five_hour: highestReading(mine.five_hour, seen.five_hour), seven_day: highestReading(mine.seven_day, seen.seven_day) };
  return { keep: { account, ...rl }, claude: {
    fiveHour: pace(rl.five_hour?.used_percentage, rl.five_hour?.resets_at, 5 * 3600, nowMs / 1000),
    weekly: pace(rl.seven_day?.used_percentage, rl.seven_day?.resets_at, 7 * 86400, nowMs / 1000),
    readAt: when, stale: null } };
}

/**
 * Claude per account from dev-setup/claude-usage.mjs (Mike, 2026-12-04: "see the usage on this account and tell between
 * accounts"). The account in use here is paced; every other account is one line that holds nothing. claude = null when the
 * account in use has no reading (expired token, no network): the status-line file is then the fallback.
 */
export function claudeFromAccounts(accounts, nowMs = Date.now()) {
  const when = (s) => new Date(s * 1000).toLocaleString([], { weekday: 'short', hour: 'numeric', minute: '2-digit' });
  const cur = (accounts || []).find(a => a.current);
  const claude = cur && cur.reading ? {
    fiveHour: pace(cur.reading.five_hour?.used_percentage, cur.reading.five_hour?.resets_at, 5 * 3600, nowMs / 1000),
    weekly: pace(cur.reading.seven_day?.used_percentage, cur.reading.seven_day?.resets_at, 7 * 86400, nowMs / 1000),
    readAt: new Date(cur.readAt).toLocaleTimeString(), account: `${cur.short}, ${cur.plan}`, source: 'Anthropic', stale: null } : null;
  const others = (accounts || []).filter(a => !a.current).map(a => {
    const w = a.reading?.seven_day, f = a.reading?.five_hour;
    return `- Claude, other account ${a.short} (${a.plan}), not in use: ${a.reading ? `week ${w ? `${w.used_percentage}% used, resets ${when(w.resets_at)}` : 'no reading'}; 5 h ${f ? `${f.used_percentage}%` : 'no reading'}` : `no reading (${a.why})`}`;
  });
  return { claude, others, current: cur ? `${cur.short}, ${cur.plan}` : null, why: cur && !cur.reading ? cur.why : null };
}

/** Claude (claudeUsage above), Codex (dev-setup/codex-usage.mjs) and Gemini windows, each with its pace. */
function usage() {
  const out = {};
  try {
    const dir = process.env.CLAUDE_CONFIG_DIR || path.join(os.homedir(), '.claude');
    let hb = null;
    try { hb = JSON.parse(fs.readFileSync(path.join(dir, 'plugins', 'claude-hud', 'heartbeat.json'), 'utf8')); } catch { /* no heartbeat: no reading */ }
    const keepFile = path.join(os.homedir(), '.claude', 'shop-claude-usage.json');   // the highest reading per window and account, shared by every checkout
    let kept = {};
    try { kept = JSON.parse(fs.readFileSync(keepFile, 'utf8')) || {}; } catch { /* first run, or unreadable: start from this reading */ }
    let signedInAt = null;
    try { signedInAt = fs.statSync(path.join(dir, '.credentials.json')).mtimeMs; } catch { /* no credentials file: the age limit still applies */ }
    const c = spawnSync(process.execPath, [path.join(repo, 'dev-setup', 'claude-usage.mjs'), '--json'], { encoding: 'utf8', timeout: 30000, windowsHide: true });
    let accounts = [];
    try { accounts = JSON.parse(c.stdout).accounts || []; } catch { /* no answer: the status-line file below */ }
    const per = claudeFromAccounts(accounts);
    out.claudeOthers = per.others;
    if (per.claude) out.claude = per.claude;
    else {
      const r = claudeUsage({ hb, kept, account: dir, signedInAt });
      try { fs.writeFileSync(keepFile, JSON.stringify(r.keep)); } catch { /* not kept: this reading still counts */ }
      out.claude = per.current ? { ...r.claude, account: per.current, source: r.claude.stale ? 'nowhere current' : 'the status line', stale: r.claude.stale && `${per.why}; status line: ${r.claude.stale}` } : r.claude;
    }
  } catch { out.claude = null; }
  out.codex = codexUsage();
  out.gemini = geminiUsage();   // `agy usage` (found 2026-12-02); null when agy is missing or prints nothing readable
  return out;
}


const ORCA = process.platform === 'win32' ? 'orca.exe' : 'orca';
/** Live Orca workers on this computer, in every run and every project (the 4-worker limit is the computer's). null: no reading. */
export function liveWorkers() {
  const r = spawnSync(ORCA, ['orchestration', 'worker-list', '--environment', 'local', '--json'], { encoding: 'utf8', timeout: 30000, windowsHide: true });
  try { const j = JSON.parse(r.stdout); return ((j.result || j).workers || []).filter(w => w.liveness === 'live').map(w => ({ live: true, agent: String(w.agent || ''), title: w.displayName || w.title || '' })); } catch { return null; }
}

/** Everything a start needs: usage, memory, plan, live workers and the verdict for `agent`. */
export function report(agent = 'claude') {
  const out = { usage: usage(), memory: memory(), plan: currentPlan(), workers: liveWorkers() };
  const w = out.workers || [];
  out.start = startCheck({ plan: out.plan, agent, live: w.length, liveClaude: w.filter(x => /^claude/.test(x.agent)).length, freeGB: out.memory.freeGB,
    claude5h: out.usage.claude?.fiveHour, claudeWeek: out.usage.claude?.weekly, gemini: out.usage.gemini, codex: out.usage.codex });
  if (!out.workers) out.start.reasons.push('the live workers could not be read (orca worker-list failed): check Orca before starting');
  out.start.ok = out.start.reasons.length === 0;
  return out;
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const argv = process.argv.slice(2), i = argv.indexOf('--agent'), agent = i >= 0 ? argv[i + 1] : 'claude';
  const r = report(agent);
  if (argv.includes('--json')) { console.log(JSON.stringify(r, null, 2)); process.exit(0); }
  console.log('== Usage pace (OK = at or under pace, SLOW = prefer other providers, HOLD = start nothing new on it)');
  console.log(usageLine('Claude', r.usage.claude)); for (const l of r.usage.claudeOthers || []) console.log(l);
  console.log(usageLine('Codex', r.usage.codex)); console.log(usageLine('Gemini (Antigravity)', r.usage.gemini));
  console.log(`== Live workers on this computer: ${r.workers ? r.workers.length : '?'}; free memory ${r.memory.freeGB} GB; Claude plan ${r.plan || '?'}`);
  console.log("== Mike's limits"); for (const l of LIMITS) console.log(`- ${l}`);
  console.log(`START CHECK (${agent}): ${r.start.ok ? 'OK, one more worker may start.' : 'HOLD'}`);
  for (const x of r.start.reasons) console.log(`!     ${x}`);
}
