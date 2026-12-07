#!/usr/bin/env node
// Claude usage per account (Mike, 2026-12-04: "Can we fix it so that claude can see the usage on this account and tell
// between accounts?"). That morning he switched the Claude account in Orca; every session is an Orca chat, which runs no
// status line, so the only usage figures (claude-hud's heartbeat) were the old account's, three days old.
//
// Each Claude account on this PC is a config folder: ~/.claude (its account file is ~/.claude.json) and every Orca profile
// (AppData/Roaming/orca/claude-profiles/<id>/home, account file inside). For each, this asks Anthropic's usage address, the
// one Claude Code's own /usage screen reads, with that account's own sign-in token (sent only to api.anthropic.com, never
// printed or stored). A token past its expiry is not refreshed here (refreshing rotates it and can sign Claude Code out):
// that account reads "no reading" until its next session refreshes it. Readings are kept per account for 5 minutes in
// ~/.claude/shop-claude-accounts.json. Accounts are named by a short id and plan, never by email.
//   node dev-setup/claude-usage.mjs          one line per account
//   node dev-setup/claude-usage.mjs --json   the same as JSON (limits.mjs reads this)
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const USAGE_URL = 'https://api.anthropic.com/api/oauth/usage';
export const KEEP_MS = 5 * 60000;

const readJson = (f) => { try { return JSON.parse(fs.readFileSync(f, 'utf8')); } catch { return null; } };
const same = (a, b) => !!a && !!b && path.resolve(a).toLowerCase() === path.resolve(b).toLowerCase();

/** Every Claude config folder on this PC, the one this process uses (CLAUDE_CONFIG_DIR, else ~/.claude) marked current. */
export function configDirs(home = os.homedir(), current = process.env.CLAUDE_CONFIG_DIR || null) {
  const out = [{ dir: path.join(home, '.claude'), claudeJson: path.join(home, '.claude.json') }];
  const root = path.join(home, 'AppData', 'Roaming', 'orca', 'claude-profiles');
  let profiles = [];
  try { profiles = fs.readdirSync(root); } catch { /* no Orca profiles */ }
  for (const p of profiles.sort()) {
    const dir = path.join(root, p, 'home');
    if (fs.existsSync(dir)) out.push({ dir, claudeJson: path.join(dir, '.claude.json') });
  }
  if (current && !out.some(d => same(d.dir, current))) out.push({ dir: current, claudeJson: path.join(current, '.claude.json') });
  return out.map(d => ({ ...d, current: current ? same(d.dir, current) : same(d.dir, path.join(home, '.claude')) }));
}

/** The account a folder is signed in to: {id, short, plan, token, expired}, or null when it has none. */
export function readAccount(claudeJson, credentials, nowMs = Date.now()) {
  const acc = claudeJson?.oauthAccount;
  const oauth = credentials?.claudeAiOauth;
  if (!acc?.accountUuid || !oauth?.accessToken) return null;
  return { id: acc.accountUuid, short: acc.accountUuid.slice(0, 8), plan: String(acc.organizationType || oauth.subscriptionType || '?').replace(/^claude_/, ''),
    token: oauth.accessToken, expired: !!oauth.expiresAt && oauth.expiresAt <= nowMs };
}

/** Anthropic's usage reply → {five_hour, seven_day} as {used_percentage, resets_at (unix s)}; null when it has neither. */
export function parseUsage(j) {
  const win = (w) => w && typeof w.utilization === 'number' ? { used_percentage: w.utilization, resets_at: Number.isFinite(Date.parse(w.resets_at)) ? Math.floor(Date.parse(w.resets_at)) / 1000 : null } : null;
  const r = { five_hour: win(j?.five_hour), seven_day: win(j?.seven_day) };
  return r.five_hour || r.seven_day ? r : null;
}

/** The plan of the account this process uses ('pro', 'max', …), from local files only; null when none is signed in.
 *  Mike, 2026-12-04: on the Pro account fewer Claude workers, an earlier 5-hour stop and Sonnet by default. */
export function currentPlan(home = os.homedir(), current = process.env.CLAUDE_CONFIG_DIR || null) {
  const d = configDirs(home, current).find(x => x.current);
  const acc = d && readJson(d.claudeJson)?.oauthAccount;
  return acc?.accountUuid ? String(acc.organizationType || '?').replace(/^claude_/, '') : null;
}

/** Whether a kept reading is recent enough to reuse. */
export function freshEntry(e, nowMs = Date.now()) {
  return !!e && !!e.readAt && nowMs - e.readAt < KEEP_MS;
}

async function ask(token) {
  try {
    const r = await fetch(USAGE_URL, { headers: { Authorization: `Bearer ${token}`, 'anthropic-beta': 'oauth-2025-04-20' }, signal: AbortSignal.timeout(10000) });
    if (!r.ok) return { why: `Anthropic answered ${r.status}` };
    const reading = parseUsage(await r.json());
    return reading ? { reading } : { why: 'the answer had no usage windows' };
  } catch (e) { return { why: `no answer from Anthropic (${e.name === 'TimeoutError' ? 'timeout' : e.message})` }; }
}

/** One entry per account: {short, plan, current, dir, readAt, reading, why}. Asks Anthropic only for readings older than 5 min. */
export async function claudeAccounts({ home = os.homedir(), nowMs = Date.now(), keepFile = path.join(home, '.claude', 'shop-claude-accounts.json') } = {}) {
  const kept = readJson(keepFile) || {};
  const out = [];
  const seen = new Set();
  for (const d of configDirs(home)) {
    const a = readAccount(readJson(d.claudeJson), readJson(path.join(d.dir, '.credentials.json')), nowMs);
    if (!a || seen.has(a.id)) continue;
    seen.add(a.id);
    const row = { short: a.short, plan: a.plan, current: d.current, dir: d.dir, readAt: null, reading: null, why: null };
    if (freshEntry(kept[a.id], nowMs)) Object.assign(row, { readAt: kept[a.id].readAt, reading: kept[a.id].reading });
    else if (a.expired) row.why = 'its sign-in token has expired; its next Claude session renews it';
    else {
      const r = await ask(a.token);
      if (r.reading) { Object.assign(row, { readAt: nowMs, reading: r.reading }); kept[a.id] = { readAt: nowMs, reading: r.reading }; }
      else row.why = r.why;
    }
    out.push(row);
  }
  try { fs.writeFileSync(keepFile, JSON.stringify(kept)); } catch { /* not kept: the readings still count */ }
  return out;
}

if (import.meta.url === pathToFileURL(process.argv[1] || '').href) {
  const rows = await claudeAccounts();
  if (process.argv.includes('--json')) console.log(JSON.stringify({ accounts: rows }, null, 1));
  else for (const r of rows) {
    const w = (lbl, x) => x ? `${lbl} ${x.used_percentage}% (${!x.resets_at ? 'no window running' : 'resets ' + new Date(x.resets_at * 1000).toLocaleString([], { weekday: 'short', hour: 'numeric', minute: '2-digit' })})` : `${lbl} no reading`;
    console.log(`${r.current ? '*' : ' '} account ${r.short} (${r.plan})${r.current ? ', in use here' : ''}: ${r.reading ? `${w('5 h', r.reading.five_hour)}; ${w('week', r.reading.seven_day)}` : `no reading: ${r.why}`}`);
  }
}
