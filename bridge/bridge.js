#!/usr/bin/env node
/*
 * DSH Pet HUD bridge
 * ------------------
 * 读取 DeepSeek Harness 的会话日志，汇总成一个小 JSON：
 *   - 对话数（session 数量）
 *   - 正在进行的回合 / 后台任务
 *   - 需要用户回答的提问（ask_user_question）与权限审批
 * 桌宠订阅标准输出上的状态摘要。独立启动时也可提供本地 HTTP 接口。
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
 *   node bridge.js --stream      # 只向父进程推送摘要，不监听端口
 *   node bridge.js --port 8765    # 固定端口
 *   node bridge.js --once         # 打印一次状态 JSON 后退出
 *   node bridge.js --dump         # 打印人类可读摘要
 */

'use strict';

const fs = require('fs');
const path = require('path');
const os = require('os');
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
const STREAM = argv.includes('--stream');
const SUMMARY = STREAM || argv.includes('--summary');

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
      if (!SUMMARY && typeof ev.cwd === 'string') st.cwd = ev.cwd;
      if (typeof ev.createdAt === 'number') st.createdAt = ev.createdAt;
      if (typeof ev.delegationDepth === 'number') st.delegationDepth = ev.delegationDepth;
      if (typeof ev.version === 'number') st.version = ev.version;
      break;
    case 'session/title': {
      if (SUMMARY) break;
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
          label: !SUMMARY && typeof d.label === 'string' ? d.label : '',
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
          reason: !SUMMARY && typeof d.reason === 'string' ? d.reason : '',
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
          questions: SUMMARY ? [] : normalizeQuestions(toolArgs(d)),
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

// Node can return a decoded prefix for a truncated frame. Walk only the
// envelope (RFC 8878 section 3.1.1) and leave decompression to node:zlib.
// 0 means the writer has not finished, -1 means malformed.
function frameEnd(buf, start) {
  if (start + 5 > buf.length) return 0;
  const descriptor = buf[start + 4];
  if (descriptor & 8) return -1;
  const single = !!(descriptor & 32);
  const sizeFlag = descriptor >>> 6;
  const dictionaryBytes = [0, 1, 2, 4][descriptor & 3];
  const sizeBytes = sizeFlag ? 1 << sizeFlag : Number(single);
  let p = start + 5 + Number(!single) + dictionaryBytes + sizeBytes;
  while (p + 3 <= buf.length) {
    const header = buf.readUIntLE(p, 3);
    const type = (header >>> 1) & 3;
    if (type === 3) return -1;
    p += 3 + (type === 1 ? 1 : header >>> 3);
    if (header & 1) {
      if (descriptor & 4) p += 4;
      return p <= buf.length ? p : 0;
    }
  }
  return 0;
}

function decodeChunk(st, buf) {
  let consumed = 0;
  let start = buf.indexOf(ZSTD_MAGIC);
  while (start !== -1) {
    const end = frameEnd(buf, start);
    if (end === 0) break;
    if (end < 0) {
      decodeErrors++;
      start = buf.indexOf(ZSTD_MAGIC, start + 4);
      continue;
    }
    try {
      foldText(st, zlib.zstdDecompressSync(buf.subarray(start, end)).toString('utf8'));
    } catch (_) {
      decodeErrors++;
    }
    consumed = end;
    start = buf.indexOf(ZSTD_MAGIC, end);
  }
  return consumed;
}

// ---------------------------------------------------------------- state cache (disk)
const CACHE_FILE = path.join(
  process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local'),
  'DshPetHud',
  SUMMARY ? 'bridge-summary.json' : 'bridge-cache.json'
);

function stToJson(st) {
  const heads = Array.from(st.turnHeads).sort(function (a, b) { return a - b; }).slice(-128);
  const tails = Array.from(st.turnTails).sort(function (a, b) { return a - b; }).slice(-128);
  if (SUMMARY) {
    return {
      id: st.id, version: st.version, lastTime: st.lastTime, turnHeads: heads, turnTails: tails,
      jobs: Array.from(st.jobs.values(), ({ id, since }) => ({ id, since })),
      approvals: Array.from(st.approvals.values(), ({ id, since }) => ({ id, since })),
      asks: Array.from(st.asks.values(), ({ callId, since }) => ({ callId, since })),
    };
  }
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
    if (!raw || raw.v !== 3 || !raw.files) return map;
    for (const file of Object.keys(raw.files)) {
      const e = raw.files[file];
      if (!e || !e.st) continue;
      map.set(file, { offset: e.offset || 0, size: e.size || 0, mtime: e.mtime || 0, ino: e.ino, tail: e.tail, st: stFromJson(e.st) });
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
      files[file] = { offset: e.offset, size: e.size, mtime: e.mtime, ino: e.ino, tail: e.tail, st: stToJson(e.st) };
    }
    const tmp = CACHE_FILE + '.' + process.pid + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify({ v: 3, files }));
    fs.renameSync(tmp, CACHE_FILE);
  } catch (err) { /* cache is best-effort */ }
}

// ---------------------------------------------------------------- discovery
const sessionRoot = path.resolve(DSH_HOME, 'sessions');
const sessions = new Map();
// An update should not traverse closed sessions or enumerate their turn history.
const active = new Map();
const versions = new Map();
const changed = new Set();
let watcher = null;
let notify = null;
let rescanAt = 0;

function entries(dir) {
  try { return fs.readdirSync(dir, { withFileTypes: true }); }
  catch (_) { return []; }
}

function refreshSession(dir) {
  let best = null;
  for (const item of entries(dir)) {
    if (!item.isFile() || !/\.jsonl(\.zstd)?$/.test(item.name)) continue;
    const file = path.join(dir, item.name);
    let stat;
    try { stat = fs.statSync(file); } catch (_) { continue; }
    if (!best || stat.size > best.size) {
      best = { file, size: stat.size, mtime: stat.mtimeMs, ino: stat.ino, sessionId: path.basename(dir) };
    }
  }
  const previous = sessions.get(dir);
  if (previous) {
    if (best && !previous.retry && previous.file === best.file && previous.ino === best.ino &&
        previous.size === best.size && previous.mtime === best.mtime) return;
    decodeErrors -= previous.errors;
    const remaining = versions.get(previous.version) - 1;
    if (remaining) versions.set(previous.version, remaining);
    else versions.delete(previous.version);
    if (!best || best.file !== previous.file) {
      cache.delete(previous.file);
      dirty = true;
    }
  }
  if (!best) {
    active.delete(dir);
    sessions.delete(dir);
    return;
  }
  const before = decodeErrors;
  const state = updateSession(best);
  best.errors = decodeErrors - before;
  best.version = state.version;
  versions.set(best.version, (versions.get(best.version) || 0) + 1);
  sessions.set(dir, best);
  active.set(dir, state);
}

// Directory notifications are hints. Periodically reconcile the complete tree
// and fall back to polling when the root does not exist or watching fails.
function watchSessions() {
  if (watcher || ONCE || DUMP) return;
  try {
    const handle = fs.watch(sessionRoot, { recursive: true, persistent: false }, (event, file) => {
      const parts = file && file.split(path.sep);
      if (!parts || parts.length < 2 || parts.includes('..') || changed.size > 1024) {
        rescanAt = 0;
      } else if (parts.length === 2 || (parts.length === 3 && /\.jsonl(\.zstd)?$/.test(parts[2]))) {
        changed.add(path.join(sessionRoot, parts[0], parts[1]));
      } else return;
      if (notify) notify();
    });
    watcher = handle;
    handle.on('error', () => {
      handle.close();
      if (watcher === handle) { watcher = null; rescanAt = 0; }
      if (notify) notify();
    });
  } catch (_) { /* polling fallback */ }
}

function refreshIndex(now) {
  if (now >= rescanAt) {
    watchSessions();
    rescanAt = now + (watcher ? Math.max(30000, INTERVAL) : INTERVAL);
    sessions.clear();
    active.clear();
    versions.clear();
    decodeErrors = 0;
    for (const workspace of entries(sessionRoot)) {
      if (!workspace.isDirectory()) continue;
      const dir = path.join(sessionRoot, workspace.name);
      for (const session of entries(dir)) {
        if (session.isDirectory()) refreshSession(path.join(dir, session.name));
      }
    }
    // A full pass also removes disk-cache entries from previous runs.
    const live = new Set();
    for (const session of sessions.values()) live.add(session.file);
    for (const file of cache.keys()) {
      if (!live.has(file)) { cache.delete(file); dirty = true; }
    }
    changed.clear();
    return true;
  }
  if (!changed.size) return false;
  for (const dir of changed) refreshSession(dir);
  changed.clear();
  return true;
}

// ---------------------------------------------------------------- aggregator
let cache;
let decodeErrors = 0;
let dirty = false;

function updateSession(f) {
  let e = cache.get(f.file);
  if (e && (e.ino !== f.ino || f.size < e.size ||
      (f.size === e.size && f.mtime !== e.mtime))) e = null;
  if (e && f.size === e.size && e.mtime === f.mtime) {
    if (e.offset < f.size) decodeErrors++;
    return e.st;
  }
  if (!e) {
    e = { offset: 0, size: 0, mtime: 0, ino: f.ino, st: emptyState(f.sessionId) };
    cache.set(f.file, e);
    dirty = true;
  }
  if (f.size > e.offset) {
    // A writer can truncate and rewrite the same inode between two notifications.
    // Recheck the last decoded bytes with the same read as the appended data.
    const overlap = Math.min(e.offset, 64);
    let data;
    try {
      const fd = fs.openSync(f.file, 'r');
      try {
        const pos = e.offset - overlap;
        data = Buffer.alloc(f.size - pos);
        if (fs.readSync(fd, data, 0, data.length, pos) !== data.length) {
          throw new Error('session changed during read');
        }
      } finally {
        fs.closeSync(fd);
      }
    } catch (err) {
      f.retry = true;
      rescanAt = Math.min(rescanAt, Date.now() + INTERVAL);
      decodeErrors++;
      return e.st;
    }
    if (overlap && zlib.crc32(data.subarray(0, overlap)) !== e.tail) {
      cache.delete(f.file);
      return updateSession(f);
    }
    const buf = data.subarray(overlap);
    if (buf.length) {
      let consumed;
      if (f.file.endsWith('.jsonl') && !buf.subarray(0, 4).equals(ZSTD_MAGIC)) {
        // Only advance across complete UTF-8 lines. Some writers omit the last newline.
        const end = buf.lastIndexOf(10) + 1;
        const tail = end < buf.length && safeJson(buf.subarray(end).toString('utf8'));
        consumed = tail ? buf.length : end;
        foldText(e.st, buf.subarray(0, consumed).toString('utf8'));
      } else {
        consumed = decodeChunk(e.st, buf);
      }
      if (consumed > 0) {
        const end = overlap + consumed;
        e.tail = zlib.crc32(data.subarray(Math.max(0, end - 64), end));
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

let expiresAt = Infinity;
function buildState(now, online) {
  expiresAt = Infinity;
  const running = [];
  const pending = [];
  let turnCount = 0;
  let jobCount = 0;
  let maxVersion = 0;
  let questions = 0;
  let approvals = 0;
  let latest = -Infinity;
  let approvalFirst = false;

  for (const version of versions.keys()) maxVersion = Math.max(maxVersion, version);
  for (const [dir, st] of active) {
    const before = turnCount + jobCount + questions + approvals;

    // --- running turn
    let lastOpenTurn = 0;
    st.turnHeads.forEach(function (t) {
      if (!st.turnTails.has(t) && t > lastOpenTurn) lastOpenTurn = t;
    });
    if (lastOpenTurn > 0 && (now - st.lastTime) < TURN_STALE_MS) {
      expiresAt = Math.min(expiresAt, st.lastTime + TURN_STALE_MS);
      turnCount++;
      if (!SUMMARY) running.push({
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
      expiresAt = Math.min(expiresAt, job.since + JOB_STALE_MS + 1);
      jobCount++;
      if (SUMMARY) return;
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
      expiresAt = Math.min(expiresAt, ask.since + ASK_STALE_MS + 1);
      questions++;
      if (ask.since > latest) { latest = ask.since; approvalFirst = false; }
      if (SUMMARY) return;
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
      expiresAt = Math.min(expiresAt, ap.since + APPROVAL_STALE_MS + 1);
      approvals++;
      if (ap.since > latest) { latest = ap.since; approvalFirst = true; }
      if (SUMMARY) return;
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
    if (before === turnCount + jobCount + questions + approvals) active.delete(dir);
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
      files: sessions.size,
      decodeErrors: decodeErrors,
    },
    dsh: { online: !!online, port: DSH_WEB_PORT },
    counts: {
      sessions: sessions.size,
      turns: turnCount,
      jobs: jobCount,
      pendingQuestions: questions,
      pendingApprovals: approvals,
      pending: questions + approvals,
      running: turnCount + jobCount,
    },
    approvalFirst,
    pending: pending.slice(0, 5),
    running: running.slice(0, 5),
  };
}

let lastState;
let lastProbe = 0;
let online = false;
let probe;

async function snapshot() {
  const start = Date.now();
  if (!cache) cache = loadCache();
  if (start < lastProbe || start - lastProbe >= 4000) {
    if (!probe) {
      probe = dshWebOnline().then(value => {
        online = value;
        lastProbe = Date.now();
        probe = null;
      });
    }
    await probe;
  }
  const now = Date.now();
  if (lastState && now < lastState.ts) rescanAt = 0;
  if (refreshIndex(now) || !lastState || now >= expiresAt) {
    lastState = buildState(now, online);
  }
  if (SUMMARY) {
    const { health, logVersion } = lastState.source;
    return {
      source: { health, logVersion }, dsh: { online },
      counts: lastState.counts, approvalFirst: lastState.approvalFirst,
    };
  }
  return { ...lastState, ts: now, dsh: { online, port: DSH_WEB_PORT } };
}

// ---------------------------------------------------------------- http
function startServer() {
  let ready;

  const server = require('http').createServer(function (req, res) {
    const url = req.url || '/';
    const host = req.headers.host || '';
    if (!/^(127\.0\.0\.1|localhost)(:\d+)?$/i.test(host) || req.method !== 'GET') {
      res.writeHead(403); res.end(); return;
    }
    if (url === '/' || url.split('?')[0] === '/state') {
      ready.then(function () { return snapshot(); }).then(function (state) {
        res.writeHead(200, {
          'Content-Type': 'application/json; charset=utf-8',
          'Cache-Control': 'no-store',
          'Cross-Origin-Resource-Policy': 'same-origin',
          'X-Content-Type-Options': 'nosniff',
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
    process.stdout.write(JSON.stringify({ event: 'listening', port: addr.port, dshHome: SUMMARY ? undefined : DSH_HOME }) + '\n');
    ready = snapshot().catch(function () {});
    process.stderr.write('dsh-pet-hud bridge: http://127.0.0.1:' + addr.port + '/state\n');
  });

  return server;
}

// Coalesce watcher bursts, keep at most one snapshot in flight and use
// heartbeats for liveness even when the counts have not changed.
function startStream() {
  let scheduled = false;
  let again = false;
  let previous;
  let sentAt = 0;
  async function send() {
    try {
      const line = JSON.stringify(await snapshot());
      const now = Date.now();
      if (line !== previous || now < sentAt || now - sentAt >= 4000) {
        if (!process.stdout.write(line + '\n')) {
          await require('node:events').once(process.stdout, 'drain');
        }
        previous = line;
        sentAt = now;
      }
    } catch (_) {
      rescanAt = 0;
    } finally {
      scheduled = false;
      if (again) { again = false; notify(); }
    }
  }
  notify = () => {
    if (scheduled) { again = true; return; }
    scheduled = true;
    setImmediate(send);
  };
  notify();
  setInterval(notify, Math.min(INTERVAL, 1000)).unref();
}

function keepAlive(server) {
  const save = setInterval(function () { if (dirty) { dirty = false; saveCache(cache); } }, 15000);
  if (save.unref) save.unref();

  const shutdown = function () {
    if (watcher) watcher.close();
    if (server) server.close();
    process.exit(0);
  };
  process.on('SIGINT', shutdown);
  process.on('SIGTERM', shutdown);
  process.stdin.on('end', shutdown);
  process.stdin.resume();
}

// ---------------------------------------------------------------- main
(async function main() {
  if (DUMP && !SUMMARY) {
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
  if (ONCE || DUMP) {
    const st = await snapshot();
    process.stdout.write(JSON.stringify(st, null, 2) + '\n');
    if (dirty) saveCache(cache);
    return;
  }
  if (STREAM) startStream();
  keepAlive(STREAM ? null : startServer());
  process.on('exit', function () { if (dirty) saveCache(cache); });
})();
