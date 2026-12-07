// node --test tests/orca-successor.test.mjs   A side session in Orca switches to a fresh chat the same way every time
// (Mike, 2026-12-02 11:19: "Make sure that this chat automatically switches sessions in the same way the orchestrator does
// and the workers do"). After the old audit chat's switch he kept typing in it: nothing pointed him to the new chat.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readyToSwitch, launchArgs, takeOverCommands, endedName } from '../../dev-setup/session-successor.mjs';

test('the switch waits until the work is committed and pushed and the task file says so', () => {
  assert.deepEqual(readyToSwitch({ dirty: false, ahead: 0, status: 'needs a new session (300K)', main: false }), []);
  const why = readyToSwitch({ dirty: true, ahead: 2, status: 'in progress', main: false }).join('|');
  assert.match(why, /commit/);
  assert.match(why, /push/);
  assert.match(why, /needs a new session/);
  assert.match(readyToSwitch({ dirty: false, ahead: 0, status: 'needs a new session', main: true }).join('|'), /main project folder.*Orca workspace/);
});

test('the successor is an Opus Medium chat in the same folder, told to take over by name', () => {
  const a = launchArgs({ folder: 'C:/w/viperfish', taskFile: 'docs/tasks/x.md', task: 'Audit of the Orca workflow', old: 'sess-1' });
  const at = (f) => a[a.indexOf(f) + 1];
  assert.deepEqual(a.slice(0, 2), ['agent', 'launch']);
  assert.equal(at('--worktree'), 'path:C:/w/viperfish');
  assert.equal(at('--surface'), 'chat');
  assert.equal(at('--model'), 'claude-opus-5-5');
  assert.equal(at('--effort'), 'medium');
  const p = at('--prompt');
  assert.match(p, /^Continue Audit of the Orca workflow/);
  assert.match(p, /docs\/tasks\/x\.md/);
  assert.match(p, /session-successor\.mjs take-over --old sess-1 --name "Audit of the Orca workflow"/);
});

test('the take-over names the new chat and points the old one at it', () => {
  assert.equal(endedName('Audit of the Orca workflow', '11:40 AM'), 'ENDED 11:40 AM - talk to "Audit of the Orca workflow"');
  const c = takeOverCommands({ me: 'new-2', old: 'sess-1', name: 'Audit of the Orca workflow', time: '11:40 AM' });
  assert.deepEqual(c[0], ['chat', 'rename', '--name', 'Audit of the Orca workflow']);
  assert.deepEqual(c[1], ['chat', 'rename', '--session', 'sess-1', '--name', 'ENDED 11:40 AM - talk to "Audit of the Orca workflow"']);
  assert.deepEqual(takeOverCommands({ me: 'new-2', old: 'term_9', name: 'A b', time: 't' })[1], ['terminal', 'close', '--terminal', 'term_9']);
  assert.equal(takeOverCommands({ me: 'same', old: 'same', name: 'A b', time: 't' }).length, 1);   // never ends itself
});

// 2026-12-02 15:40: `start` run from a Claude worktree (D:/shop-tools/.claude/worktrees/audit-successor-note) launched a
// chat with `--worktree path:<that folder>`. Orca ran it but showed it in no workspace (absent from `orca agent list`), so
// Mike could not see it or its pop-up for 50 minutes. The successor must go to an Orca workspace, exactly, and be seen.
const WTS = [
  { id: 'r::D:/shop-tools', path: 'D:/shop-tools', branch: 'refs/heads/dashboard-next', isMainWorktree: true },
  { id: 'r::C:/w/viperfish', path: 'C:/w/viperfish', branch: 'refs/heads/audit-x' },
  { id: 'r::C:/w/kelp', path: 'C:/w/kelp', branch: 'refs/heads/side-y' },
];

test('the successor goes to the Orca workspace that is this folder, or the one holding this branch, never the coordinator\'s', async () => {
  const { pickWorkspace } = await import('../../dev-setup/session-successor.mjs');
  assert.equal(pickWorkspace({ top: 'C:\\w\\viperfish\\',branch: 'audit-x', worktrees: WTS }).id, 'r::C:/w/viperfish');
  assert.equal(pickWorkspace({ top: 'c:/W/Viperfish', branch: 'audit-x', worktrees: WTS }).id, 'r::C:/w/viperfish');   // Windows paths ignore case
  // a Claude worktree nested in the main folder: Orca would say "Coordinator"; the branch's own workspace is used instead
  assert.equal(pickWorkspace({ top: 'D:/shop-tools/.claude/worktrees/n', branch: 'side-y', worktrees: WTS }).id, 'r::C:/w/kelp');
  const none = pickWorkspace({ top: 'D:/shop-tools/.claude/worktrees/n', branch: 'worktree-n', worktrees: WTS });
  assert.equal(none.id, undefined);
  assert.match(none.error, /no Orca workspace/);
  assert.match(none.error, /worktree-n/);
});

test('the launch counts only when the new chat shows up in that workspace in orca agent list', async () => {
  const { newChatIn } = await import('../../dev-setup/session-successor.mjs');
  const before = [{ orcaSessionId: 'old', worktreeId: 'r::C:/w/viperfish' }];
  assert.equal(newChatIn({ before, agents: before, worktreeId: 'r::C:/w/viperfish' }), null);
  assert.equal(newChatIn({ before, agents: [...before, { orcaSessionId: 'new', worktreeId: 'folder:abc' }], worktreeId: 'r::C:/w/viperfish' }), null);
  assert.equal(newChatIn({ before, agents: [...before, { orcaSessionId: 'new', worktreeId: 'r::C:/w/viperfish' }], worktreeId: 'r::C:/w/viperfish' }), 'new');
});

test('with no Orca workspace for the branch, a new visible workspace continues it on the next branch name', async () => {
  const { pickWorkspace, nextBranch, createArgs } = await import('../../dev-setup/session-successor.mjs');
  assert.equal(pickWorkspace({ top: 'D:/shop-tools/.claude/worktrees/n', branch: 'worktree-n', worktrees: WTS }).newBranch, 'worktree-n-s2');
  assert.equal(nextBranch('worktree-n-s2'), 'worktree-n-s3');
  const a = createArgs({ task: 'Audit of the Orca workflow', base: 'origin/worktree-n', branch: 'worktree-n-s2', prompt: 'P' });
  const at = (f) => a[a.indexOf(f) + 1];
  assert.deepEqual(a.slice(0, 2), ['worktree', 'create']);
  assert.equal(at('--name'), 'Audit of the Orca workflow');
  assert.equal(at('--base-branch'), 'origin/worktree-n');
  assert.equal(at('--branch'), 'worktree-n-s2');
  assert.equal(at('--agent'), 'claude');
  assert.equal(at('--surface'), 'chat');
  assert.equal(at('--model'), 'claude-opus-5-5');
  assert.equal(at('--effort'), 'medium');
  assert.equal(at('--prompt'), 'P');
});
