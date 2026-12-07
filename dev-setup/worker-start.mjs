#!/usr/bin/env node
// Start one Orca worker the way the rules say, every time. Copied from Shop Tools (dev-setup/orca-worker-start.mjs at
// 6a1f5829; Mike, 2026-12-07: BatteryLens follows "the same handoff rules and model rules and workflow"). Use it instead of
// a bare `orca orchestration worker-start`.
//
//   node dev-setup/worker-start.mjs --brief <file> --title "<task in plain words>" --name "<tab name in plain words>"
//        --model <id> --effort <level> [--agent claude|codex|antigravity] [--dry-run]
//        the brief has a "Job: <kind>" line (dev-setup/model-routing.mjs); --model auto picks provider and model for that job
//   a stopped worker, in its own folder:
//   node dev-setup/worker-start.mjs --retry-of <ctx_…> --task <task_…> --worktree path:<its folder> --model <id> --effort <level>
//
// What it does: refuses a start without model, effort, brief or plain names, or outside a child workspace; runs the start
// check of `limits.mjs` (Mike's limits: 4 workers on this computer, every provider on pace, 3 GB free RAM); pastes
// docs/orca-worker-rules.md into the brief, so the rules reach the worker whatever its workspace's age and whatever the
// brief names; starts the worker; reads the receipt and says when it opened as a chat or must be released when done.
// It never retries, stops or releases a worker.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { currentPlan } from './claude-usage.mjs';
import { routeErrors, pickRoute, levelOf } from './model-routing.mjs';
import { startCheck } from './limits.mjs';

const ORCA = process.platform === 'win32' ? 'orca.exe' : 'orca';
const repo = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const RULES_FILE = 'docs/orca-worker-rules.md';
const RULES_HEAD = '# Rules for an Orca worker';

/** Plain words Mike can read (Mike, 2026-11-23: "I have no clue what st0098 means, what laws-4-9 are"). */
const plain = (s) => typeof s === 'string' && /[A-Za-z]{3,}\s+\S/.test(s.trim()) && !/\bst-?\d{3,}\b/i.test(s);

// Each agent's models (docs/session-rules.md "Models and effort"; Codex and Antigravity rows from the research of
// 2026-12-02). Antigravity's names carry the effort (`agy models`): gemini-4-neon-medium; Carbon has no xhigh.
const MODELS = {
  claude: /^claude-(opus-5-5|sonnet-5-5|fable-5-2)$/,
  codex: /^gpt-(6\.2-astra|6\.2-sol|6\.1-terra|6-luna)$/,
  antigravity: /^gemini-4-(?:(?:neon|hydrogen)-(?:low|medium|high|xhigh)|carbon-(?:low|medium|high))$/,
};

/** Model against agent and effort. Mike, 2026-12-02: "Use the research table but use the default efforts and switch to the
 *  research table recommend when it really needs it. Keep in mind that increasing the default effort uses more usage, burns
 *  more tokens, and takes longer": Medium by default, above it only with --why-higher; a Claude worker above Medium only on Fable. */
export function modelErrors(o) {
  if (!o.model || !o.effort) return [];
  const agent = o.agent || 'claude', errs = [];
  if (MODELS[agent] && !MODELS[agent].test(o.model)) errs.push(`--model ${o.model} is not ${agent === 'antigravity' ? 'an' : 'a'} ${agent} model (docs/session-rules.md "Models and effort")`);
  // Mike, 2026-12-04 (pop-up "Sonnet; Opus with a reason"), Claude Pro account: Sonnet by default, Opus with --why-opus, no Fable
  if (agent === 'claude' && o.plan === 'pro') {
    if (o.model === 'claude-fable-5-2') errs.push('Fable workers are refused on the Pro account (Mike, 2026-12-04): use Sonnet, or Opus with --why-opus');
    if (o.model === 'claude-opus-5-5' && !o.whyOpus) errs.push('--model claude-opus-5-5 on the Pro account needs --why-opus "<the judgment this job needs>"; Sonnet is the default there (Mike, 2026-12-04)');
  }
  if (agent === 'antigravity' && !o.model.endsWith('-' + o.effort)) errs.push(`--model ${o.model} and --effort ${o.effort} disagree: an Antigravity name carries its effort (gemini-4-neon-${o.effort})`);
  if (!['low', 'medium'].includes(o.effort)) {
    if (agent === 'claude' && o.model !== 'claude-fable-5-2') errs.push(`--effort ${o.effort}: no Claude worker runs above Medium except Fable (High is the coordinator's alone)`);
    else if (!o.whyHigher) errs.push(`--effort ${o.effort} needs --why-higher "<the reason this job needs it>": Medium is the default because a higher effort uses more usage and takes longer (Mike, 2026-12-02)`);
  }
  return errs;
}

/** Every reason the start is refused; empty when it may go on. */
export function checkArgs(o) {
  const errs = [];
  if (!o.model) errs.push('--model is missing: every start names the model of its row in docs/session-rules.md "Models and effort" (Mike, 2026-11-23)');
  if (!o.effort) errs.push('--effort is missing: medium, or high only for a risky fix (build or release scripts, the version, code that writes files or the registry)');
  // the model must fit the job and its files (dev-setup/model-routing.mjs; Mike, 2026-12-07 "Model system": "Build it")
  const routed = o.briefText != null ? o.briefText : o.job ? `Job: ${o.job}` : null;
  if (o.retryOf) {
    if (!o.task) errs.push('--retry-of needs --task with the stopped worker\'s task id');
    if (!/^path:\S/.test(o.worktree || '')) errs.push('--retry-of needs --worktree path:<the stopped worker\'s own folder> (never current or new-child)');
    if (routed == null && !o.brief) errs.push('--retry-of needs --job <kind> or --brief <resume brief> with a "Job:" line, so its model is checked against the job (node dev-setup/model-routing.mjs lists the kinds)');
    else if (routed != null && o.model) errs.push(...routeErrors({ brief: routed, agent: o.agent || 'claude', model: o.model, repoDir: repo }));
    return errs;
  }
  if (routed != null && o.model) errs.push(...routeErrors({ brief: routed, agent: o.agent || 'claude', model: o.model, repoDir: repo }));
  if (o.worktree && o.worktree !== 'new-child') errs.push(o.worktree === 'current'
    ? '--worktree current is refused: every worker gets its own child workspace (new-child), so it shows on Orca\'s board (Mike, 2026-11-23)'
    : `--worktree ${o.worktree} only with --retry-of (a stopped worker continues in its own folder); a new worker gets new-child`);
  errs.push(...modelErrors(o));
  if (!o.brief) errs.push('--brief <file> is missing: the brief, its first lines naming the model row and why');
  if (!plain(o.title)) errs.push(`--title "${o.title || ''}" is not plain words: say what changes on which screen, e.g. "Compare view: differing fields marked"`);
  if (!plain(o.name)) errs.push(`--name "${o.name || ''}" is not plain words: the tab name Mike reads on Orca's board`);
  return errs;
}

/** The brief with the worker rules pasted at its end, once. */
export function briefWithRules(brief, rules, commit) {
  if (brief.includes(RULES_HEAD)) return brief;
  return `${brief.trimEnd()}\n\n---\nThe rules below are ${RULES_FILE} at ${commit}, pasted by dev-setup/orca-worker-start.mjs. They hold for this worker; this brief wins where it is more specific.\n\n${rules.trim()}\n`;
}

/** The orca argv. A retry keeps its task's spec and folder, so it passes neither a spec nor creation flags. */
export function startArgs(o, specFile) {
  const a = ['orchestration', 'worker-start', '--environment', 'local'];
  if (o.retryOf) a.push('--retry-of', o.retryOf, '--task', o.task, '--worktree', o.worktree);
  else a.push('--spec-file', specFile, '--worktree', 'new-child', '--display-name', o.name, '--task-title', o.title);
  a.push('--agent', o.agent || 'claude', '--model', o.model, '--effort', o.effort);
  if (o.run) a.push('--run', o.run);
  a.push('--json');
  return a;
}

/** What the coordinator must know from the receipt. */
export function receiptNotes(text) {
  const notes = [];
  const t = String(text);
  if (/mode[=":\s]+structured/.test(t)) notes.push('it opened as a chat, not a terminal: that is Orca\'s setting for new agent tabs (Mike\'s to change); leave it running');
  if (/keptOpen[=":\s]+true/.test(t)) notes.push('kept open by Orca: release it at worker_done (orca orchestration worker-release), then check liveness=exited');
  return notes;
}

/** A shell command that really runs orca's worker-start (at a command position, before any here-document), not text quoting it. */
const BARE_START = /(^|[;&|(]\s*|\n\s*)orca(\.exe)?\s+orchestration\s+worker-start\b/;

/** The command without its here-document bodies (the text a heredoc feeds in is data, not commands); the opener line and
 *  everything after the terminator line stay. */
export function withoutHeredocs(cmd) {
  const keep = [], waiting = [];
  for (const line of String(cmd || '').split('\n')) {
    if (waiting.length) {
      const w = waiting[0];
      if ((w.dash ? line.replace(/^\t+/, '') : line) === w.word) waiting.shift();
      continue;
    }
    keep.push(line);
    for (const m of line.matchAll(/(?<!<)<<(-?)\s*(['"]?)(\w+)\2/g)) waiting.push({ dash: m[1] === '-', word: m[3] });
  }
  return keep.join('\n');
}

/** The PreToolUse guard's reason to stop a shell command, or null to let it run. */
export function guardReason(cmd) {
  // A help request starts nothing: drop each `worker-start --help` (alone, or with redirects such as 2>&1, up to the next
  // separator) before looking.
  const text = withoutHeredocs(cmd).replace(/orca(\.exe)?\s+orchestration\s+worker-start\s+--help(?:\s+\d*>(?:&\d+|[^\s;&|]+))*\s*(?=$|[;&|\n])/g, '');
  if (!BARE_START.test(text)) return null;
  return 'Start workers with node dev-setup/worker-start.mjs, not a bare orca orchestration worker-start (audit 2026-12-02): ' +
    'it checks model, effort, plain names, a child workspace and Mike\'s limits, and pastes docs/orca-worker-rules.md into the brief. ' +
    'New worker: node dev-setup/worker-start.mjs --brief <file> --title "<plain words>" --name "<plain words>" --model <id> --effort medium [--agent codex|antigravity]. ' +
    'Stopped worker in its own folder: node dev-setup/worker-start.mjs --retry-of <ctx_…> --task <task_…> --worktree path:<folder> --job <kind> --model <id> --effort medium. ' +
    'The brief has a "Job: <kind>" line; --model auto picks the model for it (node dev-setup/model-routing.mjs). ' +
    'If the script cannot do what you need, tell Mike; do not reword the orca command.';
}

/** The start check's verdict from `limits.mjs --json`, failing closed: no reading of the running workers is a hold. */
export function startVerdict(r) {
  if (!r || !r.start) return { ok: false, reasons: ['the start check did not run (node dev-setup/limits.mjs shows why)'] };
  const listFailed = (r.problems || []).find(p => /^worker list failed/.test(p));
  if (listFailed || !Array.isArray(r.workers)) return { ok: false, reasons: [listFailed || 'no list of the running workers: the 4-worker limit cannot be checked'] };
  return r.start;
}

function guard() {
  let input = '';
  try { input = fs.readFileSync(0, 'utf8'); } catch { return; }
  let cmd = ''; try { cmd = JSON.parse(input).tool_input?.command || ''; } catch { return; }
  const why = guardReason(cmd);
  if (why) { process.stderr.write(why + '\n'); process.exit(2); }   // exit 2: Claude Code refuses the call and shows this text
}

function parse(argv) {
  const o = {};
  const keys = { '--brief': 'brief', '--title': 'title', '--name': 'name', '--model': 'model', '--effort': 'effort', '--agent': 'agent', '--why-higher': 'whyHigher', '--why-opus': 'whyOpus', '--worktree': 'worktree', '--retry-of': 'retryOf', '--task': 'task', '--run': 'run', '--job': 'job' };
  for (let i = 0; i < argv.length; i++) {
    if (keys[argv[i]]) o[keys[argv[i]]] = argv[++i];
    else if (argv[i] === '--dry-run') o.dryRun = true;
    else o.unknown = (o.unknown || []).concat(argv[i]);
  }
  return o;
}

function cli() {
  const o = parse(process.argv.slice(2));
  o.plan = currentPlan();   // the Claude account in use (Pro or Max), local files only
  if (o.brief) try { o.briefText = fs.readFileSync(o.brief, 'utf8'); } catch { /* checkArgs and the start below say so */ }
  if (o.job && o.briefText != null) o.briefText = `Job: ${o.job}\n${o.briefText}`;   // --job wins over the brief's line
  const auto = o.model === 'auto';
  if (auto) { o.model = 'claude-sonnet-5-5'; o.effort ||= 'medium'; }   // placeholders for the argument check; replaced below
  const errs = checkArgs(o).filter(e => !(auto && /below this job's level|does not run on/.test(e)));
  if (o.unknown) errs.push(`unknown argument(s): ${o.unknown.join(' ')}`);
  if (errs.length) { console.error('NOT STARTED\n' + errs.map(e => `!     ${e}`).join('\n')); process.exit(2); }

  // Mike's limits, the same check as `node dev-setup/limits.mjs`.
  const pre = spawnSync(process.execPath, [path.join(repo, 'dev-setup', 'limits.mjs'), '--json', '--agent', o.agent || 'claude'], { encoding: 'utf8', timeout: 90000, windowsHide: true });
  let report = null; try { report = JSON.parse(pre.stdout); } catch { /* startVerdict says why */ }
  // --model auto (Mike, 2026-12-07): the job's level from the brief and its files, the provider by usage within that level
  if (auto) {
    const { need } = levelOf(o.briefText != null ? o.briefText : `Job: ${o.job}`, repo);
    const base = startVerdict(report);
    const startFor = (agent) => {
      if (!base.ok && !report?.start) return base;
      const w = report.workers || [];
      return startCheck({ plan: report.plan, agent, live: w.filter(x => x.live).length, liveClaude: w.filter(x => x.live && /^claude/.test(x.agent)).length,
        freeGB: report.memory?.freeGB ?? null, claude5h: report.usage?.claude?.fiveHour, claudeWeek: report.usage?.claude?.weekly, gemini: report.usage?.gemini, codex: report.usage?.codex });
    };
    const pick = pickRoute({ job: need, usage: report?.usage || {}, startFor });
    if (!pick.agent) { console.error(`NOT STARTED: HOLD\n!     ${pick.why}`); process.exit(1); }
    Object.assign(o, { agent: pick.agent, model: pick.model, effort: 'medium' });
    console.log(`MODEL ${pick.agent} ${pick.model} for a "${need}" job: ${pick.why}`);
    const again = checkArgs(o);
    if (again.length) { console.error('NOT STARTED\n' + again.map(e => `!     ${e}`).join('\n')); process.exit(2); }
    report = { ...report, start: startFor(pick.agent) };
  }
  const start = startVerdict(report);
  if (!start.ok) { console.error('NOT STARTED: HOLD by Mike\'s limits\n' + start.reasons.map(r => `!     ${r}`).join('\n')); process.exit(1); }

  let spec = null;
  if (!o.retryOf) {
    const rules = fs.readFileSync(path.join(repo, RULES_FILE), 'utf8');
    const commit = (spawnSync('git', ['-C', repo, 'rev-parse', '--short', 'HEAD'], { encoding: 'utf8', windowsHide: true }).stdout || '?').trim();
    spec = path.join(os.tmpdir(), `orca-brief-${Date.now()}.md`);
    fs.writeFileSync(spec, briefWithRules(fs.readFileSync(o.brief, 'utf8'), rules, commit));
  }
  const args = startArgs(o, spec);
  if (o.dryRun) { console.log(`DRY RUN: start check OK; would run: ${ORCA} ${args.map(a => /\s/.test(a) ? JSON.stringify(a) : a).join(' ')}${spec ? `\nbrief with rules: ${spec}` : ''}`); return; }
  const r = spawnSync(ORCA, args, { encoding: 'utf8', timeout: 180000, windowsHide: true });
  const out = (r.stdout || '') + (r.stderr || '');
  if (spec) try { fs.unlinkSync(spec); } catch { /* the temp copy only */ }
  if (r.status !== 0) { console.error(`NOT STARTED: orca refused\n${out.trim().slice(0, 800)}`); process.exit(r.status || 4); }
  let res = null; try { res = JSON.parse(r.stdout).result; } catch { /* print as is */ }
  const pick = (k) => res && (res[k] ?? res.dispatch?.[k] ?? res.worker?.[k]);
  console.log(`STARTED ${pick('dispatchId') || ''} task ${pick('taskId') || '?'} · ${o.agent || 'claude'} ${o.model} ${o.effort}${res ? '' : '\n' + out.trim().slice(0, 800)}`);
  for (const n of receiptNotes(out)) console.log(`note  ${n}`);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) { if (process.argv[2] === 'guard') guard(); else cli(); }
