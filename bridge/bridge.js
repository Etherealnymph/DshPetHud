#!/usr/bin/env node
/*
 * DSH Pet HUD bridge
 * ------------------
 * 读取 DeepSeek Harness 的会话日志，汇总成一个小 JSON：
 *   - 对话数（session 数量）
 *   - 正在进行的回合 / 后台任务
 *   - 需要用户回答的提问（ask_user_question）与权限审批
 * 通过 http://127.0.0.1:<port>/state 提供给桌宠气泡覆盖层。
 *
 * 设计要点（应对 DSH 更新）：
 *   - 只依赖 $DSH_HOME/sessions/<workspace>/<session>/session.vN.jsonl(.zstd) 目录约定；
 *   - 事件按 type 白名单解析，未知事件静默忽略；
 *   - 日志版本不是 4 也照常尝试，只在 health 里标记；
 *   - zstd 按“追加帧”增量解码，只读新增字节；解析状态落盘缓存，重启秒开；
 *   - 单文件失败只影响该会话，并计入 decodeErrors。
 *
 * 用法:
 *   node bridge.js                # 启动 HTTP 服务（端口随机，stdout 打印 {"event":"listening","port":N}）
 *   node bridge.js --port 8765    # 固定端口
 *   node bridge.js --once         # 打印一次状态 JSON 后退出
 *   node bridge.js --dump         # 打印人类可读摘要
 */

'use strict';

const fs = require('fs');
const path = require('path');
const os = require('os');
const http = require('http');
const zlib = require('zlib');
const net = require('net');

// ---------------------------------------------------------------- arguments
const argv = process.argv.slice(2);
function argValue(name, dflt) {
  const i = argv.indexOf(name);
  if (i >= 0 && argv[i + 1] !== undefined) return argv[i + 1];
  return dflt;
}
const DSH_HOME = argValue('--dsh-home', process.env.DSH_HOME || path.join(os.homedir(), '.dsh'));
const PORT = parseInt(argValue('--port', '0'), 10) || 0;
const INTERVAL = Math.max(500, parseInt(argValue('--interval', '1000'), 10) || 1000);
const DSH_WEB_PORT = parseInt(argValue('--web-port', '3080'), 10) || 3080;
const ONCE = argv.includes('--once');
const DUMP = argv.includes('--dump');
const NO_CACHE = argv.includes('--no-cache');

// 陈旧阈值：长时间没有活动的回合/任务视为已死，避免崩溃会话一直显示“进行中”。
const TURN_STALE_MS = 15 * 60 * 1000;
const JOB_STALE_MS = 30 * 60 * 1000;
const APPROVAL_STALE_MS = 2 * 60 * 60 * 1000;
const ASK_STALE_MS = 12 * 60 * 60 * 1000;

// ---------------------------------------------------------------- decoding
const ZSTD_MAGIC = Buffer.from([0x28, 0xb5, 0x2f, 0xfd]);

function safeJson(txt) {
  try { return JSON.parse(txt); } catch (err) { return null; }
}

function toolArgs(data) {
  if (!data) return null;
  if (typeof data.arguments === 'string') return safeJson(data.arguments);
  if (data.arguments && typeof data.arguments === 'object') return data.arguments;
  return null;
}

function toolResultText(data) {
  const msg = data && data.message;
  if (!msg || !Array.isArray(msg.content)) return '';
  let out = '';
  for (const part of msg.content) {
    if (part && typeof part.text === 'string') out += part.text;
  }
  return out;
}

function isPendingResult(text) {
  if (!text) return false;
  const parsed = safeJson(String(text).trim());
  return !!(parsed && parsed.pending === true);
}

function normalizeQuestions(raw) {
  const list = raw && Array.isArray(raw.questions) ? raw.questions : (Array.isArray(raw) ? raw : []);
  const out = [];
  for (const q of list) {
    if (!q || typeof q !== 'object') continue;
    out.push({
      id: typeof q.id === 'string' ? q.id : '',
      header: typeof q.header === 'string' ? q.header : '',
      question: typeof q.question === 'string' ? q.question : String(q.question || ''),
      detail: typeof q.detail === 'string' ? q.detail : '',
      options: Array.isArray(q.options)
        ? q.options.map(function (o) {
            return {
              label: o && typeof o.label === 'string' ? o.label : '',
              description: o && typeof o.description === 'string' ? o.description : '',
            };
          })
        : [],
      multiSelect: !!q.multiSelect,
    });
  }
  return out;
}

function titleFromEvent(ev) {
  const d = ev.data || {};
  const cand = d.title || d.value || d.text || (d.val && d.val.title);
  return typeof cand === 'string' ? cand.trim() : '';
}

// ---------------------------------------------------------------- session state
function emptyState(id) {
  return {
    id: id,
    cwd: '',
    title: '',
    createdAt: 0,
    delegationDepth: 0,
    version: 0,
    lastTime: 0,
    lastType: '',
    events: 0,
    turnHeads: new Set(),
    turnTails: new Set(),
    jobs: new Map(),        // jobId -> {id,label,kind,since}
    approvals: new Map(),   // approvalId -> {id,toolName,reason,since}
    asks: new Map(),        // callId -> {callId,questions,pending,since}
  };
}

function applyEvent(st, ev) {
  if (!ev || typeof ev !== 'object') return;
  const type = ev.type;
  const d = ev.data || {};
  if (typeof ev.time === 'number' && ev.time > st.lastTime) st.lastTime = ev.time;
  if (type) st.lastType = type;
  st.events++;

  switch (type) {
    case 'session':
      if (typeof ev.id === 'string') st.id = ev.id;
      if (typeof ev.cwd === 'string') st.cwd = ev.cwd;
      if (typeof ev.createdAt === 'number') st.createdAt = ev.createdAt;
      if (typeof ev.delegationDepth === 'number') st.delegationDepth = ev.delegationDepth;
      if (typeof ev.version === 'number') st.version = ev.version;
      break;
    case 'session/title': {
      const t = titleFromEvent(ev);
      if (t) st.title = t;
      break;
    }
    case 'turn/start':
      if (typeof d.turn === 'number') st.turnHeads.add(d.turn);
      break;
    case 'turn/end':
      if (typeof d.turn === 'number') st.turnTails.add(d.turn);
      break;
    case 'job/registered':
      if (d.jobId) {
        st.jobs.set(d.jobId, {
          id: d.jobId,
          label: typeof d.label === 'string' ? d.label : '',
          kind: typeof d.kind === 'string' ? d.kind : '',
          since: typeof d.startedAt === 'number' ? d.startedAt : (ev.time || Date.now()),
        });
      }
      break;
    case 'job/settled':
      if (d.jobId) st.jobs.delete(d.jobId);
      break;
    case 'approval/asked':
      if (d.id) {
        st.approvals.set(d.id, {
          id: d.id,
          toolName: typeof d.toolName === 'string' ? d.toolName : '',
          reason: typeof d.reason === 'string' ? d.reason : '',
          since: ev.time || Date.now(),
        });
      }
      break;
    case 'approval/decided':
      if (d.id) st.approvals.delete(d.id);
      break;
    case 'tool/call':
      if (d.name === 'ask_user_question' && d.callId) {
        st.asks.set(d.callId, {
          callId: d.callId,
          questions: normalizeQuestions(toolArgs(d)),
          pending: false,
          since: ev.time || Date.now(),
        });
      }
      break;
    case 'tool/result': {
      const callId = d.toolCallId || (d.message && d.message.toolCallId);
      if (callId && st.asks.has(callId)) {
        const ask = st.asks.get(callId);
        if (isPendingResult(toolResultText(d))) {
          ask.pending = true;             // 计时提问：仍可回答（continued）
          ask.since = ev.time || ask.since;
        } else {
          st.asks.delete(callId);         // 已作答（或失败）
        }
      }
      break;
    }
    case 'user/message': {
      const src = d.source || {};
      const kind = String(src.kind || '');
      if (src.callId && (kind.indexOf('user-question') >= 0 || kind.indexOf('answer_to_pending') >= 0)) {
        st.asks.delete(src.callId);
      }
      break;
    }
    default:
      break;
  }
}

function foldText(st, text) {
  if (!text) return;
  const lines = text.split('\n');
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (!line || line.charCodeAt(0) !== 123 /* '{' */) continue;
    const ev = safeJson(line);
    if (ev) applyEvent(st, ev);
  }
}

/**
 * Decode as many complete zstd frames as possible from the start of `buf`.
 * Returns the number of bytes consumed (always ends on a frame boundary).
 */
function decodeChunk(st, buf) {
  const starts = [];
  let p = 0;
  while ((p = buf.indexOf(ZSTD_MAGIC, p)) !== -1) {
    starts.push(p);
    p += 4;
  }
  if (starts.length === 0) return 0;
  const base = starts[0];              // resync if the offset was not on a boundary
  let consumed = 0;
  for (let i = 0; i < starts.length; i++) {
    const start = starts[i];
    const end = i + 1 < starts.length ? starts[i + 1] : buf.length;
    try {
      const txt = zlib.zstdDecompressSync(buf.subarray(start, end)).toString('utf8');
      foldText(st, txt);
      consumed = end;
    } catch (err) {
      if (i === starts.length - 1) break;   // trailing partial frame: keep for next poll
      consumed = end;                        // corrupt middle frame: skip it
    }
  }
  return consumed === 0 ? 0 : consumed;
}

// ---------------------------------------------------------------- state cache (disk)
const CACHE_FILE = path.join(
  process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local'),
  'DshPetHud',
  'bridge-cache.json'
);

function stToJson(st) {
  const heads = Array.from(st.turnHeads).sort(function (a, b) { return a - b; }).slice(-128);
  const tails = Array.from(st.turnTails).sort(function (a, b) { return a - b; }).slice(-128);
  return {
    id: st.id, cwd: st.cwd, title: st.title, createdAt: st.createdAt,
    delegationDepth: st.delegationDepth, version: st.version,
    lastTime: st.lastTime, lastType: st.lastType, events: st.events,
    turnHeads: heads, turnTails: tails,
    jobs: Array.from(st.jobs.values()),
    approvals: Array.from(st.approvals.values()),
    asks: Array.from(st.asks.values()),
  };
}

function stFromJson(j) {
  const st = emptyState(j.id || '');
  st.cwd = j.cwd || '';
  st.title = j.title || '';
  st.createdAt = j.createdAt || 0;
  st.delegationDepth = j.delegationDepth || 0;
  st.version = j.version || 0;
  st.lastTime = j.lastTime || 0;
  st.lastType = j.lastType || '';
  st.events = j.events || 0;
  for (const t of j.turnHeads || []) st.turnHeads.add(t);
  for (const t of j.turnTails || []) st.turnTails.add(t);
  for (const job of j.jobs || []) if (job && job.id) st.jobs.set(job.id, job);
  for (const ap of j.approvals || []) if (ap && ap.id) st.approvals.set(ap.id, ap);
  for (const ask of j.asks || []) if (ask && ask.callId) st.asks.set(ask.callId, ask);
  return st;
}

function loadCache() {
  const map = new Map();
  if (NO_CACHE) return map;
  try {
    const raw = JSON.parse(fs.readFileSync(CACHE_FILE, 'utf8'));
    if (!raw || raw.v !== 1 || !raw.files) return map;
    for (const file of Object.keys(raw.files)) {
      const e = raw.files[file];
      if (!e || !e.st) continue;
      map.set(file, { offset: e.offset || 0, size: e.size || 0, mtime: e.mtime || 0, st: stFromJson(e.st) });
    }
  } catch (err) { /* first run or corrupt cache */ }
  return map;
}

function saveCache(map) {
  if (NO_CACHE) return;
  try {
    fs.mkdirSync(path.dirname(CACHE_FILE), { recursive: true });
    const files = {};
    for (const [file, e] of map) {
      files[file] = { offset: e.offset, size: e.size, mtime: e.mtime, st: stToJson(e.st) };
    }
    const tmp = CACHE_FILE + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify({ v: 1, files: files }));
    fs.renameSync(tmp, CACHE_FILE);
  } catch (err) { /* cache is best-effort */ }
}

// ---------------------------------------------------------------- discovery
function listSessionFiles() {
  const root = path.join(DSH_HOME, 'sessions');
  const out = [];
  let workspaces = [];
  try { workspaces = fs.readdirSync(root); } catch (err) { return out; }
  for (const ws of workspaces) {
    const wsDir = path.join(root, ws);
    let wstat;
    try { wstat = fs.statSync(wsDir); } catch (err) { continue; }
    if (!wstat.isDirectory()) continue;
    let sessions = [];
    try { sessions = fs.readdirSync(wsDir); } catch (err) { continue; }
    for (const s of sessions) {
      const sDir = path.join(wsDir, s);
      let files = [];
      try {
        if (!fs.statSync(sDir).isDirectory()) continue;
        files = fs.readdirSync(sDir);
      } catch (err) { continue; }
      let best = null;
      for (const f of files) {
        if (!/\.jsonl(\.zstd)?$/.test(f)) continue;
        const full = path.join(sDir, f);
        let fstat;
        try { fstat = fs.statSync(full); } catch (err) { continue; }
        if (!best || fstat.size > best.size) best = { file: full, size: fstat.size, mtime: fstat.mtimeMs };
      }
      if (best) {
        out.push({ file: best.file, size: best.size, mtime: best.mtime, sessionId: s, workspace: ws });
      }
    }
  }
  return out;
}

// ---------------------------------------------------------------- aggregator
const cache = loadCache();
let decodeErrors = 0;
let dirty = false;

function updateSession(f) {
  let e = cache.get(f.file);
  if (e && f.size < e.size) { e = null; cache.delete(f.file); }   // 文件被重写/压缩
  if (!e) {
    e = { offset: 0, size: 0, mtime: 0, st: emptyState(f.sessionId) };
    cache.set(f.file, e);
  }
  if (f.size > e.offset) {
    let buf = null;
    try {
      const fd = fs.openSync(f.file, 'r');
      try {
        const len = f.size - e.offset;
        buf = Buffer.alloc(len);
        const read = fs.readSync(fd, buf, 0, len, e.offset);
        if (read < len) buf = buf.subarray(0, read);
      } finally {
        fs.closeSync(fd);
      }
    } catch (err) {
      decodeErrors++;
      return e.st;
    }
    if (buf && buf.length) {
      const consumed = decodeChunk(e.st, buf);
      if (consumed > 0) {
        e.offset += consumed;
        dirty = true;
      }
      if (consumed < buf.length) decodeErrors++;
    }
  }
  e.size = f.size;
  e.mtime = f.mtime;
  return e.st;
}

function dshWebOnline() {
  return new Promise(function (resolve) {
    const sock = new net.Socket();
    let done = false;
    const finish = function (ok) {
      if (done) return;
      done = true;
      try { sock.destroy(); } catch (e) { /* ignore */ }
      resolve(ok);
    };
    sock.setTimeout(500);
    sock.once('connect', function () { finish(true); });
    sock.once('timeout', function () { finish(false); });
    sock.once('error', function () { finish(false); });
    try { sock.connect(DSH_WEB_PORT, '127.0.0.1'); } catch (e) { finish(false); }
  });
}

function clip(str, n) {
  const s = String(str == null ? '' : str).replace(/\s+/g, ' ').trim();
  if (s.length <= n) return s;
  return s.slice(0, Math.max(0, n - 1)) + '…';
}

function buildState(now, online) {
  const files = listSessionFiles();
  const running = [];
  const pending = [];
  let sessionCount = 0;
  let turnCount = 0;
  let jobCount = 0;
  let maxVersion = 0;

  for (const f of files) {
    const st = updateSession(f);
    if (st.version > maxVersion) maxVersion = st.version;
    sessionCount++;

    // --- running turn
    let lastOpenTurn = 0;
    st.turnHeads.forEach(function (t) {
      if (!st.turnTails.has(t) && t > lastOpenTurn) lastOpenTurn = t;
    });
    if (lastOpenTurn > 0 && (now - st.lastTime) < TURN_STALE_MS) {
      turnCount++;
      running.push({
        kind: 'turn',
        id: st.id,
        sessionId: st.id,
        title: clip(st.title || st.cwd || st.id, 40),
        label: '回合 ' + lastOpenTurn,
        since: st.lastTime,
      });
    }

    // --- running jobs
    st.jobs.forEach(function (job) {
      if (now - job.since > JOB_STALE_MS) return;
      jobCount++;
      running.push({
        kind: 'job',
        id: job.id,
        sessionId: st.id,
        title: clip(st.title || st.cwd || st.id, 40),
        label: clip(job.label || job.kind || '任务', 48),
        since: job.since,
      });
    });

    // --- waiting for the user: questions
    st.asks.forEach(function (ask) {
      if (now - ask.since > ASK_STALE_MS) return;
      const first = ask.questions[0] || { header: '', question: '', options: [] };
      pending.push({
        kind: 'question',
        id: 'ask:' + ask.callId,
        sessionId: st.id,
        sessionTitle: clip(st.title || st.cwd || st.id, 40),
        header: clip(first.header, 16),
        question: clip(first.question, 160),
        optionCount: first.options.length,
        optionLabels: first.options.map(function (o) { return clip(o.label, 40); }),
        optionDescriptions: first.options.map(function (o) { return clip(o.description, 60); }),
        multiSelect: !!first.multiSelect,
        allowCustom: true,
        questionCount: ask.questions.length,
        callId: ask.callId,
        continued: !!ask.pending,
        since: ask.since,
      });
    });

    // --- waiting for the user: approvals
    st.approvals.forEach(function (ap) {
      if (now - ap.since > APPROVAL_STALE_MS) return;
      pending.push({
        kind: 'approval',
        id: 'approval:' + ap.id,
        sessionId: st.id,
        sessionTitle: clip(st.title || st.cwd || st.id, 40),
        header: '权限审批',
        question: clip(ap.reason || ap.toolName || '需要授权', 160),
        optionCount: 0,
        optionLabels: [],
        optionDescriptions: [],
        multiSelect: false,
        allowCustom: false,
        questionCount: 1,
        callId: ap.id,
        continued: false,
        since: ap.since,
      });
    });
  }

  // 清掉已消失的会话
  const live = new Set(files.map(function (f) { return f.file; }));
  for (const key of Array.from(cache.keys())) {
    if (!live.has(key)) { cache.delete(key); dirty = true; }
  }

  pending.sort(function (a, b) { return b.since - a.since; });
  running.sort(function (a, b) { return b.since - a.since; });

  return {
    v: 1,
    ts: now,
    source: {
      kind: 'session-log',
      dshHome: DSH_HOME,
      health: decodeErrors > 0 ? 'degraded' : 'ok',
      logVersion: maxVersion,
      files: files.length,
      decodeErrors: decodeErrors,
    },
    dsh: { online: !!online, port: DSH_WEB_PORT },
    counts: {
      sessions: sessionCount,
      turns: turnCount,
      jobs: jobCount,
      pendingQuestions: pending.filter(function (p) { return p.kind === 'question'; }).length,
      pendingApprovals: pending.filter(function (p) { return p.kind === 'approval'; }).length,
      pending: pending.length,
      running: turnCount + jobCount,
    },
    pending: pending.slice(0, 5),
    running: running.slice(0, 5),
  };
}

let onlineCache = { at: 0, value: false };
async function snapshot() {
  const now = Date.now();
  if (now - onlineCache.at > 4000) {
    onlineCache = { at: now, value: await dshWebOnline() };
  }
  return buildState(now, onlineCache.value);
}

// ---------------------------------------------------------------- http
function startServer() {
  // 先预热一次（冷启动要解码很多历史日志），避免第一个请求超时。
  const ready = snapshot().catch(function () {});

  const server = http.createServer(function (req, res) {
    const url = req.url || '/';
    if (url === '/' || url.indexOf('/state') === 0) {
      ready.then(function () { return snapshot(); }).then(function (state) {
        res.writeHead(200, {
          'Content-Type': 'application/json; charset=utf-8',
          'Cache-Control': 'no-store',
          'Access-Control-Allow-Origin': '*',
        });
        res.end(JSON.stringify(state));
      }).catch(function (err) {
        res.writeHead(500, { 'Content-Type': 'application/json; charset=utf-8' });
        res.end(JSON.stringify({ v: 1, error: String((err && err.message) || err) }));
      });
      return;
    }
    res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
    res.end('dsh-pet-hud bridge: GET /state');
  });

  server.on('error', function (err) {
    process.stderr.write('bridge: listen failed: ' + ((err && err.message) || err) + '\n');
    process.exit(2);
  });

  server.listen(PORT, '127.0.0.1', function () {
    const addr = server.address();
    process.stdout.write(JSON.stringify({ event: 'listening', port: addr.port, dshHome: DSH_HOME }) + '\n');
    process.stderr.write('dsh-pet-hud bridge: http://127.0.0.1:' + addr.port + '/state\n');
  });

  const tick = setInterval(function () { snapshot().catch(function () {}); }, INTERVAL);
  if (tick.unref) tick.unref();
  const save = setInterval(function () { if (dirty) { dirty = false; saveCache(cache); } }, 15000);
  if (save.unref) save.unref();

  const shutdown = function () {
    try { saveCache(cache); } catch (e) { /* ignore */ }
    try { server.close(); } catch (e) { /* ignore */ }
    process.exit(0);
  };
  process.on('SIGINT', shutdown);
  process.on('SIGTERM', shutdown);
  process.stdin.on('end', shutdown);
  process.stdin.resume();
}

// ---------------------------------------------------------------- main
(async function main() {
  if (DUMP) {
    const started = Date.now();
    const st = await snapshot();
    const c = st.counts;
    console.log('DSH home : ' + DSH_HOME + '   (web 在线: ' + st.dsh.online + ')');
    console.log('来源     : ' + st.source.kind + '  health=' + st.source.health +
      '  log v' + st.source.logVersion + '  files=' + st.source.files +
      '  decodeErrors=' + st.source.decodeErrors + '  耗时 ' + (Date.now() - started) + 'ms');
    console.log('对话数   : ' + c.sessions);
    console.log('进行中   : 回合 ' + c.turns + ' / 任务 ' + c.jobs);
    console.log('待你处理 : 提问 ' + c.pendingQuestions + ' / 审批 ' + c.pendingApprovals);
    for (const p of st.pending) {
      console.log('  [' + p.kind + '] ' + (p.header ? p.header + ' · ' : '') + p.question);
    }
    for (const r of st.running) console.log('  [' + r.kind + '] ' + r.title + ' — ' + r.label);
    if (dirty) saveCache(cache);
    return;
  }
  if (ONCE) {
    const st = await snapshot();
    process.stdout.write(JSON.stringify(st, null, 2) + '\n');
    if (dirty) saveCache(cache);
    return;
  }
  startServer();
  process.on('exit', function () { try { saveCache(cache); } catch (e) { /* ignore */ } });
})();
