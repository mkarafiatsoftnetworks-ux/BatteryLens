// Which model a worker runs on, decided from the job and its files; which provider, decided from usage. Copied from Shop
// Tools (dev-setup/model-routing.mjs at 6a1f5829; Mike, 2026-12-07: BatteryLens follows "the same handoff rules and model
// rules and workflow"). Changed for BatteryLens: Shop Tools' "sheet-fix" is "risky-fix" here (the build and release
// scripts, project and version files, and code that writes files or the registry or starts processes: BatteryLens promises
// it writes no files or settings, and a wrong fix there ships a broken release); "dev-walk" is "app-walk" (running the app).
//
//   node dev-setup/model-routing.mjs            prints the table (docs/session-rules.md quotes it)
//
// Every brief has a "Job: <kind>" line. A brief of kind fix or docs that names a risky file is a risky-fix, whatever kind
// it names. A start on a model below its job's level is refused, with the model to use. Stronger models are always
// allowed; effort rules stay in worker-start.mjs.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const OPUS = ['claude-opus-5-5', 'claude-fable-5-2'];
const CAREFUL = { claude: OPUS, codex: ['gpt-6.2-astra'], antigravity: ['gemini-4-neon'] };

/** The kinds of job. models: per provider, the allowed models, the first one the default pick. */
export const JOBS = {
  'risky-fix': { what: 'a fix in the build or release scripts, project or version files, or code that writes files or the registry or starts processes (a wrong fix ships a broken release)', careful: true, models: CAREFUL },
  judgment: { what: 'judgment: a feature piece, a UI build from a concept, a concept, finding a cause, a read-only audit', careful: true, models: CAREFUL },
  review: { what: 'a second review of a risky change before it merges', careful: true, models: CAREFUL },
  research: { what: 'research and a written explanation', models: { claude: OPUS, codex: ['gpt-6.2-sol', 'gpt-6.2-astra'], antigravity: ['gemini-4-neon'] } },
  fix: { what: 'a fully specified fix a test proves (no build, release or file-writing code)', models: { claude: ['claude-sonnet-5-5', ...OPUS], codex: ['gpt-6.2-sol', 'gpt-6.2-astra'], antigravity: ['gemini-4-hydrogen', 'gemini-4-neon'] } },
  checks: { what: 'running existing checks and reporting the counts', models: { claude: ['claude-sonnet-5-5', ...OPUS], codex: ['gpt-6.1-terra', 'gpt-6.2-sol', 'gpt-6.2-astra'], antigravity: ['gemini-4-hydrogen', 'gemini-4-neon'] } },
  look: { what: 'judging screenshots or recordings of the app', models: { claude: ['claude-sonnet-5-5', ...OPUS], codex: ['gpt-6.1-terra', 'gpt-6.2-sol', 'gpt-6.2-astra'], antigravity: ['gemini-4-neon'] } },
  docs: { what: 'docs and simple edits', models: { claude: ['claude-sonnet-5-5', ...OPUS], codex: ['gpt-6-luna', 'gpt-6.2-sol', 'gpt-6.1-terra', 'gpt-6.2-astra'], antigravity: ['gemini-4-hydrogen', 'gemini-4-neon'] } },
  'app-walk': { what: 'running the built app on this PC and checking it on screen (only Claude workers drive the desktop here)', models: { claude: ['claude-sonnet-5-5', ...OPUS] } },
};
const RAISED_BY_FILES = new Set(['fix', 'docs']);   // jobs that change files: a risky file makes them a risky fix
const ORDER = ['claude', 'codex', 'antigravity'];
// code that writes files or the registry or starts processes, or sets the version
const RISKY = /\bFile\.(?:Write|Append|Delete|Move|Copy|Create|Replace)|\bDirectory\.(?:Delete|Move|Create)|\bRegistry\b|\bProcess\.Start\b|<(?:Assembly|File)?Version>/;
// files that are risky by their place: the build and release scripts, project, package and CI files
const RISKY_PATH = /^(?:build\/.*|\.github\/workflows\/.*|Directory\.Build\.props|nuget\.config|.*\.csproj|.*\.sln)$/i;

/** The kind of job from the brief's "Job:" line, or null. */
export function jobOf(brief) {
  const m = String(brief || '').match(/^\s*job:\s*([a-z-]+)/im);
  const j = m && m[1].toLowerCase();
  return j && JOBS[j] ? j : null;
}

/** The repo files the brief names (paths with a slash or a known extension) that are risky by place, or whose code is
 *  risky (read from the repo now). */
export function riskyFiles(brief, repoDir) {
  const names = new Set([...String(brief || '').matchAll(/(?:^|[\s`'"(])((?:[\w.-]+\/)*[\w.-]+\.(?:cs|xaml|ps1|csproj|props|sln|config|yml|yaml))\b/gim)].map(m => m[1].replace(/\\/g, '/')));
  return [...names].filter(n => {
    if (RISKY_PATH.test(n)) return true;
    try { return RISKY.test(fs.readFileSync(path.join(repoDir, n), 'utf8')); } catch { return false; }
  });
}

const fits = (model, allowed) => allowed.some(a => model === a || model.startsWith(a + '-'));
const named = (agent, list) => list.map(m => (agent === 'antigravity' ? `${m}-medium` : m)).join(' or ');

/** The level a brief needs: its job, raised to a risky fix by a risky file. */
export function levelOf(brief, repoDir) {
  const job = jobOf(brief);
  const risky = job ? riskyFiles(brief, repoDir) : [];
  return { job, risky, need: job && risky.length && RAISED_BY_FILES.has(job) ? 'risky-fix' : job };
}

/** Every reason this model may not run this brief; empty when it may. */
export function routeErrors({ brief, agent = 'claude', model, repoDir }) {
  const { job, risky, need } = levelOf(brief, repoDir);
  if (!job) return [`the brief has no "Job: <kind>" line (one of: ${Object.keys(JOBS).join(', ')}; node dev-setup/model-routing.mjs explains each)`];
  const allowed = JOBS[need].models[agent];
  if (!allowed) return [`a "${need}" job (${JOBS[need].what}) does not run on ${agent}: use ${Object.keys(JOBS[need].models).join(' or ')}`];
  if (fits(model, allowed)) return [];
  const why = need !== job ? `it names ${risky.join(', ')}, which is a build, release or version file or code that writes files, the registry or starts processes, so this "${job}" job is a risky fix` : `a "${job}" job is ${JOBS[job].what}`;
  return [`--model ${model} is below this job's level: ${why}; on ${agent} use ${named(agent, allowed)} (Mike, 2026-12-07)`];
}

/** How far a provider runs ahead of an even pace: the higher of its known week and 5-hour figures; no figure counts as 0.
 *  (Before 2026-12-07 a missing figure counted as 0 inside the max, so a week 20 points under pace read as 0.) */
const ahead = u => { const k = [u?.weekly?.ahead, u?.fiveHour?.ahead].filter(n => typeof n === 'number'); return k.length ? Math.max(...k) : 0; };

// Mike, 2026-12-07 ~11:10: "Speed is also of importance. That things that could be done fast are routed to the correct
// models." Speed class of each default model, from the model research in the audit task file (2026-12-02): Hydrogen is the
// fastest Gemini, Terra 3x faster than Astra, Luna the small one, Sonnet the fast Claude; Sol and Neon in between; Opus,
// Astra (5.4 min a task) and Carbon (27-36 min) the slow ones. 1 = fast. Unlisted models count as slow.
// Mike, 2026-12-07 ~11:15: "But just to be clear I dont want to compromise on quality of output." So speed only chooses
// among the models a job's own row already allows (its first model per provider), only for the fast jobs, never a model
// below the job's level and never a lower effort; a careful job (risky-fix, judgment, review, research) ignores speed.
const SPEED = { 'claude-sonnet-5-5': 1, 'gemini-4-hydrogen': 1, 'gpt-6.1-terra': 1, 'gpt-6-luna': 1, 'gpt-6.2-sol': 2, 'gemini-4-neon': 2 };
export const FAST_JOBS = new Set(['fix', 'checks', 'look', 'docs']);
const speedOf = model => SPEED[model] || 3;
/** Pace band: 0 at or under even pace (OK), 1 up to 10 points ahead (SLOW), 2 more than 10 ahead (a week that far ahead is
 *  held by the start check; a 5-hour window that far ahead on a Max account is not, but it is the last choice). */
const band = n => (n > 10 ? 2 : n > 0 ? 1 : 0);

/** The provider and model for a job: providers that may start now, the least-used first; {agent: null} when none may. */
export function pickRoute({ job, usage = {}, startFor }) {
  const held = [];
  const open = ORDER.filter(a => JOBS[job].models[a]).filter(a => {
    const s = startFor(a);
    if (!s.ok) held.push(`${a}: ${s.reasons.join('; ')}`);
    return s.ok;
  });
  if (!open.length) return { agent: null, model: null, why: `no provider may start a "${job}" job now (${held.join(' | ')})` };
  const key = a => (a === 'antigravity' ? 'gemini' : a);
  const fast = FAST_JOBS.has(job), pa = a => ahead(usage[key(a)]), sp = a => speedOf(JOBS[job].models[a][0]);
  // a fast job: pace band first, then the faster default model, then the less used; a careful job: the least used
  const agent = open.sort((a, b) => (fast ? band(pa(a)) - band(pa(b)) || sp(a) - sp(b) : 0) || pa(a) - pa(b) || ORDER.indexOf(a) - ORDER.indexOf(b))[0];
  const first = JOBS[job].models[agent][0];
  const model = agent === 'antigravity' ? `${first}-medium` : first;
  const paces = open.map(a => `${a} ${pa(a) > 0 ? '+' : ''}${pa(a)}`).join(', ');
  const how = fast ? `a fast job: the fastest allowed model among the providers in the best pace band (OK, then SLOW, then more than 10 ahead), then the least ahead (${paces}; Mike 2026-12-07)` : `least ahead of pace among those that may start (${paces})`;
  const why = `${how}${held.length ? `; held: ${held.join(' | ')}` : ''}`;
  return { agent, model, why };
}

/** The table as text (printed for the coordinator and quoted on the rules page). */
export function modelTable() {
  return Object.entries(JOBS).map(([j, d]) => `- ${j}: ${d.what}.\n    ${ORDER.filter(a => d.models[a]).map(a => `${a} ${named(a, d.models[a])}`).join(' · ')}`).join('\n')
    + '\n- A job of kind fix or docs that names a build, release, project or version file, or code that writes files, the registry or starts processes, is a risky-fix.';
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  console.log('Kinds of job for the "Job:" line of a worker brief; per provider, the models allowed (first = default; Mike, 2026-12-07):');
  console.log(modelTable());
}
