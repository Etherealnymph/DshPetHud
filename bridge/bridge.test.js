'use strict';
// Exercise the bridge with a disposable home. No DSH installation needed.
const test = require('node:test');
const assert = require('node:assert/strict');
const { spawn, execFileSync } = require('node:child_process');
const { once } = require('node:events');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { setTimeout: delay } = require('node:timers/promises');
const { zstdCompressSync } = require('node:zlib');

function frame(...events) {
  return zstdCompressSync(Buffer.from(events.map(e => JSON.stringify(e) + '\n').join('')));
}

async function fixture(t) {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'hud-test-'));
  const sessions = path.join(home, 'sessions', 'demo');
  const dir = path.join(sessions, 'first');
  fs.mkdirSync(dir, { recursive: true });
  const file = path.join(dir, 'session.v4.jsonl.zstd');
  fs.writeFileSync(file, frame({ type: 'session', id: 'first', version: 4 }));
  const proc = spawn(process.execPath, [path.join(__dirname, 'bridge.js'),
    '--no-cache', '--dsh-home', home, '--interval', '500', '--web-port', '65529'],
  { windowsHide: true, env: { ...process.env, LOCALAPPDATA: home } });
  t.after(async () => {
    if (proc.exitCode == null) {
      proc.stdin.end();
      await once(proc, 'exit');
    }
    assert.ok(home.startsWith(path.join(os.tmpdir(), 'hud-test-')));
    fs.rmSync(home, { recursive: true, force: true });
  });
  const [line] = await once(proc.stdout, 'data');
  const url = 'http://127.0.0.1:' + JSON.parse(line).port + '/state';
  const read = async () => {
    const res = await fetch(url);
    assert.equal(res.status, 200);
    assert.equal(res.headers.get('access-control-allow-origin'), null);
    return res.json();
  };
  async function until(check) {
    for (let i = 0; i < 80; ++i) {
      const state = await read();
      if (check(state)) return state;
      await delay(40);
    }
    assert.fail('State did not converge: ' + check);
  }
  return { file, sessions, until, read };
}

test('a partial frame, completion, expiry and deletion invalidate the view', async t => {
  const { file, until, read } = await fixture(t);
  const first = await read();
  assert.equal(first.counts.sessions, 1);
  assert.equal(first.counts.pending, 0);
  const f = frame({ type: 'approval/asked', time: Date.now() - 16 * 60 * 1000, data: { id: 'demo' } });
  fs.appendFileSync(file, f.subarray(0, 12));
  await until(s => s.source.health === 'degraded' && s.counts.pending === 0);
  fs.appendFileSync(file, f.subarray(12));
  await until(s => s.source.health === 'ok' && s.counts.pendingApprovals === 1);
  fs.appendFileSync(file, frame({ type: 'approval/decided', data: { id: 'demo' } },
    { type: 'turn/start', data: { turn: 7 }, time: Date.now() - 15 * 60 * 1000 + 1500 }));
  await until(s => s.counts.pending === 0 && s.counts.turns === 1);
  await until(s => s.counts.running === 0);
  fs.unlinkSync(file);
  await until(s => s.source.files === 0 && s.counts.sessions === 0);
});

test('new sessions, same-size replacements, truncation and concurrent reads', async t => {
  const { sessions, until, read } = await fixture(t);
  assert.equal((await read()).counts.sessions, 1);
  const dir = path.join(sessions, 'second');
  fs.mkdirSync(dir);
  const file = path.join(dir, 'session.v4.jsonl');
  const question = { type: 'approval/asked', time: Date.now(), data: { id: 'a' } };
  fs.writeFileSync(file, JSON.stringify(question) + '\n');
  await until(s => s.counts.sessions === 2 && s.counts.pending === 1);
  const batch = await Promise.all(Array.from({ length: 8 }, read));
  for (const b of batch) assert.deepEqual(b.counts, batch[0].counts);
  await delay(25);
  question.data.id = 'b';
  fs.writeFileSync(file, JSON.stringify(question) + '\n');
  await until(s => s.pending.length === 1 && s.pending[0].id === 'approval:b');
  // Overwrite with a *larger* file without the reader observing an empty inode.
  fs.writeFileSync(file, JSON.stringify({ type: 'session', version: 5, id: 'z'.repeat(150) }) + '\n');
  await until(s => s.source.logVersion === 5 && s.counts.pending === 0);
  fs.appendFileSync(file, JSON.stringify(question) + '\n');
  await until(s => s.counts.pendingApprovals === 1);
  fs.truncateSync(file, 0);
  await until(s => s.counts.sessions === 2 && s.counts.pending === 0 && s.source.logVersion === 4);
});

test('summary mode omits paths and question text and survives a restart', t => {
  const home = fs.mkdtempSync(path.join(os.tmpdir(), 'hud-test-'));
  t.after(() => {
    assert.ok(home.startsWith(path.join(os.tmpdir(), 'hud-test-')));
    fs.rmSync(home, { recursive: true, force: true });
  });
  const dir = path.join(home, 'sessions', 'workspace', 'one');
  fs.mkdirSync(dir, { recursive: true });
  const file = path.join(dir, 'session.v4.jsonl.zstd');
  fs.writeFileSync(file, frame(
    { type: 'session', version: 4, id: 'one', cwd: 'private-directory' },
    { type: 'approval/asked', time: Date.now(), data: { id: 'x', reason: 'private-reason' } },
    { type: 'job/registered', time: Date.now(), data: { jobId: 'y', label: 'private-label' } }));
  function read() {
    const raw = execFileSync(process.execPath, [path.join(__dirname, 'bridge.js'), '--summary',
      '--dsh-home', home, '--web-port', '65529', '--once'], {
      windowsHide: true, encoding: 'utf8', env: { ...process.env, LOCALAPPDATA: home }
    });
    assert.doesNotMatch(raw, /private-|dshHome|workspace/);
    const cache = fs.readFileSync(path.join(home, 'DshPetHud', 'bridge-summary.json'), 'utf8');
    assert.doesNotMatch(cache, /private-/);
    return JSON.parse(raw);
  }
  const first = read();
  assert.equal(first.approvalFirst, true);
  assert.equal(first.counts.jobs, 1);
  assert.deepEqual(read().counts, first.counts);
  fs.appendFileSync(file, frame({ type: 'approval/decided', data: { id: 'x' } },
    { type: 'job/settled', data: { jobId: 'y' } }));
  const next = read();
  assert.equal(next.counts.pending, 0);
  assert.equal(next.counts.jobs, 0);
});

test('the desktop stream updates via stdin/stdout, emits a heartbeat and exits on EOF',
  { timeout: 15000 }, async t => {
    const home = fs.mkdtempSync(path.join(os.tmpdir(), 'hud-test-'));
    const dir = path.join(home, 'sessions', 'workspace', 'one');
    fs.mkdirSync(dir, { recursive: true });
    const file = path.join(dir, 'session.v4.jsonl.zstd');
    fs.writeFileSync(file, frame({ type: 'session', version: 4, id: 'one', cwd: 'private-path' }));
    const proc = spawn(process.execPath, [path.join(__dirname, 'bridge.js'), '--stream',
      '--dsh-home', home, '--web-port', '65529'],
    { windowsHide: true, env: { ...process.env, LOCALAPPDATA: home } });
    t.after(async () => {
      if (proc.exitCode == null) { proc.stdin.end(); await once(proc, 'exit'); }
      assert.ok(home.startsWith(path.join(os.tmpdir(), 'hud-test-')));
      fs.rmSync(home, { recursive: true, force: true });
    });
    const lines = require('node:readline').createInterface({ input: proc.stdout })[Symbol.asyncIterator]();
    async function readUntil(check) {
      for (;;) {
        const line = await lines.next();
        assert.equal(line.done, false);
        assert.doesNotMatch(line.value, /private-|dshHome|listening|port/);
        const state = JSON.parse(line.value);
        if (check(state)) return state;
      }
    }
    await readUntil(s => s.counts.sessions === 1 && s.counts.pending === 0);
    fs.appendFileSync(file, frame({ type: 'approval/asked', data: { id: 'test', reason: 'private-data' } }));
    const active = await readUntil(s => s.counts.pendingApprovals === 1);
    assert.ok(active.approvalFirst);
    fs.appendFileSync(file, frame({ type: 'approval/decided', data: { id: 'test' } }));
    const quiet = await readUntil(s => s.counts.pending === 0);
    assert.deepEqual(await readUntil(() => true), quiet);
    proc.stdin.end();
    const [status] = await once(proc, 'exit');
    assert.equal(status, 0);
  });
