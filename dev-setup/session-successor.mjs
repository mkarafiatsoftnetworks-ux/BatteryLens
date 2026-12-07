#!/usr/bin/env node
// A side session in Orca switches to a fresh chat the same way every time (Mike, 2026-12-02 11:19: "Make sure that this
// Copied from Shop Tools (dev-setup/orca-successor.mjs at 6a1f5829; Mike, 2026-12-07: BatteryLens follows "the same handoff rules").
// chat automatically switches sessions in the same way the orchestrator does and the workers do"). The coordinator has
// `orca-coordinator.mjs --bind --old`; a worker reports paused to its coordinator; this is the one for every other session.
//
//   node dev-setup/session-successor.mjs start --task-file docs/tasks/<branch>.md --task "<the task in plain words>"
//        old session, at the 300K warning, after its task file says "Status: needs a new session" and is committed and
//        pushed: starts the successor chat (Opus Medium, same folder) and names this chat ENDED, pointing at the new one
//   node dev-setup/session-successor.mjs take-over --old <old session id or term_…> --name "<the task in plain words>"
//        the successor's first step: names its own chat, and the old chat "ENDED <time> - talk to "<name>"" (a terminal closes)
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const ORCA = process.platform === 'win32' ? 'orca.exe' : 'orca';

/** Every reason the switch must wait; empty when it may go on. */
export function readyToSwitch({ dirty, ahead, status, main }) {
  const why = [];
  if (main) why.push('this is the main project folder: work and hand over from an Orca workspace of its own (AGENTS.md "One session per folder")');
  if (dirty) why.push('uncommitted changes: commit them first');
  if (ahead > 0) why.push(`${ahead} commit(s) not pushed: push the branch first`);
  if (!/^needs a new session/i.test(status || '')) why.push('the task file\'s Status line must start "needs a new session" with an exact Next line');
  return why;
}

export const endedName = (name, time) => `ENDED ${time} - talk to "${name}"`;

export function successorPrompt({ taskFile, task, old, from }) {
  return `Continue ${task}: ${from ? `this workspace's branch continues ${from} (same commits). ` : ''}read ${taskFile} (its Status, Next and the newest Context for the next session section) and carry on from its Next line. ` +
    `First run node dev-setup/session-successor.mjs take-over --old ${old} --name "${task}". Mike already chose this task: read AGENTS.md first, then go on without asking which task.`;
}

/** The orca argv that starts the successor chat in an existing Orca workspace. */
export function launchArgs({ folder, taskFile, task, old }) {
  return ['agent', 'launch', '--agent', 'claude', '--worktree', `path:${folder}`, '--surface', 'chat', '--model', 'claude-opus-5-5', '--effort', 'medium', '--prompt', successorPrompt({ taskFile, task, old }), '--json'];
}

// 2026-12-02 15:40: launched with `path:` a Claude worktree (D:/shop-tools/.claude/worktrees/…), the chat ran in no
// visible workspace and Mike missed its pop-up for 50 minutes. Orca's own "current" lookup calls such a folder the
// Coordinator's (it lies inside D:/shop-tools), so only an exact path or the branch's own workspace counts.
const norm = (p) => { const s = String(p || '').replace(/\\/g, '/').replace(/\/+$/, ''); return process.platform === 'win32' || /^[a-z]:\//i.test(s) ? s.toLowerCase() : s; };
export const nextBranch = (b) => { const m = b.match(/^(.*)-s(\d+)$/); return m ? `${m[1]}-s${Number(m[2]) + 1}` : `${b}-s2`; };

/** The Orca workspace the successor goes to: this folder exactly, else the one holding this branch; else a new branch name. */
export function pickWorkspace({ top, branch, worktrees }) {
  const here = worktrees.find(w => norm(w.path) === norm(top)) || worktrees.find(w => !w.isMainWorktree && w.branch === `refs/heads/${branch}`);
  if (here && !here.isMainWorktree) return { id: here.id, path: here.path };
  return { error: `no Orca workspace is this folder or holds branch ${branch}`, newBranch: nextBranch(branch) };
}

/** The orca argv that makes a new visible workspace continuing the pushed branch, with the successor chat in it. */
export function createArgs({ task, base, branch, prompt }) {
  return ['worktree', 'create', '--name', task, '--base-branch', base, '--branch', branch, '--agent', 'claude', '--surface', 'chat', '--model', 'claude-opus-5-5', '--effort', 'medium', '--prompt', prompt, '--json'];
}

/** The id of a chat that was not there before and sits in that workspace, or null. */
export function newChatIn({ before, agents, worktreeId }) {
  const seen = new Set(before.map(a => a.orcaSessionId));
  const hit = agents.find(a => !seen.has(a.orcaSessionId) && a.worktreeId === worktreeId);
  return hit ? hit.orcaSessionId : null;
}

/** The orca argv lists of the take-over: this chat gets the task name, the old one points here (a terminal closes). */
export function takeOverCommands({ me, old, name, time }) {
  const cmds = [['chat', 'rename', '--name', name]];
  if (old && old !== me) cmds.push(old.startsWith('term_') ? ['terminal', 'close', '--terminal', old] : ['chat', 'rename', '--session', old, '--name', endedName(name, time)]);
  return cmds;
}

const opt = (a, n) => { const i = a.indexOf(n); return i >= 0 ? a[i + 1] : null; };
const git = (...a) => (spawnSync('git', a, { encoding: 'utf8', windowsHide: true }).stdout || '').trim();
const time = () => new Date().toLocaleTimeString('en-US', { hour: 'numeric', minute: '2-digit' });
const orca = (args) => spawnSync(ORCA, args, { encoding: 'utf8', timeout: 120000, windowsHide: true });
const orcaJson = (args) => { try { return JSON.parse(orca(args).stdout).result; } catch { return null; } };

function cli() {
  const [mode, ...a] = process.argv.slice(2);
  const me = process.env.ORCA_AGENT_SESSION_ID || process.env.ORCA_TERMINAL_HANDLE;
  if (!me) { console.error('NOT DONE: this session is not inside Orca (no ORCA_AGENT_SESSION_ID or ORCA_TERMINAL_HANDLE)'); process.exit(2); }
  if (mode === 'start') {
    const taskFile = opt(a, '--task-file'), task = opt(a, '--task');
    if (!taskFile || !task) { console.error('NOT DONE: start needs --task-file <file> and --task "<plain words>"'); process.exit(2); }
    const status = (fs.readFileSync(taskFile, 'utf8').match(/^Status:\s*(.*)$/m) || [])[1];
    git('fetch', '-q');
    const main = path.resolve(git('rev-parse', '--git-dir')) === path.resolve(git('rev-parse', '--git-common-dir'));
    const why = readyToSwitch({ dirty: git('status', '--porcelain') !== '', ahead: Number(git('rev-list', '--count', '@{u}..HEAD')) || 0, status, main });
    if (why.length) { console.error('NOT DONE\n' + why.map(w => `!     ${w}`).join('\n')); process.exit(1); }
    const worktrees = orcaJson(['worktree', 'list', '--json'])?.worktrees || [];
    const before = orcaJson(['agent', 'list', '--json'])?.agents || [];
    const branch = git('branch', '--show-current');
    const ws = pickWorkspace({ top: git('rev-parse', '--show-toplevel'), branch, worktrees });
    let worktreeId = ws.id, r;
    if (ws.id) r = orca(launchArgs({ folder: ws.path, taskFile, task, old: me }));
    else {
      console.log(`Note: ${ws.error}; making a visible Orca workspace "${task}" on branch ${ws.newBranch} from origin/${branch}.`);
      r = orca(createArgs({ task, base: `origin/${branch}`, branch: ws.newBranch, prompt: successorPrompt({ taskFile, task, old: me, from: branch }) }));
      worktreeId = ((orcaJson(['worktree', 'list', '--json'])?.worktrees || []).find(w => w.branch === `refs/heads/${ws.newBranch}`) || {}).id;
    }
    if (r.status !== 0) { console.error(`NOT DONE: orca refused the launch\n${(r.stdout + r.stderr).trim().slice(0, 600)}`); process.exit(3); }
    let seen = null;
    for (let i = 0; i < 15 && !seen && worktreeId; i++) {
      seen = newChatIn({ before, agents: orcaJson(['agent', 'list', '--json'])?.agents || [], worktreeId });
      if (!seen) Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 2000);
    }
    if (!seen) { console.error(`NOT DONE: orca accepted the launch, but no new chat shows in workspace ${worktreeId || '(not found)'} in orca agent list after 30 s. Mike cannot see it: tell him in this chat; do not end this chat.`); process.exit(4); }
    console.log(`Seen: the new chat ${seen} is in workspace ${worktreeId}.`);
    const mark = orca(process.env.ORCA_AGENT_SESSION_ID ? ['chat', 'rename', '--name', endedName(task, time())] : ['terminal', 'rename', '--terminal', me, '--title', endedName(task, time())]);
    console.log(`STARTED the successor chat "${task}" (it names itself when it takes over).${mark.status === 0 ? ' This chat is now named ENDED.' : ''}`);
    console.log(`Last line for Mike: this chat is finished; the work continues in the chat named "${task}". Anything typed here is not read.`);
    return;
  }
  if (mode === 'take-over') {
    const old = opt(a, '--old'), name = opt(a, '--name');
    if (!old || !name) { console.error('NOT DONE: take-over needs --old <id> and --name "<plain words>"'); process.exit(2); }
    for (const c of takeOverCommands({ me, old, name, time: time() })) {
      const r = orca(c);
      console.log(r.status === 0 ? `ok    orca ${c.slice(0, 2).join(' ')} ${c.includes('--session') || c.includes('--terminal') ? '(old session)' : '(this chat)'}` : `!     orca ${c.slice(0, 2).join(' ')} failed: ${(r.stderr || r.stdout || '').trim().slice(0, 160)}`);
    }
    return;
  }
  console.error('usage: node dev-setup/session-successor.mjs start --task-file <file> --task "<plain words>" | take-over --old <id> --name "<plain words>"');
  process.exit(2);
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) cli();
